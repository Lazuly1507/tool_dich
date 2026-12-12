namespace UnityTextAssetTranslator.Input;

public sealed class AssetScannerException(string message, Exception? innerException = null)
    : Exception(message, innerException);
