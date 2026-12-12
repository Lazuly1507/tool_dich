namespace UnityTextAssetTranslator.Crypto;

public sealed class TextAssetDecodeException(string message, Exception? innerException = null)
    : Exception(message, innerException);
