namespace UnityTextAssetTranslator.Translation;

public sealed class MockTranslationProvider(Func<string, string, string>? translate = null) : ITranslationProvider
{
    private readonly Func<string, string, string> _translate =
        translate ?? ((text, targetLanguage) => $"[{targetLanguage}] {text}");

    public string Name => "mock";
    public string? CredentialEnvironmentVariable => null;

    public Task<IReadOnlyList<string>> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<string>>(
            texts.Select(text => _translate(text, targetLanguage)).ToArray());
    }
}
