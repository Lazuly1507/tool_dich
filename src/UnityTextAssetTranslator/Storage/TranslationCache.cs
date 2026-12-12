using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UnityTextAssetTranslator.Storage;

public sealed class TranslationCache
{
    private readonly string _path;
    private readonly Dictionary<string, string> _translations;
    private bool _dirty;

    private TranslationCache(string path, Dictionary<string, string> translations)
    {
        _path = Path.GetFullPath(path);
        _translations = translations;
    }

    public static TranslationCache Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        EnsureRegularCachePath(fullPath);
        if (!File.Exists(fullPath))
        {
            return new TranslationCache(fullPath, new Dictionary<string, string>(StringComparer.Ordinal));
        }

        string json;
        try
        {
            json = File.ReadAllText(fullPath, new UTF8Encoding(false, true));
        }
        catch (FileNotFoundException exception)
        {
            throw new TranslationCacheException("Translation cache file disappeared while being read.", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new TranslationCacheException("Translation cache file cannot be read.", exception);
        }
        catch (IOException exception)
        {
            throw new TranslationCacheException("Translation cache file cannot be read.", exception);
        }
        catch (DecoderFallbackException exception)
        {
            throw new TranslationCacheException("Translation cache is not valid UTF-8.", exception);
        }

        Dictionary<string, string>? translations;
        try
        {
            translations = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        }
        catch (JsonException exception)
        {
            throw new TranslationCacheException("Translation cache is malformed.", exception);
        }

        if (translations is null ||
            translations.Any(entry =>
                entry.Key.Length != 64 ||
                !entry.Key.All(Uri.IsHexDigit) ||
                entry.Value is null))
        {
            throw new TranslationCacheException("Translation cache has an invalid shape.");
        }

        return new TranslationCache(fullPath, new Dictionary<string, string>(translations, StringComparer.Ordinal));
    }

    public bool TryGet(string key, out string translation) => _translations.TryGetValue(key, out translation!);

    public void Set(string key, string translation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(translation);
        _translations[key] = translation;
        _dirty = true;
    }

    public void Remove(string key)
    {
        if (_translations.Remove(key))
        {
            _dirty = true;
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!_dirty)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(directory))
        {
            throw new TranslationCacheException("Translation cache path has no parent directory.");
        }

        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            EnsureRegularCachePath(_path);
            var json = JsonSerializer.Serialize(_translations, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(temporaryPath, json, new UTF8Encoding(false), cancellationToken);
            EnsureRegularCachePath(_path);
            File.Move(temporaryPath, _path, overwrite: true);
            _dirty = false;
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new TranslationCacheException("Translation cache cannot be written.", exception);
        }
        catch (IOException exception)
        {
            throw new TranslationCacheException("Translation cache cannot be written.", exception);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static void EnsureRegularCachePath(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return;
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new TranslationCacheException("Translation cache path cannot be inspected.", exception);
        }
        catch (IOException exception)
        {
            throw new TranslationCacheException("Translation cache path cannot be inspected.", exception);
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new TranslationCacheException("Translation cache path must be a regular file.");
        }
    }

    public static string CreateKey(string sourceText, string sourceLanguage, string targetLanguage, string provider)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);

        var cacheIdentity = $"{provider}\0{sourceLanguage}\0{targetLanguage}\0{sourceText}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheIdentity)));
    }
}
