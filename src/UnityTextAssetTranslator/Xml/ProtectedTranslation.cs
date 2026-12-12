namespace UnityTextAssetTranslator.Xml;

public sealed record ProtectedToken(string Marker, string Original, ProtectedTokenKind Kind);

public enum ProtectedTokenKind
{
    Markup,
    Entity,
    Placeholder,
    Control,
    CDataStart,
    CDataEnd,
    RetainedTerm
}

public sealed record ProtectedTranslation(
    string ProtectedText,
    IReadOnlyList<ProtectedToken> Tokens,
    bool HasTranslatableText,
    string TokenPrefix,
    IReadOnlyList<(string Prefix, string NamespaceUri)> NamespaceBindings);
