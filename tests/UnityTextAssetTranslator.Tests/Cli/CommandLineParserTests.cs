using UnityTextAssetTranslator.Cli;

namespace UnityTextAssetTranslator.Tests.Cli;

public sealed class CommandLineParserTests
{
    [Fact]
    public void Parse_TranslationRequiresExplicitSheetScope()
    {
        var exception = Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi"
        ]));

        Assert.Contains("--sheet", exception.Message, StringComparison.Ordinal);
        Assert.Contains("--all-sheets", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_TranslationAcceptsOneSheetAndRequiredOptions()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI",
            "--sheet-filter", "EN_*",
            "--entry-xpath", "//entry"
        ]);

        Assert.Equal("EN_UI", options.SheetName);
        Assert.Equal("EN_*", options.SheetFilter);
        Assert.Equal("//entry", options.EntryXPath);
        Assert.False(options.AllSheets);
        Assert.False(options.ListOnly);
        Assert.False(options.DryRun);
    }

    [Fact]
    public void Parse_AcceptsCopilotAsTranslationProvider()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "copilot",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI"
        ]);

        Assert.Equal(TranslationProviderKind.Copilot, options.Provider);
    }

    [Fact]
    public void Parse_AcceptsGeminiAsTranslationProvider()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "gemini",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI"
        ]);

        Assert.Equal(TranslationProviderKind.Gemini, options.Provider);
    }

    [Fact]
    public void Parse_AcceptsExplicitAllSheets()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--all-sheets"
        ]);

        Assert.True(options.AllSheets);
        Assert.Null(options.SheetName);
    }

    [Fact]
    public void Parse_ListOnlyNeedsNoCryptoOrProvider()
    {
        var options = CommandLineParser.Parse(["--input", "input", "--list-only", "--sheet-filter", "EN_*"]);

        Assert.True(options.ListOnly);
        Assert.Equal("EN_*", options.SheetFilter);
        Assert.Null(options.CryptoConfigPath);
        Assert.Null(options.Provider);
    }

    [Fact]
    public void Parse_DryRunNeedsCryptoButDoesNotNeedProvider()
    {
        var options = CommandLineParser.Parse(["--input", "input", "--crypto-config", "crypto.json", "--dry-run"]);

        Assert.True(options.DryRun);
        Assert.Null(options.Provider);
        Assert.Null(options.OutputDirectory);
    }

    [Fact]
    public void Parse_TranslationAcceptsReferenceDirectoriesAndOptionalCryptoConfig()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI",
            "--reference-source", "reference-source",
            "--reference-translated", "reference-translated",
            "--reference-crypto-config", "reference-crypto.json"
        ]);

        Assert.Equal("reference-source", options.ReferenceSourceDirectory);
        Assert.Equal("reference-translated", options.ReferenceTranslatedDirectory);
        Assert.Equal("reference-crypto.json", options.ReferenceCryptoConfigPath);
    }

    [Fact]
    public void Parse_TranslationAcceptsUpdateDirectoriesAndOptionalCryptoConfig()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "current",
            "--output", "output",
            "--crypto-config", "current-crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI",
            "--update-from-source", "old-source",
            "--update-from-translated", "old-translated",
            "--update-crypto-config", "old-crypto.json"
        ]);

        Assert.Equal("old-source", options.UpdateSourceDirectory);
        Assert.Equal("old-translated", options.UpdateTranslatedDirectory);
        Assert.Equal("old-crypto.json", options.UpdateCryptoConfigPath);
    }

    [Fact]
    public void Parse_DryRunAcceptsUpdateDirectoriesWithoutProvider()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "current",
            "--crypto-config", "current-crypto.json",
            "--dry-run",
            "--update-from-source", "old-source",
            "--update-from-translated", "old-translated"
        ]);

        Assert.True(options.DryRun);
        Assert.Equal("old-source", options.UpdateSourceDirectory);
        Assert.Equal("old-translated", options.UpdateTranslatedDirectory);
        Assert.Null(options.UpdateCryptoConfigPath);
    }

    [Theory]
    [InlineData("--update-from-source")]
    [InlineData("--update-from-translated")]
    public void Parse_RejectsIncompleteUpdateDirectoryPair(string missingOption)
    {
        var args = new List<string>
        {
            "--input", "current",
            "--crypto-config", "crypto.json",
            "--dry-run",
            "--update-from-source", "old-source",
            "--update-from-translated", "old-translated"
        };
        args.RemoveAt(args.IndexOf(missingOption) + 1);
        args.RemoveAt(args.IndexOf(missingOption));

        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(args.ToArray()));
    }

    [Fact]
    public void Parse_RejectsUpdateCryptoConfigWithoutDirectoryPair()
    {
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "current",
            "--crypto-config", "crypto.json",
            "--dry-run",
            "--update-crypto-config", "old-crypto.json"
        ]));
    }

    [Fact]
    public void Parse_RejectsUpdateOptionsInListOnlyMode()
    {
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "current",
            "--list-only",
            "--update-from-source", "old-source",
            "--update-from-translated", "old-translated"
        ]));
    }

    [Fact]
    public void Parse_DryRunAcceptsReferenceDirectoriesWithoutProvider()
    {
        var options = CommandLineParser.Parse(
        [
            "--input", "input",
            "--crypto-config", "crypto.json",
            "--dry-run",
            "--reference-source", "reference-source",
            "--reference-translated", "reference-translated"
        ]);

        Assert.Equal("reference-source", options.ReferenceSourceDirectory);
        Assert.Equal("reference-translated", options.ReferenceTranslatedDirectory);
        Assert.Null(options.ReferenceCryptoConfigPath);
    }

    [Theory]
    [InlineData("--reference-source")]
    [InlineData("--reference-translated")]
    public void Parse_RejectsIncompleteReferenceDirectoryPair(string missingOption)
    {
        var args = new List<string>
        {
            "--input", "input",
            "--crypto-config", "crypto.json",
            "--dry-run",
            "--reference-source", "reference-source",
            "--reference-translated", "reference-translated"
        };
        args.RemoveAt(args.IndexOf(missingOption) + 1);
        args.RemoveAt(args.IndexOf(missingOption));

        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(args.ToArray()));
    }

    [Fact]
    public void Parse_RejectsReferenceCryptoConfigWithoutDirectoryPair()
    {
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "input",
            "--crypto-config", "crypto.json",
            "--dry-run",
            "--reference-crypto-config", "reference-crypto.json"
        ]));
    }

    [Fact]
    public void Parse_RejectsReferenceOptionsInListOnlyMode()
    {
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "input",
            "--list-only",
            "--reference-source", "reference-source",
            "--reference-translated", "reference-translated"
        ]));

        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
        [
            "--input", "input",
            "--list-only",
            "--reference-crypto-config", "reference-crypto.json"
        ]));
    }

    [Fact]
    public void Parse_RejectsConflictingModesAndScopes()
    {
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
            ["--input", "input", "--list-only", "--dry-run"]));
        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
            [
                "--input", "input",
                "--output", "output",
                "--crypto-config", "crypto.json",
                "--provider", "mock",
                "--source-lang", "en",
                "--target-lang", "vi",
                "--sheet", "EN_UI",
                "--all-sheets"
            ]));
    }

    [Fact]
    public void Parse_RejectsUnknownOptionsIncludingCredentialArguments()
    {
        var exception = Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(
            ["--input", "input", "--api-key", "must-not-be-accepted"]));

        Assert.Contains("--api-key", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("must-not-be-accepted", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--provider", "1")]
    [InlineData("--sheet-filter", "")]
    [InlineData("--entry-xpath", "")]
    public void Parse_RejectsInvalidEnumAndEmptyOptionValues(string option, string value)
    {
        var args = new List<string>
        {
            "--input", "input",
            "--output", "output",
            "--crypto-config", "crypto.json",
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_UI"
        };
        var optionIndex = args.IndexOf(option);
        if (optionIndex >= 0)
        {
            args[optionIndex + 1] = value;
        }
        else
        {
            args.Add(option);
            args.Add(value);
        }

        Assert.Throws<CommandLineException>(() => CommandLineParser.Parse(args.ToArray()));
    }
}
