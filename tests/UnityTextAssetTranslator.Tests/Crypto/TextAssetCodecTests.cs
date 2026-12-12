using System.Security.Cryptography;
using System.Text;
using UnityTextAssetTranslator.Configuration;
using UnityTextAssetTranslator.Crypto;

namespace UnityTextAssetTranslator.Tests.Crypto;

public sealed class TextAssetCodecTests
{
    private const string Xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><sheet><entry id=\"1\">Test café</entry></sheet>";

    [Fact]
    public void EncodeAndDecode_RoundTripsSyntheticUtf8Xml()
    {
        var config = LoadConfiguration();

        var encoded = TextAssetCodec.Encode(Xml, config);
        var decoded = TextAssetCodec.Decode(encoded, config);

        Assert.Equal(Xml, decoded);
    }

    [Fact]
    public void Decode_AcceptsOneLeadingBomBeforeBase64()
    {
        var config = LoadConfiguration();
        var encoded = TextAssetCodec.Encode(Xml, config);

        Assert.Equal(Xml, TextAssetCodec.Decode("\uFEFF" + encoded, config));
    }

    [Fact]
    public void Decode_RejectsMalformedBase64()
    {
        var config = LoadConfiguration();

        Assert.Throws<TextAssetDecodeException>(() => TextAssetCodec.Decode("not base64", config));
    }

    [Fact]
    public void Decode_RejectsInvalidPkcs7Padding()
    {
        var config = LoadConfiguration();
        using var aes = Aes.Create();
        aes.Key = SyntheticKey();
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        using var encryptor = aes.CreateEncryptor();
        var invalidPaddedBlock = encryptor.TransformFinalBlock(new byte[16], 0, 16);
        Assert.Throws<TextAssetDecodeException>(() => TextAssetCodec.Decode(Convert.ToBase64String(invalidPaddedBlock), config));
    }

    [Fact]
    public void Decode_RejectsInvalidUtf8AfterDecryption()
    {
        var config = LoadConfiguration();
        using var aes = Aes.Create();
        aes.Key = SyntheticKey();
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var invalidUtf8 = encryptor.TransformFinalBlock([0xC3, 0x28], 0, 2);
        Assert.Throws<TextAssetDecodeException>(() => TextAssetCodec.Decode(Convert.ToBase64String(invalidUtf8), config));
    }

    private static CryptoConfiguration LoadConfiguration()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,
                """{"algorithm":"AES","mode":"ECB","padding":"PKCS7","keyFormat":"Base64","key":"AAECAwQFBgcICQoLDA0ODw==","encoding":"UTF-8"}""",
                Encoding.UTF8);
            return CryptoConfiguration.Load(path, new Dictionary<string, string?>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] SyntheticKey() => Enumerable.Range(0, 16).Select(value => (byte)value).ToArray();
}
