using System.Security.Cryptography;
using System.Text;
using UnityTextAssetTranslator.Configuration;

namespace UnityTextAssetTranslator.Crypto;

public static class TextAssetCodec
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static string Decode(string scriptBase64, CryptoConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(scriptBase64);
        ArgumentNullException.ThrowIfNull(config);

        if (scriptBase64.StartsWith('\uFEFF'))
        {
            scriptBase64 = scriptBase64[1..];
        }

        byte[] ciphertext;
        try
        {
            ciphertext = Convert.FromBase64String(scriptBase64);
        }
        catch (FormatException exception)
        {
            throw new TextAssetDecodeException("m_Script is not valid Base64.", exception);
        }

        try
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = config.CopyKey();
            using var decryptor = aes.CreateDecryptor();
            var plaintext = decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
            return StrictUtf8.GetString(plaintext);
        }
        catch (CryptographicException exception)
        {
            throw new TextAssetDecodeException("m_Script cannot be decrypted with the configured AES settings.", exception);
        }
        catch (DecoderFallbackException exception)
        {
            throw new TextAssetDecodeException("Decrypted m_Script is not valid UTF-8.", exception);
        }
    }

    public static string Encode(string xml, CryptoConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(config);

        byte[] plaintext;
        try
        {
            plaintext = StrictUtf8.GetBytes(xml);
        }
        catch (EncoderFallbackException exception)
        {
            throw new TextAssetDecodeException("XML cannot be encoded as UTF-8.", exception);
        }

        try
        {
            using var aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = config.CopyKey();
            using var encryptor = aes.CreateEncryptor();
            var ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
            return Convert.ToBase64String(ciphertext);
        }
        catch (CryptographicException exception)
        {
            throw new TextAssetDecodeException("XML cannot be encrypted with the configured AES settings.", exception);
        }
    }
}
