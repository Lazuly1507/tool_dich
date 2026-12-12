using UnityTextAssetTranslator.Storage;

namespace UnityTextAssetTranslator.Translation;

public sealed class TranslationCoordinator
{
    private const int MaximumBatchSize = 20;
    private const int MaximumTransientRetries = 3;
    private static readonly TimeSpan MinimumRequestInterval = TimeSpan.FromSeconds(1);
    private readonly ITranslationProvider _provider;
    private readonly TranslationCache _cache;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private bool _hasSentRequest;

    public TranslationCoordinator(
        ITranslationProvider provider,
        TranslationCache cache,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _delay = delay ?? Task.Delay;
    }

    public async Task<IReadOnlyList<string>> TranslateAsync(
        IReadOnlyList<string> sourceTexts,
        string sourceLanguage,
        string targetLanguage,
        Func<int, string, bool>? validateResponse = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceTexts);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        if (sourceTexts.Any(string.IsNullOrWhiteSpace))
        {
            throw new TranslationProviderException("Translation input contains an empty item.", TranslationFailureKind.InvalidRequest);
        }

        var translations = new string[sourceTexts.Count];
        var missing = new List<CacheMiss>();

        for (var index = 0; index < sourceTexts.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = sourceTexts[index];
            var cacheKey = TranslationCache.CreateKey(text, sourceLanguage, targetLanguage, _provider.Name);
            if (_cache.TryGet(cacheKey, out var cachedTranslation))
            {
                if (Validate(index, cachedTranslation, validateResponse))
                {
                    translations[index] = cachedTranslation;
                    continue;
                }

                _cache.Remove(cacheKey);
            }

            missing.Add(new CacheMiss(index, text, cacheKey));
        }

        for (var offset = 0; offset < missing.Count; offset += MaximumBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = missing.Skip(offset).Take(MaximumBatchSize).ToArray();
            var result = await SendWithRetryAsync(
                batch.Select(item => item.SourceText).ToArray(),
                sourceLanguage,
                targetLanguage,
                cancellationToken);

            if (result.Count != batch.Length || result.Any(string.IsNullOrWhiteSpace))
            {
                throw new TranslationProviderException(
                    "Translation provider returned an invalid number of non-empty results.",
                    TranslationFailureKind.ProviderError);
            }

            for (var index = 0; index < batch.Length; index++)
            {
                var item = batch[index];
                var translated = result[index];
                if (!Validate(item.InputIndex, translated, validateResponse))
                {
                    throw new TranslationValidationException(item.InputIndex);
                }

                _cache.Set(item.CacheKey, translated);
                translations[item.InputIndex] = translated;
            }

            await _cache.SaveAsync(cancellationToken);
        }

        return translations;
    }

    private async Task<IReadOnlyList<string>> SendWithRetryAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            if (_hasSentRequest)
            {
                await _delay(MinimumRequestInterval, cancellationToken);
            }

            _hasSentRequest = true;
            try
            {
                return await _provider.TranslateBatchAsync(texts, sourceLanguage, targetLanguage, cancellationToken);
            }
            catch (TranslationProviderException exception)
                when (exception.FailureKind == TranslationFailureKind.Transient && retry < MaximumTransientRetries)
            {
                await _delay(TimeSpan.FromSeconds(1 << retry), cancellationToken);
            }
        }
    }

    private static bool Validate(int inputIndex, string translated, Func<int, string, bool>? validator) =>
        validator is null || validator(inputIndex, translated);

    private sealed record CacheMiss(int InputIndex, string SourceText, string CacheKey);
}
