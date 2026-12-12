namespace UnityTextAssetTranslator.Configuration;

public sealed class CryptoConfigurationException(string message, Exception? innerException = null)
    : Exception(message, innerException);
