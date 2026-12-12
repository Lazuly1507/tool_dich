using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using UnityTextAssetTranslator.Cli;
using UnityTextAssetTranslator.Configuration;
using UnityTextAssetTranslator.Crypto;
using UnityTextAssetTranslator.Input;
using UnityTextAssetTranslator.Processing;
using UnityTextAssetTranslator.Storage;
using UnityTextAssetTranslator.Translation;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Tests.Processing;

public sealed class TranslationRunnerTests
{
    [Fact]
    public async Task ListOnly_ListsNamesWithoutDecryptingOrCallingProvider()
    {
        using var fixture = new Fixture();
        fixture.WriteRawAsset("nested\\invalid.json", "EN_TEST", "not-base64");

        var runner = new TranslationRunner(provider: null, inputIsInteractive: () => false);
        var report = await runner.RunAsync(CommandLineParser.Parse(
            ["--input", fixture.Input, "--list-only"]));

        Assert.Equal(1, report.FilesSucceeded);
        Assert.Contains("EN_TEST", report.Files.Single().SheetName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListOnly_AppliesSheetNameWildcardFilter()
    {
        using var fixture = new Fixture();
        fixture.WriteRawAsset("one.json", "EN_UI", "not-base64");
        fixture.WriteRawAsset("two.json", "FR_UI", "not-base64");
        var runner = new TranslationRunner(provider: null, inputIsInteractive: () => false);

        var report = await runner.RunAsync(CommandLineParser.Parse(
            ["--input", fixture.Input, "--list-only", "--sheet-filter", "EN_*"]));

        Assert.Equal(2, report.FilesDiscovered);
        Assert.Equal("EN_UI", Assert.Single(report.Files).SheetName);
    }

    [Fact]
    public async Task DryRun_DecodesXmlAndCountsEligibleEntriesWithoutCallingProvider()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello {0}</entry><entry id=\"2\">{0}\n</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["should not run"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var report = await runner.RunAsync(CommandLineParser.Parse(
            ["--input", fixture.Input, "--crypto-config", fixture.CryptoConfig, "--dry-run"]));

        Assert.Equal(1, report.FilesSucceeded);
        Assert.Equal(1, report.EntriesEligible);
        Assert.Equal(1, report.EntriesSkipped);
        Assert.Equal(0, provider.CallCount);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task MockTranslation_WritesRoundTripOutputAndLeavesSourceBytesUntouched()
    {
        using var fixture = new Fixture();
        var sourcePath = fixture.WriteAsset("EN_UI", "<root><entry id=\"welcome\">Hello {0}</entry></root>", "nested\\ui.json");
        var originalBytes = File.ReadAllBytes(sourcePath);
        var runner = new TranslationRunner(
            new MockTranslationProvider((text, _) => text.Replace("Hello", "Xin chao", StringComparison.Ordinal)),
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);
        var options = fixture.TranslationOptions("--sheet", "EN_UI");

        var report = await runner.RunAsync(options);

        Assert.Equal(1, report.FilesSucceeded);
        Assert.Equal(1, report.EntriesTranslated);
        Assert.Equal(originalBytes, File.ReadAllBytes(sourcePath));
        var outputPath = Path.Combine(fixture.Output, "nested", "ui.json");
        var outputJson = JsonNode.Parse(await File.ReadAllTextAsync(outputPath))!.AsObject();
        Assert.Equal("keep", outputJson["other"]!["value"]!.GetValue<string>());
        var textAsset = TextAssetJsonDocument.Parse(await File.ReadAllTextAsync(outputPath));
        var xml = XDocument.Parse(TextAssetCodec.Decode(textAsset.Script, fixture.Crypto), LoadOptions.PreserveWhitespace);
        var entry = xml.Descendants("entry").Single();
        Assert.Equal("welcome", entry.Attribute("id")!.Value);
        Assert.Contains("Xin chao", entry.Value, StringComparison.Ordinal);
        Assert.Contains("{0}", entry.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BadPayloadAndProviderFailureProduceNoOutputAndNoContentInReport()
    {
        using var fixture = new Fixture();
        fixture.WriteRawAsset("bad.json", "EN_BAD", "malformed-payload-secret");
        fixture.WriteAsset("EN_PROVIDER", "<root><entry id=\"1\">private game text</entry></root>", "provider.json");
        var provider = new CountingProvider("mock", (_, _, _) =>
            throw new TranslationProviderException("synthetic provider failure", TranslationFailureKind.ProviderError));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.TranslationOptions(allSheets: true));

        Assert.Equal(0, report.FilesSucceeded);
        Assert.Equal(2, report.FilesFailed);
        Assert.Contains(report.Files, result => result.Error is not null);
        Assert.DoesNotContain("private game text", string.Join(" ", report.Files.Select(result => result.Error)), StringComparison.Ordinal);
        Assert.DoesNotContain("malformed-payload-secret", string.Join(" ", report.Files.Select(result => result.Error)), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(fixture.Output, "bad.json")));
        Assert.False(File.Exists(Path.Combine(fixture.Output, "provider.json")));
    }

    [Fact]
    public async Task ChangedPlaceholderAbortsSheetAndIdentifiesEntryForReview()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello {0}</entry></root>");
        var provider = new CountingProvider("mock", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(_ => "placeholder removed").ToArray()));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.TranslationOptions("--sheet", "EN_TEST"));

        var result = Assert.Single(report.Files);
        Assert.False(result.Success);
        Assert.Equal(1, result.EntryNeedingReview);
        Assert.DoesNotContain("Hello", result.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(fixture.Output, "EN_TEST.json")));
    }

    [Fact]
    public async Task RemoteProviderRequiresConfirmationBeforeInvocationAndDisclosesDataCategories()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"secret-id\">private game text</entry></root>");
        var provider = new CountingProvider("google", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        using var output = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            new StringReader(string.Empty),
            output,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<RemoteConfirmationRequiredException>(() =>
            runner.RunAsync(fixture.RemoteTranslationOptions("google", "--sheet", "EN_TEST")));

        Assert.Equal(0, provider.CallCount);
        Assert.Contains("entry text", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("authentication credential", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private game text", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-id", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CopilotProviderDisclosureNamesCliAuthenticationWithoutClaimingAnApiKey()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello</entry></root>");
        var provider = new CountingProvider("copilot", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        using var output = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            new StringReader(string.Empty),
            output,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        var exception = await Assert.ThrowsAsync<RemoteConfirmationRequiredException>(() =>
            runner.RunAsync(fixture.RemoteTranslationOptions("copilot", "--sheet", "EN_TEST")));

        Assert.Equal(0, provider.CallCount);
        Assert.Contains("GitHub Copilot CLI", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("signed-in Copilot account", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stored locally", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("syncing is disabled", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not automatically deleted", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("API key", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Hello", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("reviewing the data disclosure", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeminiProviderDisclosureNamesGoogleAndApiKeyHeaderBeforeRemoteConfirmation()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello</entry></root>");
        var provider = new CountingProvider("gemini", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        using var output = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            new StringReader(string.Empty),
            output,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<RemoteConfirmationRequiredException>(() =>
            runner.RunAsync(fixture.RemoteTranslationOptions("gemini", "--sheet", "EN_TEST")));

        Assert.Equal(0, provider.CallCount);
        Assert.Contains("Google Gemini", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("x-goog-api-key", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Hello", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutputNestedInsideInputIsRejectedBeforeProviderInvocation()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["translated"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);
        var options = CommandLineParser.Parse(
        [
            "--input", fixture.Input,
            "--output", Path.Combine(fixture.Input, "output"),
            "--crypto-config", fixture.CryptoConfig,
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--sheet", "EN_TEST"
        ]);

        await Assert.ThrowsAsync<TranslationRunException>(() => runner.RunAsync(options));

        Assert.Equal(0, provider.CallCount);
        Assert.False(Directory.Exists(Path.Combine(fixture.Input, "output")));
    }

    [Fact]
    public async Task ReservedCacheOutputNameIsRejectedWithoutTouchingSource()
    {
        using var fixture = new Fixture();
        var sourcePath = fixture.WriteAsset("EN_CACHE", "<root><entry id=\"1\">Hello</entry></root>", ".translation-cache.json");
        var sourceBytes = File.ReadAllBytes(sourcePath);
        var provider = new CountingProvider("mock", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        await Assert.ThrowsAsync<TranslationRunException>(() =>
            runner.RunAsync(fixture.TranslationOptions(allSheets: true)));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(sourceBytes, File.ReadAllBytes(sourcePath));
        Assert.False(File.Exists(Path.Combine(fixture.Output, ".translation-cache.json")));
    }

    [Fact]
    public async Task MalformedTranslationCache_IsReportedAsControlledRunFailure()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello</entry></root>");
        Directory.CreateDirectory(fixture.Output);
        await File.WriteAllTextAsync(Path.Combine(fixture.Output, ".translation-cache.json"), "{");
        var runner = new TranslationRunner(new MockTranslationProvider(), inputIsInteractive: () => false);

        var exception = await Assert.ThrowsAsync<TranslationRunException>(() =>
            runner.RunAsync(fixture.TranslationOptions("--sheet", "EN_TEST")));

        Assert.Equal("Translation cache is malformed.", exception.Message);
    }

    [Fact]
    public async Task CacheSaveFailure_DoesNotMisclassifyLaterSheetsAsAuthenticationFailures()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_ONE", "<root><entry id=\"1\">First</entry></root>", "one.json");
        fixture.WriteAsset("EN_TWO", "<root><entry id=\"2\">Second</entry></root>", "two.json");
        var cachePath = Path.Combine(fixture.Output, ".translation-cache.json");
        var providerCalls = 0;
        var provider = new CountingProvider("mock", (texts, _, _) =>
        {
            if (++providerCalls == 1)
            {
                Directory.CreateDirectory(cachePath);
            }

            return Task.FromResult<IReadOnlyList<string>>(texts.ToArray());
        });
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.TranslationOptions(allSheets: true));

        Assert.Equal(2, provider.CallCount);
        Assert.Equal(2, report.FilesFailed);
        Assert.All(report.Files, result => Assert.Contains("Translation cache path must be a regular file.", result.Error, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemoteConfirmationFlagAllowsFakeProviderOnlyAfterDisclosure()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_TEST", "<root><entry id=\"1\">Hello</entry></root>");
        var provider = new CountingProvider("google", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.Select(text => text.Replace("Hello", "Hola", StringComparison.Ordinal)).ToArray()));
        using var output = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            new StringReader(string.Empty),
            output,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.RemoteTranslationOptions("google", "--sheet", "EN_TEST", "--confirm-remote"));

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, report.FilesSucceeded);
        Assert.Contains("Google", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("entry text", output.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Hello", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReferencesMatchBySheetNameAndProtectTermsGloballyWithoutChangingInputs()
    {
        using var fixture = new Fixture();
        var sourceReference = fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source-file.json", "Reference_UI",
            "<root><entry name=\"welcome\">Pinmaster gate</entry></root>");
        var translatedReference = fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "different-file-name.json", "reference_ui",
            "<root><entry name=\"welcome\">pinmaster gate</entry></root>");
        var current = fixture.WriteAsset(
            "Current_UI", "<root><entry name=\"current\">PINMASTER gate works</entry></root>");
        var referenceBytes = new[] { File.ReadAllBytes(sourceReference), File.ReadAllBytes(translatedReference) };
        var currentBytes = File.ReadAllBytes(current);
        var receivedText = string.Empty;
        var provider = new CountingProvider("mock", (texts, _, _) =>
        {
            receivedText = Assert.Single(texts);
            Assert.DoesNotContain("pinmaster", receivedText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gate", receivedText, StringComparison.OrdinalIgnoreCase);
            return Task.FromResult<IReadOnlyList<string>>(
                [receivedText.Replace("works", "translated", StringComparison.Ordinal)]);
        });
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.ReferencedTranslationOptions("--sheet", "Current_UI"));

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, report.MatchedReferenceSheets);
        Assert.Equal(1, report.MatchedReferenceEntries);
        Assert.Equal(0, report.MissingReferenceSheets);
        Assert.Equal(0, report.MissingReferenceEntries);
        Assert.Equal(2, report.RetainedTermCount);
        Assert.Equal(currentBytes, File.ReadAllBytes(current));
        Assert.Equal(referenceBytes[0], File.ReadAllBytes(sourceReference));
        Assert.Equal(referenceBytes[1], File.ReadAllBytes(translatedReference));
        var cacheContents = await File.ReadAllTextAsync(Path.Combine(fixture.Output, ".translation-cache.json"));
        Assert.DoesNotContain("pinmaster", cacheContents, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gate", cacheContents, StringComparison.OrdinalIgnoreCase);

        var output = TextAssetJsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(fixture.Output, "sheet.json")));
        var outputXml = XDocument.Parse(TextAssetCodec.Decode(output.Script, fixture.Crypto));
        Assert.Equal("PINMASTER gate translated", outputXml.Descendants("entry").Single().Value);
    }

    [Fact]
    public async Task MissingReferenceSheetsAndEntriesAreCountedAndSkipped()
    {
        using var fixture = new Fixture();
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source-only.json", "SOURCE_ONLY",
            "<root><entry name=\"source-entry\">Pinmaster</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "translated-only.json", "TRANSLATED_ONLY",
            "<root><entry name=\"translated-entry\">Pinmaster</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "matched-source.json", "MATCHED",
            "<root><entry name=\"source-entry\">gate</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "matched-translation.json", "matched",
            "<root><entry name=\"translated-entry\">gate</entry></root>");
        fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
        var provider = new CountingProvider("mock", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.ReferencedTranslationOptions("--sheet", "CURRENT"));

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, report.MatchedReferenceSheets);
        Assert.Equal(0, report.MatchedReferenceEntries);
        Assert.Equal(2, report.MissingReferenceSheets);
        Assert.Equal(2, report.MissingReferenceEntries);
        Assert.Equal(0, report.RetainedTermCount);
    }

    [Fact]
    public async Task Update_ReusesUnchangedEntriesAndTranslatesOnlyNewOrChangedEntries()
    {
        using var fixture = new Fixture();
        var currentPath = fixture.WriteAsset(
            "EN_UI",
            "<root><entry name=\"same\" id=\"1\">Hello <b>{0}</b></entry><entry name=\"changed\" id=\"2\">Changed line</entry><entry name=\"new\" id=\"3\">Brand new</entry></root>");
        var oldSourcePath = fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root><entry name=\"same\">Hello <b>{0}</b></entry><entry name=\"changed\">Old line</entry><entry name=\"removed\">Removed line</entry></root>");
        var oldTranslatedPath = fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translated.json", "en_ui",
            "<root><entry name=\"same\">Xin <b>{0}</b></entry><entry name=\"changed\">Dòng cũ</entry><entry name=\"removed\">Dòng đã xóa</entry></root>");
        var currentBytes = File.ReadAllBytes(currentPath);
        var oldSourceBytes = File.ReadAllBytes(oldSourcePath);
        var oldTranslatedBytes = File.ReadAllBytes(oldTranslatedPath);
        IReadOnlyList<string> sentTexts = [];
        var provider = new CountingProvider("mock", (texts, _, _) =>
        {
            sentTexts = texts.ToArray();
            return Task.FromResult<IReadOnlyList<string>>(texts.Select(text =>
                text.Replace("Changed", "Localized", StringComparison.Ordinal)
                    .Replace("Brand", "Localized", StringComparison.Ordinal)
                    .Replace("new", "entry", StringComparison.Ordinal)).ToArray());
        });
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.UpdateTranslationOptions("mock", "--sheet", "EN_UI"));

        Assert.Equal(1, report.FilesSucceeded);
        Assert.Equal(1, provider.CallCount);
        Assert.Equal(2, report.EntriesEligible);
        Assert.Equal(2, report.EntriesTranslated);
        Assert.Equal(1, report.EntriesReused);
        Assert.Equal(1, report.EntriesRemoved);
        Assert.Equal(2, sentTexts.Count);
        Assert.Contains(sentTexts, text => text.Contains("Changed", StringComparison.Ordinal));
        Assert.Contains(sentTexts, text => text.Contains("Brand", StringComparison.Ordinal));
        Assert.Equal(currentBytes, File.ReadAllBytes(currentPath));
        Assert.Equal(oldSourceBytes, File.ReadAllBytes(oldSourcePath));
        Assert.Equal(oldTranslatedBytes, File.ReadAllBytes(oldTranslatedPath));

        var outputPath = Path.Combine(fixture.Output, "sheet.json");
        var outputJson = JsonNode.Parse(await File.ReadAllTextAsync(outputPath))!.AsObject();
        Assert.Equal("keep", outputJson["other"]!["value"]!.GetValue<string>());
        var outputTextAsset = TextAssetJsonDocument.Parse(await File.ReadAllTextAsync(outputPath));
        var outputXml = XDocument.Parse(TextAssetCodec.Decode(outputTextAsset.Script, fixture.Crypto));
        var entries = outputXml.Descendants("entry").ToArray();
        Assert.Equal(["same", "changed", "new"], entries.Select(entry => (string?)entry.Attribute("name")));
        Assert.Equal("1", entries[0].Attribute("id")!.Value);
        Assert.Equal("Xin {0}", string.Concat(entries[0].Nodes().Select(node => node is XElement element ? element.Value : node.ToString())));
        Assert.Equal("Localized line", entries[1].Value);
        Assert.Equal("Localized entry", entries[2].Value);
    }

    [Fact]
    public async Task Update_DryRunReportsReuseAndRemovalWithoutOutputOrProviderCalls()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset(
            "EN_UI",
            "<root><entry name=\"same\">Same</entry><entry name=\"changed\">New</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root><entry name=\"same\">Same</entry><entry name=\"changed\">Old</entry><entry name=\"removed\">Gone</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translation.json", "EN_UI",
            "<root><entry name=\"same\">Giữ</entry><entry name=\"changed\">Cũ</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["must not run"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var report = await runner.RunAsync(fixture.UpdateDryRunOptions("--sheet", "EN_UI"));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(1, report.FilesSucceeded);
        Assert.Equal(1, report.EntriesEligible);
        Assert.Equal(1, report.EntriesReused);
        Assert.Equal(1, report.EntriesRemoved);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task Update_AllEntriesReusableDoesNotRequireRemoteConsentOrCallProvider()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_UI", "<root><entry name=\"same\">Same</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root><entry name=\"same\">Same</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translation.json", "EN_UI",
            "<root><entry name=\"same\">Giữ nguyên</entry></root>");
        var provider = new CountingProvider("google", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["must not run"]));
        using var disclosure = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            output: disclosure,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.UpdateTranslationOptions("google", "--sheet", "EN_UI"));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(1, report.FilesSucceeded);
        Assert.DoesNotContain("Remote data disclosure", disclosure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_ReusedTranslationPreservesMarkupNamespacesFromOldTranslation()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset(
            "EN_UI",
            "<root xmlns:p=\"urn:shared\"><entry name=\"same\">Hello <p:em>{0}</p:em></entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root xmlns:p=\"urn:shared\"><entry name=\"same\">Hello <p:em>{0}</p:em></entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translation.json", "EN_UI",
            "<root xmlns:p=\"urn:shared\"><entry name=\"same\">Xin <p:em>{0}</p:em></entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["must not run"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var report = await runner.RunAsync(fixture.UpdateTranslationOptions("mock", "--sheet", "EN_UI"));

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(1, report.FilesSucceeded);
        var output = TextAssetJsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(fixture.Output, "sheet.json")));
        var xml = XDocument.Parse(TextAssetCodec.Decode(output.Script, fixture.Crypto));
        var emphasized = xml.Descendants(XName.Get("em", "urn:shared")).Single();
        Assert.Equal("{0}", emphasized.Value);
        Assert.Equal("Xin {0}", xml.Descendants("entry").Single().Value);
    }

    [Fact]
    public async Task Update_DuplicateOldEntryNamesFailBeforeProviderOrOutput()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_UI", "<root><entry name=\"same\">Same</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root><entry name=\"same\">Same</entry><entry name=\"same\">Duplicate</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translation.json", "EN_UI",
            "<root><entry name=\"same\">Giữ</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["translated"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var exception = await Assert.ThrowsAsync<TranslationRunException>(() =>
            runner.RunAsync(fixture.UpdateTranslationOptions("mock", "--sheet", "EN_UI")));

        Assert.Equal("Update sheets or entries are duplicated or invalid.", exception.Message);
        Assert.Equal(0, provider.CallCount);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task Update_RejectsSameDirectoryForOldSourceAndOldTranslation()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_UI", "<root><entry name=\"same\">Same</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateSource, "old-source.json", "EN_UI",
            "<root><entry name=\"same\">Same</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["translated"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);
        var options = CommandLineParser.Parse(
        [
            "--input", fixture.Input,
            "--output", fixture.Output,
            "--crypto-config", fixture.CryptoConfig,
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--update-from-source", fixture.UpdateSource,
            "--update-from-translated", fixture.UpdateSource,
            "--sheet", "EN_UI"
        ]);

        var exception = await Assert.ThrowsAsync<TranslationRunException>(() => runner.RunAsync(options));

        Assert.Equal("Old source and translated update directories must be disjoint.", exception.Message);
        Assert.Equal(0, provider.CallCount);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task Update_RejectsCurrentInputReusedAsOldSource()
    {
        using var fixture = new Fixture();
        fixture.WriteAsset("EN_UI", "<root><entry name=\"same\">Same</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.UpdateTranslated, "old-translation.json", "EN_UI",
            "<root><entry name=\"same\">Bản cũ</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["translated"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);
        var options = CommandLineParser.Parse(
        [
            "--input", fixture.Input,
            "--output", fixture.Output,
            "--crypto-config", fixture.CryptoConfig,
            "--provider", "mock",
            "--source-lang", "en",
            "--target-lang", "vi",
            "--update-from-source", fixture.Input,
            "--update-from-translated", fixture.UpdateTranslated,
            "--sheet", "EN_UI"
        ]);

        var exception = await Assert.ThrowsAsync<TranslationRunException>(() => runner.RunAsync(options));

        Assert.Equal("Current input and old update directories must be disjoint.", exception.Message);
        Assert.Equal(0, provider.CallCount);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task DryRunBuildsReferenceGlossaryWithoutCallingProvider()
    {
        using var fixture = new Fixture();
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source.json", "REF",
            "<root><entry name=\"one\">Pinmaster</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "translated.json", "ref",
            "<root><entry name=\"one\">pinmaster</entry></root>");
        fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">PINMASTER works</entry></root>");
        var provider = new CountingProvider("mock", (_, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(["must not run"]));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var report = await runner.RunAsync(fixture.ReferencedDryRunOptions());

        Assert.Equal(0, provider.CallCount);
        Assert.Equal(1, report.MatchedReferenceSheets);
        Assert.Equal(1, report.MatchedReferenceEntries);
        Assert.Equal(1, report.RetainedTermCount);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task RemoteDisclosureStatesReferencesStayLocalAndNamesOnlySentContent()
    {
        using var fixture = new Fixture();
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source.json", "REF",
            "<root><entry name=\"one\">SecretReferenceWord</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "translated.json", "ref",
            "<root><entry name=\"one\">SecretReferenceWord</entry></root>");
        fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
        var provider = new CountingProvider("google", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        using var disclosure = new StringWriter();
        var runner = new TranslationRunner(
            provider,
            output: disclosure,
            inputIsInteractive: () => false,
            delay: (_, _) => Task.CompletedTask);

        await runner.RunAsync(fixture.ReferencedRemoteTranslationOptions(
            "google", "--sheet", "CURRENT", "--confirm-remote"));

        Assert.Equal(1, provider.CallCount);
        Assert.Contains("selected translated entry text", disclosure.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("opaque protection tokens for retained terms", disclosure.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reference sets are read and processed locally and are not sent", disclosure.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SecretReferenceWord", disclosure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateReferenceSheetOrEntryFailsBeforeConsentProviderOrOutput()
    {
        foreach (var duplicateSheet in new[] { true, false })
        {
            using var fixture = new Fixture();
            if (duplicateSheet)
            {
                fixture.WriteReferenceAsset(
                    fixture.ReferenceSource, "one.json", "DUPLICATE",
                    "<root><entry name=\"one\">SecretTerm</entry></root>");
                fixture.WriteReferenceAsset(
                    fixture.ReferenceSource, "two.json", "duplicate",
                    "<root><entry name=\"two\">SecretTerm</entry></root>");
                fixture.WriteReferenceAsset(
                    fixture.ReferenceTranslated, "translated.json", "DUPLICATE",
                    "<root><entry name=\"one\">SecretTerm</entry></root>");
            }
            else
            {
                fixture.WriteReferenceAsset(
                    fixture.ReferenceSource, "source.json", "REF",
                    "<root><entry name=\"duplicate\">SecretTerm</entry><entry name=\"duplicate\">SecretTerm</entry></root>");
                fixture.WriteReferenceAsset(
                    fixture.ReferenceTranslated, "translated.json", "ref",
                    "<root><entry name=\"duplicate\">SecretTerm</entry></root>");
            }

            fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
            var provider = new CountingProvider("google", (texts, _, _) =>
                Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
            using var disclosure = new StringWriter();
            var runner = new TranslationRunner(
                provider, output: disclosure, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

            var exception = await Assert.ThrowsAsync<TranslationRunException>(() =>
                runner.RunAsync(fixture.ReferencedRemoteTranslationOptions("google", "--sheet", "CURRENT")));

            Assert.Equal(0, provider.CallCount);
            Assert.DoesNotContain("Remote data disclosure", disclosure.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("SecretTerm", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(fixture.Output));
        }
    }

    [Fact]
    public async Task MissingReferenceEntryNameFailsBeforeProviderAndDoesNotLeakText()
    {
        using var fixture = new Fixture();
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source.json", "REF",
            "<root><entry>PrivateReferenceWord</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "translated.json", "ref",
            "<root><entry name=\"one\">PrivateReferenceWord</entry></root>");
        fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
        var provider = new CountingProvider("mock", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

        var exception = await Assert.ThrowsAsync<TranslationRunException>(() =>
            runner.RunAsync(fixture.ReferencedTranslationOptions("--sheet", "CURRENT")));

        Assert.Equal(0, provider.CallCount);
        Assert.DoesNotContain("PrivateReferenceWord", exception.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(fixture.Output));
    }

    [Fact]
    public async Task InvalidReferencePayloadOrCryptoConfigurationFailsBeforeProvider()
    {
        foreach (var invalidCrypto in new[] { false, true })
        {
            using var fixture = new Fixture();
            fixture.WriteReferenceAsset(
                fixture.ReferenceSource, "source.json", "REF",
                "<root><entry name=\"one\">Pinmaster</entry></root>");
            if (invalidCrypto)
            {
                fixture.WriteReferenceAsset(
                    fixture.ReferenceTranslated, "translated.json", "ref",
                    "<root><entry name=\"one\">pinmaster</entry></root>");
                File.WriteAllText(fixture.BadReferenceCryptoConfig, """{"algorithm":"AES","mode":"ECB","padding":"PKCS7","keyFormat":"Base64","key":"reference-secret","encoding":"UTF-8"}""");
            }
            else
            {
                fixture.WriteRawReferenceAsset(fixture.ReferenceTranslated, "translated.json", "ref", "payload-secret");
            }

            fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
            var provider = new CountingProvider("mock", (texts, _, _) =>
                Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
            var runner = new TranslationRunner(provider, inputIsInteractive: () => false);
            var options = fixture.ReferencedTranslationOptions("--sheet", "CURRENT");
            if (invalidCrypto)
            {
                options = fixture.ReferencedTranslationOptionsWithCrypto(
                    fixture.BadReferenceCryptoConfig, "--sheet", "CURRENT");
            }

            var exception = await Assert.ThrowsAsync<TranslationRunException>(() => runner.RunAsync(options));

            Assert.Equal(0, provider.CallCount);
            Assert.DoesNotContain("reference-secret", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("payload-secret", exception.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(fixture.Output));
        }
    }

    [Fact]
    public async Task MalformedReferenceJsonOrXmlFailsBeforeProviderWithoutLeakingContents()
    {
        foreach (var malformedJson in new[] { true, false })
        {
            using var fixture = new Fixture();
            fixture.WriteReferenceAsset(
                fixture.ReferenceSource, "source.json", "REF",
                "<root><entry name=\"one\">SecretReferenceWord</entry></root>");
            if (malformedJson)
            {
                var invalidJsonPath = Path.Combine(fixture.ReferenceTranslated, "translated.json");
                Directory.CreateDirectory(fixture.ReferenceTranslated);
                await File.WriteAllTextAsync(invalidJsonPath, """{"m_Name":"SecretReferenceSheet","m_Script":}""");
            }
            else
            {
                fixture.WriteReferenceAsset(
                    fixture.ReferenceTranslated, "translated.json", "ref",
                    "<root><entry name=\"one\">SecretReferenceWord</entry>");
            }

            fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
            var provider = new CountingProvider("mock", (texts, _, _) =>
                Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
            var runner = new TranslationRunner(provider, inputIsInteractive: () => false);

            var exception = await Assert.ThrowsAsync<TranslationRunException>(() =>
                runner.RunAsync(fixture.ReferencedTranslationOptions("--sheet", "CURRENT")));

            Assert.Equal(0, provider.CallCount);
            Assert.DoesNotContain("SecretReferenceWord", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("SecretReferenceSheet", exception.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(fixture.Output));
        }
    }

    [Fact]
    public async Task OutputDirectoryOverlappingEitherReferenceRootIsRejectedBeforeProvider()
    {
        foreach (var outputLocation in new[] { 0, 1, 2 })
        {
            using var fixture = new Fixture();
            fixture.WriteReferenceAsset(
                fixture.ReferenceSource, "source.json", "REF",
                "<root><entry name=\"one\">Pinmaster</entry></root>");
            fixture.WriteReferenceAsset(
                fixture.ReferenceTranslated, "translated.json", "ref",
                "<root><entry name=\"one\">pinmaster</entry></root>");
            fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Translate this</entry></root>");
            var output = outputLocation switch
            {
                0 => Path.Combine(fixture.ReferenceSource, "output"),
                1 => Path.Combine(fixture.ReferenceTranslated, "output"),
                _ => fixture.Root
            };
            var provider = new CountingProvider("mock", (texts, _, _) =>
                Task.FromResult<IReadOnlyList<string>>(texts.ToArray()));
            var runner = new TranslationRunner(provider, inputIsInteractive: () => false);
            var options = fixture.ReferencedTranslationOptionsAtOutput(output, "--sheet", "CURRENT");

            await Assert.ThrowsAsync<TranslationRunException>(() => runner.RunAsync(options));

            Assert.Equal(0, provider.CallCount);
            Assert.False(Directory.Exists(Path.Combine(fixture.ReferenceSource, "output")));
        }
    }

    [Fact]
    public async Task OldUnprotectedCacheEntryCannotBypassNewReferenceTermProtection()
    {
        using var fixture = new Fixture();
        fixture.WriteReferenceAsset(
            fixture.ReferenceSource, "source.json", "REF",
            "<root><entry name=\"one\">Pinmaster</entry></root>");
        fixture.WriteReferenceAsset(
            fixture.ReferenceTranslated, "translated.json", "ref",
            "<root><entry name=\"one\">pinmaster</entry></root>");
        fixture.WriteAsset("CURRENT", "<root><entry name=\"1\">Pinmaster works</entry></root>");
        Directory.CreateDirectory(fixture.Output);
        var inputEntry = XDocument.Parse("<entry>Pinmaster works</entry>").Root!;
        var oldProtectedText = ProtectedContent.Prepare(inputEntry).ProtectedText;
        var oldCacheKey = TranslationCache.CreateKey(oldProtectedText, "en", "vi", "mock");
        var oldCachedText = oldProtectedText.Replace("Pinmaster", "TranslatedTerm", StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            Path.Combine(fixture.Output, ".translation-cache.json"),
            JsonSerializer.Serialize(new Dictionary<string, string> { [oldCacheKey] = oldCachedText }));
        var provider = new CountingProvider("mock", (texts, _, _) =>
            Task.FromResult<IReadOnlyList<string>>(
                texts.Select(text => text.Replace("works", "translated", StringComparison.Ordinal)).ToArray()));
        var runner = new TranslationRunner(provider, inputIsInteractive: () => false, delay: (_, _) => Task.CompletedTask);

        var report = await runner.RunAsync(fixture.ReferencedTranslationOptions("--sheet", "CURRENT"));

        Assert.Equal(1, provider.CallCount);
        Assert.Equal(1, report.FilesSucceeded);
        var output = TextAssetJsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(fixture.Output, "sheet.json")));
        var outputXml = XDocument.Parse(TextAssetCodec.Decode(output.Script, fixture.Crypto));
        Assert.Contains("Pinmaster", outputXml.Descendants("entry").Single().Value, StringComparison.Ordinal);
        Assert.DoesNotContain("TranslatedTerm", outputXml.Descendants("entry").Single().Value, StringComparison.Ordinal);
    }

    private sealed class CountingProvider : ITranslationProvider
    {
        private readonly Func<IReadOnlyList<string>, string, string, Task<IReadOnlyList<string>>> _callback;

        public CountingProvider(
            string name,
            Func<IReadOnlyList<string>, string, string, Task<IReadOnlyList<string>>> callback)
        {
            Name = name;
            _callback = callback;
            CredentialEnvironmentVariable = name == "mock" ? null : "SYNTHETIC_API_KEY";
        }

        public string Name { get; }
        public string? CredentialEnvironmentVariable { get; }
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<string>> TranslateBatchAsync(
            IReadOnlyList<string> texts,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return _callback(texts, sourceLanguage, targetLanguage);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root;

        public Fixture()
        {
            _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Input = Path.Combine(_root, "input");
            Output = Path.Combine(_root, "output");
            Directory.CreateDirectory(Input);
            CryptoConfig = Path.Combine(_root, "crypto.json");
            File.WriteAllText(CryptoConfig,
                """{"algorithm":"AES","mode":"ECB","padding":"PKCS7","keyFormat":"Base64","key":"AAECAwQFBgcICQoLDA0ODw==","encoding":"UTF-8"}""",
                new UTF8Encoding(false));
            Crypto = CryptoConfiguration.Load(CryptoConfig, new Dictionary<string, string?>());
        }

        public string Input { get; }
        public string Output { get; }
        public string Root => _root;
        public string ReferenceSource => Path.Combine(_root, "reference-source");
        public string ReferenceTranslated => Path.Combine(_root, "reference-translated");
        public string UpdateSource => Path.Combine(_root, "update-source");
        public string UpdateTranslated => Path.Combine(_root, "update-translated");
        public string CryptoConfig { get; }
        public string BadReferenceCryptoConfig => Path.Combine(_root, "bad-reference-crypto.json");
        public CryptoConfiguration Crypto { get; }

        public string WriteAsset(string name, string xml, string relativePath = "sheet.json")
        {
            var script = TextAssetCodec.Encode(xml, Crypto);
            return WriteRawAsset(relativePath, name, script);
        }

        public string WriteRawAsset(string relativePath, string name, string script)
        {
            var path = Path.Combine(Input, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                m_Name = name,
                m_Script = script,
                other = new { value = "keep" }
            }), new UTF8Encoding(false));
            return path;
        }

        public string WriteReferenceAsset(string root, string relativePath, string name, string xml) =>
            WriteRawReferenceAsset(root, relativePath, name, TextAssetCodec.Encode(xml, Crypto));

        public string WriteRawReferenceAsset(string root, string relativePath, string name, string script)
        {
            var path = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new { m_Name = name, m_Script = script }), new UTF8Encoding(false));
            return path;
        }

        public RunOptions TranslationOptions(params string[] selectionOptions) =>
            BuildTranslationOptions(selectionOptions, "mock");

        public RunOptions TranslationOptions(bool allSheets) =>
            BuildTranslationOptions(["--all-sheets"], "mock");

        public RunOptions RemoteTranslationOptions(string provider, params string[] selectionOptions) =>
            BuildTranslationOptions(selectionOptions, provider);

        public RunOptions ReferencedTranslationOptions(params string[] selectionOptions) =>
            ReferencedTranslationOptionsAtOutputForProvider(Output, "mock", selectionOptions);

        public RunOptions ReferencedRemoteTranslationOptions(string provider, params string[] selectionOptions) =>
            ReferencedTranslationOptionsAtOutputForProvider(Output, provider, selectionOptions);

        public RunOptions ReferencedTranslationOptionsAtOutput(string output, params string[] selectionOptions) =>
            ReferencedTranslationOptionsAtOutputForProvider(output, "mock", selectionOptions);

        private RunOptions ReferencedTranslationOptionsAtOutputForProvider(
            string output,
            string provider,
            params string[] selectionOptions)
        {
            var args = TranslationArguments(output, provider);
            args.AddRange(["--reference-source", ReferenceSource, "--reference-translated", ReferenceTranslated]);
            args.AddRange(selectionOptions);
            return CommandLineParser.Parse(args.ToArray());
        }

        public RunOptions ReferencedTranslationOptionsWithCrypto(string cryptoPath, params string[] selectionOptions)
        {
            var args = TranslationArguments(Output, "mock");
            args.AddRange([
                "--reference-source", ReferenceSource,
                "--reference-translated", ReferenceTranslated,
                "--reference-crypto-config", cryptoPath
            ]);
            args.AddRange(selectionOptions);
            return CommandLineParser.Parse(args.ToArray());
        }

        public RunOptions ReferencedDryRunOptions()
        {
            var args = new List<string>
            {
                "--input", Input,
                "--crypto-config", CryptoConfig,
                "--dry-run",
                "--reference-source", ReferenceSource,
                "--reference-translated", ReferenceTranslated
            };
            return CommandLineParser.Parse(args.ToArray());
        }

        public RunOptions UpdateTranslationOptions(string provider, params string[] selectionOptions)
        {
            var args = TranslationArguments(Output, provider);
            args.AddRange(["--update-from-source", UpdateSource, "--update-from-translated", UpdateTranslated]);
            args.AddRange(selectionOptions);
            return CommandLineParser.Parse(args.ToArray());
        }

        public RunOptions UpdateDryRunOptions(params string[] selectionOptions)
        {
            var args = new List<string>
            {
                "--input", Input,
                "--crypto-config", CryptoConfig,
                "--dry-run",
                "--update-from-source", UpdateSource,
                "--update-from-translated", UpdateTranslated
            };
            args.AddRange(selectionOptions);
            return CommandLineParser.Parse(args.ToArray());
        }

        private RunOptions BuildTranslationOptions(string[] selectionOptions, string provider)
        {
            var args = TranslationArguments(Output, provider);
            args.AddRange(selectionOptions);
            return CommandLineParser.Parse(args.ToArray());
        }

        private List<string> TranslationArguments(string output, string provider) =>
        [
            "--input", Input,
            "--output", output,
            "--crypto-config", CryptoConfig,
            "--provider", provider,
            "--source-lang", "en",
            "--target-lang", "vi"
        ];

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
