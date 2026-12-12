namespace UnityTextAssetTranslator.Input;

public sealed class TextAssetJsonException(string message, Exception? innerException = null)
    : Exception(message, innerException);
