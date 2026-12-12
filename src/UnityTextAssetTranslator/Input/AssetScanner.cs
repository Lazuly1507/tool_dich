namespace UnityTextAssetTranslator.Input;

public static class AssetScanner
{
    public static IReadOnlyList<string> FindJsonFiles(string inputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputDirectory);
        try
        {
            var root = Path.GetFullPath(inputDirectory);
            if (!Directory.Exists(root))
            {
                throw new AssetScannerException("Input directory does not exist.");
            }

            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            {
                throw new AssetScannerException("Input directory must not be a reparse point.");
            }

            var files = new List<string>();
            var pendingDirectories = new Stack<string>();
            pendingDirectories.Push(root);

            while (pendingDirectories.TryPop(out var currentDirectory))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(currentDirectory))
                {
                    var fullPath = Path.GetFullPath(entry);
                    if (!IsWithinRoot(root, fullPath))
                    {
                        throw new AssetScannerException("Input traversal resolved outside the input directory.");
                    }

                    var attributes = File.GetAttributes(fullPath);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pendingDirectories.Push(fullPath);
                    }
                    else if (Path.GetExtension(fullPath).Equals(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(fullPath);
                    }
                }
            }

            return files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new AssetScannerException("Input directory cannot be read.", exception);
        }
        catch (DirectoryNotFoundException exception)
        {
            throw new AssetScannerException("An input directory disappeared during scanning.", exception);
        }
        catch (IOException exception)
        {
            throw new AssetScannerException("Input directory cannot be scanned.", exception);
        }
        catch (ArgumentException exception)
        {
            throw new AssetScannerException("Input directory path is invalid.", exception);
        }
        catch (NotSupportedException exception)
        {
            throw new AssetScannerException("Input directory path is invalid.", exception);
        }
    }

    public static bool IsWithinRoot(string root, string path)
    {
        var relativePath = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relativePath) &&
               !relativePath.Equals("..", StringComparison.Ordinal) &&
               !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }
}
