using System.Net.Http;
using UnityTextAssetTranslator.Cli;
using UnityTextAssetTranslator.Input;
using UnityTextAssetTranslator.Processing;
using UnityTextAssetTranslator.Translation;

namespace UnityTextAssetTranslator;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args.Any(argument => argument is "--help" or "-h"))
        {
            Console.Out.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        HttpClient? httpClient = null;
        ITranslationProvider? provider = null;
        try
        {
            var options = CommandLineParser.Parse(args);
            if (!options.ListOnly && !options.DryRun)
            {
                provider = options.Provider switch
                {
                    TranslationProviderKind.Mock => new MockTranslationProvider(),
                    TranslationProviderKind.Google => GoogleCloudTranslationProvider.FromEnvironment(
                        httpClient = new HttpClient()),
                    TranslationProviderKind.Gemini => GeminiTranslationProvider.FromEnvironment(
                        httpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })),
                    TranslationProviderKind.DeepL => DeepLTranslationProvider.FromEnvironment(
                        httpClient = new HttpClient()),
                    TranslationProviderKind.Copilot => new CopilotTranslationProvider(new CopilotCliPromptExecutor()),
                    _ => throw new TranslationRunException("A valid translation provider is required.")
                };
            }

            var runner = new TranslationRunner(provider);
            var report = await runner.RunAsync(options);
            PrintReport(options, report);
            return report.Error is null && report.FilesFailed == 0 ? 0 : 1;
        }
        catch (CommandLineException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
        catch (RemoteConfirmationRequiredException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 3;
        }
        catch (AssetScannerException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (TranslationRunException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (TranslationProviderException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Operation cancelled.");
            return 130;
        }
        finally
        {
            httpClient?.Dispose();
        }
    }

    private static void PrintReport(RunOptions options, RunReport report)
    {
        foreach (var file in report.Files)
        {
            if (options.ListOnly && file.Success && file.SheetName is not null)
            {
                Console.Out.WriteLine(file.SheetName);
            }
            else
            {
                var status = file.Success ? "OK" : "FAILED";
                var sheet = file.SheetName is null ? string.Empty : $" [{file.SheetName}]";
                Console.Out.WriteLine(
                    $"{status} {file.RelativePath}{sheet}: eligible={file.EntriesEligible}, translated={file.EntriesTranslated}, skipped={file.EntriesSkipped}" +
                    (options.UpdateSourceDirectory is null
                        ? string.Empty
                        : $", reused={file.EntriesReused}, removed={file.EntriesRemoved}"));
                if (!file.Success && file.Error is not null)
                {
                    Console.Error.WriteLine($"  {file.Error}");
                }
            }
        }

        if (report.Error is not null)
        {
            Console.Error.WriteLine(report.Error);
        }

        Console.Out.WriteLine(
            $"Files discovered={report.FilesDiscovered}, succeeded={report.FilesSucceeded}, failed={report.FilesFailed}; " +
            $"entries eligible={report.EntriesEligible}, translated={report.EntriesTranslated}, skipped={report.EntriesSkipped}" +
            (options.UpdateSourceDirectory is null
                ? string.Empty
                : $", reused={report.EntriesReused}, removed={report.EntriesRemoved}"));
        if (report.HasReferenceGlossary)
        {
            Console.Out.WriteLine(
                $"References: paired sheets={report.MatchedReferenceSheets}, paired entries={report.MatchedReferenceEntries}, " +
                $"missing sheets={report.MissingReferenceSheets}, missing entries={report.MissingReferenceEntries}, " +
                $"retained terms={report.RetainedTermCount}");
        }
    }

    private const string Usage = """
        Unity TextAsset Translation CLI (.NET 10)

        List sheet names without decrypting:
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --list-only [--sheet-filter "EN_*"]

        Decode/XML dry-run without output or provider calls:
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --crypto-config <file> --dry-run [--sheet <m_Name>] [--sheet-filter "EN_*"]

        Preview translation updates from an older release:
          dotnet run --project src\UnityTextAssetTranslator -- --input <new-source> --crypto-config <file> --update-from-source <old-source> --update-from-translated <old-vi> --dry-run --sheet <m_Name>

        Update one sheet using only new/changed entries:
          dotnet run --project src\UnityTextAssetTranslator -- --input <new-source> --output <folder> --crypto-config <file> --update-from-source <old-source> --update-from-translated <old-vi> --provider mock --source-lang en --target-lang vi --sheet <m_Name>

        Use local reference sets while translating:
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --output <folder> --crypto-config <file> --reference-source <folder> --reference-translated <folder> --provider mock --source-lang en --target-lang vi --sheet <m_Name>
          Add --reference-crypto-config <file> only when the reference sets use a different key/configuration.

        Translate one sheet (recommended first run):
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --output <folder> --crypto-config <file> --provider mock --source-lang en --target-lang vi --sheet <m_Name>

        Translate one sheet with a signed-in Copilot CLI:
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --output <folder> --crypto-config <file> --provider copilot --source-lang en --target-lang vi --sheet <m_Name>

        Translate multiple sheets only with explicit scope:
          dotnet run --project src\UnityTextAssetTranslator -- --input <folder> --output <folder> --crypto-config <file> --provider google --source-lang en --target-lang vi --sheet-filter "EN_*" --all-sheets --confirm-remote

        Options:
          --input <folder>          Required input folder; only its JSON files are scanned.
          --output <folder>         Separate output folder; cannot overlap input, reference, or update folders.
          --crypto-config <file>    User-authored algorithm/mode/padding/key/encoding configuration.
          --reference-source <dir>  English reference TextAsset JSON folder; used locally only.
          --reference-translated <dir> Vietnamese reference folder; must be paired with --reference-source.
          --reference-crypto-config <file> Crypto config for references; defaults to --crypto-config.
          --update-from-source <dir> Old English TextAsset folder for incremental translation updates.
          --update-from-translated <dir> Old Vietnamese translation folder; required with --update-from-source.
          --update-crypto-config <file> Crypto config for old update folders; defaults to --crypto-config.
          --provider <name>         mock, google (Cloud Translation), gemini (AI Studio), deepl, or copilot.
          --source-lang <code>      Required source language for translation.
          --target-lang <code>      Required target language for translation.
          --sheet <m_Name>          Select exactly one sheet for a translation trial.
          --sheet-filter <pattern>  Case-insensitive * and ? filter over m_Name.
          --entry-xpath <xpath>     XML entry selector; defaults to //entry.
          --list-only               List m_Name values without decrypting or calling a provider.
          --dry-run                 Decode and validate XML, count eligible entries, and make no provider calls.
          --all-sheets              Explicitly allow a folder-wide translation run.
          --confirm-remote          Explicitly authorize sending selected entry text to a remote provider.
          --help                    Show this help.

        Any ASCII English word found in both sides of a matched reference entry may be retained globally,
        including common words. Matching ignores case; regular plurals include consonant+y to ies,
        s/x/z/ch/sh to es, default s, and o to es. Irregular plurals and non-ASCII words are not inferred.
        """;
}
