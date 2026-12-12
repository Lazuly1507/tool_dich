namespace UnityTextAssetTranslator.Xml;

public sealed class ProtectedContentException(string message, Exception? innerException = null)
    : Exception(message, innerException);
