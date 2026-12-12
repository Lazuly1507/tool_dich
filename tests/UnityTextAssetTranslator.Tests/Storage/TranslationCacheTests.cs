using System.Diagnostics;
using UnityTextAssetTranslator.Storage;

namespace UnityTextAssetTranslator.Tests.Storage;

public sealed class TranslationCacheTests
{
    [Fact]
    public void Load_RejectsReparsePointCachePath()
    {
        using var fixture = new Fixture();
        var cachePath = Path.Combine(fixture.Output, ".translation-cache.json");
        var target = Path.Combine(fixture.Root, "outside-cache");
        Directory.CreateDirectory(target);
        CreateDirectoryLink(cachePath, target);

        var exception = Assert.Throws<TranslationCacheException>(() => TranslationCache.Load(cachePath));

        Assert.Equal("Translation cache path must be a regular file.", exception.Message);
    }

    [Fact]
    public async Task Save_RejectsReparsePointCachePath()
    {
        using var fixture = new Fixture();
        var cachePath = Path.Combine(fixture.Output, ".translation-cache.json");
        var target = Path.Combine(fixture.Root, "outside-cache");
        Directory.CreateDirectory(target);
        var cache = TranslationCache.Load(cachePath);
        cache.Set(new string('a', 64), "translation");
        CreateDirectoryLink(cachePath, target);

        var exception = await Assert.ThrowsAsync<TranslationCacheException>(() => cache.SaveAsync());

        Assert.Equal("Translation cache path must be a regular file.", exception.Message);
        Assert.False(File.Exists(Path.Combine(target, ".translation-cache.json")));
    }

    private static void CreateDirectoryLink(string linkPath, string targetPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        }) ?? throw new InvalidOperationException("Could not create test junction.");
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Output = Path.Combine(Root, "output");
            Directory.CreateDirectory(Output);
        }

        public string Root { get; }
        public string Output { get; }

        public void Dispose()
        {
            var cachePath = Path.Combine(Output, ".translation-cache.json");
            if (Directory.Exists(cachePath))
            {
                Directory.Delete(cachePath);
            }

            Directory.Delete(Root, recursive: true);
        }
    }
}
