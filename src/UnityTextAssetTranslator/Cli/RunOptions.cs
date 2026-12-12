namespace UnityTextAssetTranslator.Cli;

public enum TranslationProviderKind
{
    Mock,
    Google,
    Gemini,
    DeepL,
    Copilot
}

public sealed record RunOptions(
    string InputDirectory,
    string? OutputDirectory,
    string? CryptoConfigPath,
    string? ReferenceSourceDirectory,
    string? ReferenceTranslatedDirectory,
    string? ReferenceCryptoConfigPath,
    string? UpdateSourceDirectory,
    string? UpdateTranslatedDirectory,
    string? UpdateCryptoConfigPath,
    TranslationProviderKind? Provider,
    string? SourceLanguage,
    string? TargetLanguage,
    string? SheetName,
    string? SheetFilter,
    string EntryXPath,
    bool ListOnly,
    bool DryRun,
    bool AllSheets,
    bool ConfirmRemote);
