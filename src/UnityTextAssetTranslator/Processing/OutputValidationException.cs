namespace UnityTextAssetTranslator.Processing;

public sealed class OutputValidationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
