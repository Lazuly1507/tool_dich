namespace UnityTextAssetTranslator.Storage;

public sealed class TranslationCacheException(string message, Exception? innerException = null)
    : Exception(message, innerException);
