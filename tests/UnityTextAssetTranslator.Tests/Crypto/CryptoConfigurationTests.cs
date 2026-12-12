using System.Text;
using UnityTextAssetTranslator.Configuration;

namespace UnityTextAssetTranslator.Tests.Crypto;

public sealed class CryptoConfigurationTests
{
    [Theory]
    [InlineData("algorithm", "DES")]
    [InlineData("mode", "CBC")]
    [InlineData("padding", "Zeros")]
    [InlineData("encoding", "ASCII")]
    public void Load_RejectsUnsupportedCryptoValues(string property, string invalidValue)
    {
        var json = ValidConfiguration().Replace($"\"{property}\": \"{ExpectedValue(property)}\"",
            $"\"{property}\": \"{invalidValue}\"", StringComparison.Ordinal);

        Assert.Throws<CryptoConfigurationException>(() => Load(json));
    }

    [Fact]
    public void Load_RequiresAnExplicitKeySource()
    {
        var json = ValidConfiguration()
            .Replace(", \"key\": \"AAECAwQFBgcICQoLDA0ODw==\"", string.Empty, StringComparison.Ordinal);

        Assert.Throws<CryptoConfigurationException>(() => Load(json));
    }

    [Fact]
    public void Load_RejectsInvalidAesKeyLength()
    {
        var json = ValidConfiguration().Replace("AAECAwQFBgcICQoLDA0ODw==", "AAECAw==", StringComparison.Ordinal);

        Assert.Throws<CryptoConfigurationException>(() => Load(json));
    }

    [Fact]
    public void Load_ReadsKeyFromExplicitEnvironmentVariable()
    {
        var json = ValidConfiguration()
            .Replace(", \"key\": \"AAECAwQFBgcICQoLDA0ODw==\"", ", \"keyEnvironmentVariable\": \"TEST_TRANSLATOR_KEY\"", StringComparison.Ordinal);
        var config = Load(json, new Dictionary<string, string?> { ["TEST_TRANSLATOR_KEY"] = "AAECAwQFBgcICQoLDA0ODw==" });

        Assert.Equal("AES", config.Algorithm);
    }

    [Fact]
    public void Load_AcceptsRijndaelAliasAndHexKey()
    {
        var json = ValidConfiguration()
            .Replace("\"AES\"", "\"Rijndael\"", StringComparison.Ordinal)
            .Replace("\"Base64\"", "\"Hex\"", StringComparison.Ordinal)
            .Replace("\"AAECAwQFBgcICQoLDA0ODw==\"", "\"000102030405060708090A0B0C0D0E0F\"", StringComparison.Ordinal);

        var config = Load(json);

        Assert.Equal("Rijndael", config.Algorithm);
    }

    [Fact]
    public void Load_DoesNotIncludeKeyMaterialInErrors()
    {
        const string key = "AAECAwQFBgcICQoLDA0ODw==";
        var json = ValidConfiguration().Replace(key, "not-valid-key", StringComparison.Ordinal);

        var exception = Assert.Throws<CryptoConfigurationException>(() => Load(json));

        Assert.DoesNotContain("not-valid-key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsBothLiteralAndEnvironmentKeySources()
    {
        var json = ValidConfiguration()
            .Replace("\"key\":", "\"keyEnvironmentVariable\": \"TEST_TRANSLATOR_KEY\", \"key\":", StringComparison.Ordinal);

        Assert.Throws<CryptoConfigurationException>(() => Load(json));
    }

    private static CryptoConfiguration Load(string json, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json, Encoding.UTF8);
            return CryptoConfiguration.Load(path, environment ?? new Dictionary<string, string?>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string ValidConfiguration() =>
        """{"algorithm": "AES", "mode": "ECB", "padding": "PKCS7", "keyFormat": "Base64", "key": "AAECAwQFBgcICQoLDA0ODw==", "encoding": "UTF-8"}""";

    private static string ExpectedValue(string property) => property switch
    {
        "algorithm" => "AES",
        "mode" => "ECB",
        "padding" => "PKCS7",
        "encoding" => "UTF-8",
        _ => throw new ArgumentOutOfRangeException(nameof(property))
    };
}
