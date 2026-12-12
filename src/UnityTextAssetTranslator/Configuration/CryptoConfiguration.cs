using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UnityTextAssetTranslator.Configuration;

public sealed class CryptoConfiguration
{
    private readonly byte[] _keyBytes;

    private CryptoConfiguration(string algorithm, byte[] keyBytes)
    {
        Algorithm = algorithm;
        _keyBytes = keyBytes;
    }

    public string Algorithm { get; }
    public string Mode => "ECB";
    public string Padding => "PKCS7";
    public string EncodingName => "UTF-8";

    internal byte[] CopyKey() => _keyBytes.ToArray();

    public static CryptoConfiguration Load(string path) => Load(path, ReadEnvironment());

    public static CryptoConfiguration Load(string path, IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(environment);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path, new UTF8Encoding(false, true)));
        }
        catch (FileNotFoundException exception)
        {
            throw new CryptoConfigurationException("Crypto configuration file was not found.", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new CryptoConfigurationException("Crypto configuration file cannot be read.", exception);
        }
        catch (IOException exception)
        {
            throw new CryptoConfigurationException("Crypto configuration file cannot be read.", exception);
        }
        catch (JsonException exception)
        {
            throw new CryptoConfigurationException("Crypto configuration is not valid JSON.", exception);
        }
        catch (DecoderFallbackException exception)
        {
            throw new CryptoConfigurationException("Crypto configuration is not valid UTF-8.", exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new CryptoConfigurationException("Crypto configuration must be a JSON object.");
            }

            var allowedProperties = new HashSet<string>(StringComparer.Ordinal)
            {
                "algorithm",
                "mode",
                "padding",
                "keyFormat",
                "key",
                "keyEnvironmentVariable",
                "encoding"
            };

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!allowedProperties.Contains(property.Name))
                {
                    throw new CryptoConfigurationException("Crypto configuration contains an unsupported field.");
                }
            }

            var algorithm = ReadRequiredString(document.RootElement, "algorithm");
            if (!algorithm.Equals("AES", StringComparison.OrdinalIgnoreCase) &&
                !algorithm.Equals("Rijndael", StringComparison.OrdinalIgnoreCase))
            {
                throw new CryptoConfigurationException("Crypto algorithm must be AES or Rijndael.");
            }

            RequireValue(document.RootElement, "mode", "ECB");
            RequireValue(document.RootElement, "padding", "PKCS7");
            RequireValue(document.RootElement, "encoding", "UTF-8");

            var keyFormat = ReadRequiredString(document.RootElement, "keyFormat");
            var hasKey = document.RootElement.TryGetProperty("key", out var keyElement);
            var hasKeyEnvironmentVariable = document.RootElement.TryGetProperty("keyEnvironmentVariable", out var environmentElement);
            if (hasKey == hasKeyEnvironmentVariable)
            {
                throw new CryptoConfigurationException("Specify exactly one of 'key' or 'keyEnvironmentVariable'.");
            }

            string keyValue;
            if (hasKey)
            {
                keyValue = ReadString(keyElement, "key");
            }
            else
            {
                var variableName = ReadString(environmentElement, "keyEnvironmentVariable");
                if (!environment.TryGetValue(variableName, out var environmentValue) || string.IsNullOrEmpty(environmentValue))
                {
                    throw new CryptoConfigurationException($"Crypto key environment variable '{variableName}' is missing or empty.");
                }

                keyValue = environmentValue;
            }

            byte[] keyBytes;
            try
            {
                keyBytes = keyFormat.ToLowerInvariant() switch
                {
                    "base64" => Convert.FromBase64String(keyValue),
                    "hex" => Convert.FromHexString(keyValue),
                    _ => throw new CryptoConfigurationException("Crypto keyFormat must be Base64 or Hex.")
                };
            }
            catch (FormatException exception)
            {
                throw new CryptoConfigurationException("Crypto key does not match the configured keyFormat.", exception);
            }

            if (keyBytes.Length is not (16 or 24 or 32))
            {
                CryptographicOperations.ZeroMemory(keyBytes);
                throw new CryptoConfigurationException("AES key must be 16, 24, or 32 bytes.");
            }

            return new CryptoConfiguration(
                algorithm.Equals("AES", StringComparison.OrdinalIgnoreCase) ? "AES" : "Rijndael",
                keyBytes);
        }
    }

    private static IReadOnlyDictionary<string, string?> ReadEnvironment()
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
        {
            if (item.Key is string name)
            {
                result[name] = item.Value?.ToString();
            }
        }

        return result;
    }

    private static string ReadRequiredString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var value))
        {
            throw new CryptoConfigurationException($"Crypto configuration is missing '{propertyName}'.");
        }

        return ReadString(value, propertyName);
    }

    private static string ReadString(JsonElement value, string propertyName)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new CryptoConfigurationException($"Crypto configuration field '{propertyName}' must be a non-empty string.");
        }

        return value.GetString()!;
    }

    private static void RequireValue(JsonElement root, string propertyName, string expectedValue)
    {
        var value = ReadRequiredString(root, propertyName);
        if (!value.Equals(expectedValue, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptoConfigurationException($"Crypto configuration field '{propertyName}' must be '{expectedValue}'.");
        }
    }
}
