using UnityTextAssetTranslator.Translation;
using UnityTextAssetTranslator.Storage;

namespace UnityTextAssetTranslator.Tests.Translation;

public sealed class TranslationCoordinatorTests
{
    [Fact]
    public async Task Translate_BatchesAtTwentyAndUsesStableCache()
    {
        using var temp = new TemporaryDirectory();
        var cache = TranslationCache.Load(Path.Combine(temp.Path, "cache.json"));
        var provider = new RecordingProvider((texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(text => "translated:" + text).ToArray()));
        var delays = new List<TimeSpan>();
        var coordinator = new TranslationCoordinator(provider, cache, (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });
        var source = Enumerable.Range(0, 41).Select(index => $"text-{index}").ToArray();

        var first = await coordinator.TranslateAsync(source, "en", "vi");
        var second = await coordinator.TranslateAsync(source, "en", "vi");

        Assert.Equal(41, first.Count);
        Assert.Equal(first, second);
        Assert.Equal(new[] { 20, 20, 1 }, provider.BatchSizes);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public async Task Translate_WaitsForEachBatchBeforeStartingTheNext()
    {
        using var temp = new TemporaryDirectory();
        var activeCalls = 0;
        var maximumActiveCalls = 0;
        var provider = new RecordingProvider(async (texts, _, _) =>
        {
            var active = Interlocked.Increment(ref activeCalls);
            maximumActiveCalls = Math.Max(maximumActiveCalls, active);
            await Task.Delay(10);
            Interlocked.Decrement(ref activeCalls);
            return texts.Select(text => "translated:" + text).ToArray();
        });
        var coordinator = new TranslationCoordinator(
            provider,
            TranslationCache.Load(Path.Combine(temp.Path, "cache.json")),
            (_, _) => Task.CompletedTask);

        await coordinator.TranslateAsync(Enumerable.Range(0, 41).Select(index => $"text-{index}").ToArray(), "en", "vi");

        Assert.Equal(new[] { 20, 20, 1 }, provider.BatchSizes);
        Assert.Equal(1, maximumActiveCalls);
    }

    [Fact]
    public async Task Translate_CancellationAfterBatchPreventsStartingTheNextBatch()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var provider = new RecordingProvider((texts, _, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(text => "translated:" + text).ToArray());
        });
        var coordinator = new TranslationCoordinator(
            provider,
            TranslationCache.Load(Path.Combine(temp.Path, "cache.json")),
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            coordinator.TranslateAsync(
                Enumerable.Range(0, 41).Select(index => $"text-{index}").ToArray(),
                "en",
                "vi",
                cancellationToken: cancellation.Token));

        Assert.Equal(new[] { 20 }, provider.BatchSizes);
    }

    [Fact]
    public async Task Translate_RetriesTransientProviderFailuresOnlyThreeTimes()
    {
        using var temp = new TemporaryDirectory();
        var cache = TranslationCache.Load(Path.Combine(temp.Path, "cache.json"));
        var failuresRemaining = 3;
        var provider = new RecordingProvider((texts, _, _) =>
        {
            if (failuresRemaining-- > 0)
            {
                throw new TranslationProviderException("transient", TranslationFailureKind.Transient);
            }

            return Task.FromResult<IReadOnlyList<string>>(texts.Select(text => "ok:" + text).ToArray());
        });
        var delays = new List<TimeSpan>();
        var coordinator = new TranslationCoordinator(provider, cache, (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });

        var result = await coordinator.TranslateAsync(["text"], "en", "vi");

        Assert.Equal("ok:text", Assert.Single(result));
        Assert.Equal(4, provider.CallCount);
        Assert.Contains(TimeSpan.FromSeconds(1), delays);
        Assert.Contains(TimeSpan.FromSeconds(2), delays);
        Assert.Contains(TimeSpan.FromSeconds(4), delays);
    }

    [Theory]
    [InlineData(TranslationFailureKind.Authentication)]
    [InlineData(TranslationFailureKind.InvalidRequest)]
    public async Task Translate_DoesNotRetryAuthenticationOrInvalidInput(TranslationFailureKind failureKind)
    {
        using var temp = new TemporaryDirectory();
        var provider = new RecordingProvider((_, _, _) =>
            throw new TranslationProviderException("stop", failureKind));
        var coordinator = new TranslationCoordinator(
            provider,
            TranslationCache.Load(Path.Combine(temp.Path, "cache.json")),
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<TranslationProviderException>(() =>
            coordinator.TranslateAsync(["text"], "en", "vi"));

        Assert.Equal(1, provider.CallCount);
    }

    [Fact]
    public async Task Translate_RejectsChangedProtectedContentWithoutCachingIt()
    {
        using var temp = new TemporaryDirectory();
        var cachePath = Path.Combine(temp.Path, "cache.json");
        var provider = new RecordingProvider((texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(_ => "lost token").ToArray()));
        var coordinator = new TranslationCoordinator(
            provider,
            TranslationCache.Load(cachePath),
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<TranslationValidationException>(() =>
            coordinator.TranslateAsync(["source-token"], "en", "vi", (_, translated) => translated.Contains("__PROTECTED__", StringComparison.Ordinal)));

        Assert.Equal(1, provider.CallCount);
        Assert.False(File.Exists(cachePath));
    }

    [Fact]
    public async Task Translate_UsesOnlyMockProviderInLocalTests()
    {
        using var temp = new TemporaryDirectory();
        var mock = new MockTranslationProvider((text, target) => $"{target}:{text}");
        var coordinator = new TranslationCoordinator(
            mock,
            TranslationCache.Load(Path.Combine(temp.Path, "cache.json")),
            (_, _) => Task.CompletedTask);

        var translated = await coordinator.TranslateAsync(["Hello"], "en", "vi");

        Assert.Equal("vi:Hello", Assert.Single(translated));
    }

    [Fact]
    public async Task Translate_LoadsPersistentCacheAndSeparatesLanguagePairs()
    {
        using var temp = new TemporaryDirectory();
        var cachePath = Path.Combine(temp.Path, "cache.json");
        var firstProvider = new RecordingProvider((texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(text => "cached:" + text).ToArray()));
        var firstCoordinator = new TranslationCoordinator(
            firstProvider,
            TranslationCache.Load(cachePath),
            (_, _) => Task.CompletedTask);
        await firstCoordinator.TranslateAsync(["text"], "en", "vi");

        var secondProvider = new RecordingProvider((texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(text => "fresh:" + text).ToArray()));
        var secondCoordinator = new TranslationCoordinator(
            secondProvider,
            TranslationCache.Load(cachePath),
            (_, _) => Task.CompletedTask);

        Assert.Equal("cached:text", Assert.Single(await secondCoordinator.TranslateAsync(["text"], "en", "vi")));
        Assert.Equal("fresh:text", Assert.Single(await secondCoordinator.TranslateAsync(["text"], "en", "fr")));
        Assert.Equal(1, secondProvider.CallCount);
        Assert.NotEqual(
            TranslationCache.CreateKey("text", "en", "vi", "recording"),
            TranslationCache.CreateKey("text", "en", "fr", "recording"));
    }

    private sealed class RecordingProvider(
        Func<IReadOnlyList<string>, string, string, Task<IReadOnlyList<string>>> callback) : ITranslationProvider
    {
        public string Name => "recording";
        public string? CredentialEnvironmentVariable => null;
        public List<int> BatchSizes { get; } = [];
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<string>> TranslateBatchAsync(
            IReadOnlyList<string> texts,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            CallCount++;
            BatchSizes.Add(texts.Count);
            return callback(texts, sourceLanguage, targetLanguage);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
