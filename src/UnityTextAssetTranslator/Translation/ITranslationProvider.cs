namespace UnityTextAssetTranslator.Translation;

public interface ITranslationProvider
{
    string Name { get; }
    string? CredentialEnvironmentVariable { get; }

    Task<IReadOnlyList<string>> TranslateBatchAsync(
        IReadOnlyList<string> texts,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken);
}
