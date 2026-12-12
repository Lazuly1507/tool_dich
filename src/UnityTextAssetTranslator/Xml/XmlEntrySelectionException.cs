namespace UnityTextAssetTranslator.Xml;

public sealed class XmlEntrySelectionException(string message, Exception? innerException = null)
    : Exception(message, innerException);
