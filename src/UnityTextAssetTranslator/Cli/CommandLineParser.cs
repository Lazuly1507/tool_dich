using System.Collections.ObjectModel;

namespace UnityTextAssetTranslator.Cli;

public static class CommandLineParser
{
    private static readonly IReadOnlyDictionary<string, bool> ValueOptions =
        new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["--input"] = true,
            ["--output"] = true,
            ["--crypto-config"] = true,
            ["--reference-source"] = true,
            ["--reference-translated"] = true,
            ["--reference-crypto-config"] = true,
            ["--update-from-source"] = true,
            ["--update-from-translated"] = true,
            ["--update-crypto-config"] = true,
            ["--provider"] = true,
            ["--source-lang"] = true,
            ["--target-lang"] = true,
            ["--sheet"] = true,
            ["--sheet-filter"] = true,
            ["--entry-xpath"] = true
        });

    private static readonly HashSet<string> FlagOptions =
    [
        "--list-only",
        "--dry-run",
        "--all-sheets",
        "--confirm-remote"
    ];

    public static RunOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            if (ValueOptions.ContainsKey(option))
            {
                if (values.ContainsKey(option))
                {
                    throw new CommandLineException($"Option '{option}' may only be specified once.");
                }

                if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new CommandLineException($"Option '{option}' requires a value.");
                }

                values.Add(option, args[++index]);
            }
            else if (FlagOptions.Contains(option))
            {
                if (!flags.Add(option))
                {
                    throw new CommandLineException($"Option '{option}' may only be specified once.");
                }
            }
            else
            {
                throw new CommandLineException($"Unknown option '{option}'. Credentials must not be passed as command-line options.");
            }
        }

        var input = Required(values, "--input");
        var listOnly = flags.Contains("--list-only");
        var dryRun = flags.Contains("--dry-run");
        var allSheets = flags.Contains("--all-sheets");
        var sheetName = Optional(values, "--sheet");
        var referenceSourceDirectory = Optional(values, "--reference-source");
        var referenceTranslatedDirectory = Optional(values, "--reference-translated");
        var referenceCryptoConfigPath = Optional(values, "--reference-crypto-config");
        var updateSourceDirectory = Optional(values, "--update-from-source");
        var updateTranslatedDirectory = Optional(values, "--update-from-translated");
        var updateCryptoConfigPath = Optional(values, "--update-crypto-config");

        if (listOnly && dryRun)
        {
            throw new CommandLineException("--list-only and --dry-run cannot be combined.");
        }

        if (listOnly)
        {
            RejectOptions(
                values,
                "--output",
                "--crypto-config",
                "--reference-source",
                "--reference-translated",
                "--reference-crypto-config",
                "--update-from-source",
                "--update-from-translated",
                "--update-crypto-config",
                "--provider",
                "--source-lang",
                "--target-lang");
        }
        else if (dryRun)
        {
            RejectOptions(values, "--output", "--provider", "--source-lang", "--target-lang");
            _ = Required(values, "--crypto-config");
        }
        else
        {
            _ = Required(values, "--output");
            _ = Required(values, "--crypto-config");
            _ = Required(values, "--provider");
            _ = Required(values, "--source-lang");
            _ = Required(values, "--target-lang");

            if (allSheets == (sheetName is not null))
            {
                throw new CommandLineException("Translation requires exactly one of '--sheet <m_Name>' or '--all-sheets'.");
            }

            if (values.TryGetValue("--provider", out var providerValue) &&
                !TryParseProvider(providerValue, out _))
            {
                throw new CommandLineException("Option '--provider' must be one of: mock, google, gemini, deepl, copilot.");
            }
        }

        var hasReferenceSource = values.ContainsKey("--reference-source");
        var hasReferenceTranslated = values.ContainsKey("--reference-translated");
        if (hasReferenceSource != hasReferenceTranslated)
        {
            throw new CommandLineException(
                "Options '--reference-source' and '--reference-translated' must be specified together.");
        }

        if (values.ContainsKey("--reference-crypto-config") &&
            (!hasReferenceSource || !hasReferenceTranslated))
        {
            throw new CommandLineException(
                "Option '--reference-crypto-config' requires both '--reference-source' and '--reference-translated'.");
        }

        var hasUpdateSource = values.ContainsKey("--update-from-source");
        var hasUpdateTranslated = values.ContainsKey("--update-from-translated");
        if (hasUpdateSource != hasUpdateTranslated)
        {
            throw new CommandLineException(
                "Options '--update-from-source' and '--update-from-translated' must be specified together.");
        }

        if (values.ContainsKey("--update-crypto-config") &&
            (!hasUpdateSource || !hasUpdateTranslated))
        {
            throw new CommandLineException(
                "Option '--update-crypto-config' requires both '--update-from-source' and '--update-from-translated'.");
        }

        foreach (var (option, value) in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new CommandLineException($"Option '{option}' must not be empty.");
            }
        }

        return new RunOptions(
            input,
            Optional(values, "--output"),
            Optional(values, "--crypto-config"),
            referenceSourceDirectory,
            referenceTranslatedDirectory,
            referenceCryptoConfigPath,
            updateSourceDirectory,
            updateTranslatedDirectory,
            updateCryptoConfigPath,
            ParseProvider(Optional(values, "--provider")),
            Optional(values, "--source-lang"),
            Optional(values, "--target-lang"),
            sheetName,
            Optional(values, "--sheet-filter"),
            Optional(values, "--entry-xpath") ?? "//entry",
            listOnly,
            dryRun,
            allSheets,
            flags.Contains("--confirm-remote"));
    }

    private static string Required(IReadOnlyDictionary<string, string> values, string option)
    {
        if (!values.TryGetValue(option, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new CommandLineException($"Required option '{option}' is missing or empty.");
        }

        return value;
    }

    private static string? Optional(IReadOnlyDictionary<string, string> values, string option) =>
        values.TryGetValue(option, out var value) ? value : null;

    private static TranslationProviderKind? ParseProvider(string? value) =>
        TryParseProvider(value, out var provider) ? provider : null;

    private static bool TryParseProvider(string? value, out TranslationProviderKind provider)
    {
        switch (value?.ToLowerInvariant())
        {
            case "mock":
                provider = TranslationProviderKind.Mock;
                return true;
            case "google":
                provider = TranslationProviderKind.Google;
                return true;
            case "gemini":
                provider = TranslationProviderKind.Gemini;
                return true;
            case "deepl":
                provider = TranslationProviderKind.DeepL;
                return true;
            case "copilot":
                provider = TranslationProviderKind.Copilot;
                return true;
            default:
                provider = default;
                return false;
        }
    }

    private static void RejectOptions(IReadOnlyDictionary<string, string> values, params string[] options)
    {
        var supplied = options.FirstOrDefault(values.ContainsKey);
        if (supplied is not null)
        {
            throw new CommandLineException($"Option '{supplied}' is not valid for this mode.");
        }
    }
}
