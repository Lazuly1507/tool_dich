using UnityTextAssetTranslator.Input;

namespace UnityTextAssetTranslator.Tests.Processing;

public sealed class AssetScannerTests
{
    [Fact]
    public void FindJsonFiles_ReturnsOnlyJsonWithinInputRecursively()
    {
        using var temp = new TemporaryDirectory();
        var input = Path.Combine(temp.Path, "input");
        var nested = Path.Combine(input, "nested");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(input, "sheet.JSON"), "{}");
        File.WriteAllText(Path.Combine(nested, "nested.json"), "{}");
        File.WriteAllText(Path.Combine(nested, "readme.txt"), "not json");
        File.WriteAllText(Path.Combine(temp.Path, "outside.json"), "{}");

        var files = AssetScanner.FindJsonFiles(input);

        Assert.Equal(2, files.Count);
        Assert.All(files, file => Assert.True(AssetScanner.IsWithinRoot(input, file)));
        Assert.Contains(files, file => Path.GetFileName(file) == "sheet.JSON");
        Assert.Contains(files, file => Path.GetFileName(file) == "nested.json");
    }

    [Fact]
    public void FindJsonFiles_RejectsMissingInputDirectory()
    {
        using var temp = new TemporaryDirectory();

        Assert.Throws<AssetScannerException>(() => AssetScanner.FindJsonFiles(Path.Combine(temp.Path, "missing")));
    }

    [Theory]
    [InlineData("C:\\input", "C:\\input\\sheet.json", true)]
    [InlineData("C:\\input", "C:\\input-other\\sheet.json", false)]
    [InlineData("C:\\input", "C:\\outside\\sheet.json", false)]
    public void IsWithinRoot_RejectsPrefixSiblingAndParentPaths(string root, string path, bool expected) =>
        Assert.Equal(expected, AssetScanner.IsWithinRoot(root, path));

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
