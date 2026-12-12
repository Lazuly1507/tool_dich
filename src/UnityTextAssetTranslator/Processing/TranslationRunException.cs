namespace UnityTextAssetTranslator.Processing;

public sealed class TranslationRunException(string message, Exception? innerException = null)
    : Exception(message, innerException);
