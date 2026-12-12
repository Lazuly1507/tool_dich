using System.Text;
using System.Xml;
using System.Xml.Linq;
using UnityTextAssetTranslator.Cli;
using UnityTextAssetTranslator.Configuration;
using UnityTextAssetTranslator.Crypto;
using UnityTextAssetTranslator.Input;
using UnityTextAssetTranslator.Storage;
using UnityTextAssetTranslator.Translation;
using UnityTextAssetTranslator.Xml;

namespace UnityTextAssetTranslator.Processing;

public sealed class TranslationRunner
{
    private const string TranslationCacheFileName = ".translation-cache.json";
    private readonly ITranslationProvider? _provider;
    private readonly TextReader _confirmationInput;
    private readonly TextWriter _output;
    private readonly Func<bool> _inputIsInteractive;
    private readonly Func<TimeSpan, CancellationToken, Task>? _delay;

    public TranslationRunner(
        ITranslationProvider? provider,
        TextReader? confirmationInput = null,
        TextWriter? output = null,
        Func<bool>? inputIsInteractive = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _provider = provider;
        _confirmationInput = confirmationInput ?? Console.In;
        _output = output ?? Console.Out;
        _inputIsInteractive = inputIsInteractive ?? (() => !Console.IsInputRedirected);
        _delay = delay;
    }

    public async Task<RunReport> RunAsync(RunOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var inputRoot = GetFullPath(options.InputDirectory, "Input");
        var paths = AssetScanner.FindJsonFiles(inputRoot);
        var loaded = await LoadCandidatesAsync(paths, inputRoot, cancellationToken);

        if (options.ListOnly)
        {
            var listed = loaded.Errors.Concat(loaded.Candidates
                .Where(candidate => MatchesSelection(candidate.Sheet.Name, options))
                .Select(candidate => new FileRunResult(candidate.RelativePath, candidate.Sheet.Name, true, 0, 0, 0, null)))
                .ToArray();
            return new RunReport(paths.Count, listed, listed.Length == 0 ? "No sheets matched the selected filter." : null);
        }

        if (string.IsNullOrWhiteSpace(options.CryptoConfigPath))
        {
            throw new TranslationRunException("Crypto configuration is required for decoding.");
        }

        CryptoConfiguration crypto;
        try
        {
            crypto = CryptoConfiguration.Load(options.CryptoConfigPath);
        }
        catch (CryptoConfigurationException exception)
        {
            throw new TranslationRunException(exception.Message, exception);
        }

        var glossaryBuild = await LoadReferenceGlossaryAsync(options, crypto, cancellationToken);
        var updateSheets = await LoadUpdateSheetsAsync(options, crypto, inputRoot, cancellationToken);
        var selected = loaded.Candidates
            .Where(candidate => MatchesSelection(candidate.Sheet.Name, options))
            .ToArray();
        if (selected.Length == 0)
        {
            return new RunReport(
                paths.Count,
                loaded.Errors,
                "No sheets matched the selected name/filter.",
                glossaryBuild);
        }

        IReadOnlyList<PreparedUpdateCandidate>? preparedUpdates = null;
        if (updateSheets is not null)
        {
            if (selected.GroupBy(candidate => candidate.Sheet.Name, StringComparer.OrdinalIgnoreCase)
                .Any(group => group.Count() > 1))
            {
                throw new TranslationRunException("Update sheet names are duplicated.");
            }

            try
            {
                preparedUpdates = PrepareUpdateCandidates(
                    selected,
                    updateSheets,
                    crypto,
                    options.EntryXPath,
                    glossaryBuild?.Terms.ToArray() ?? Array.Empty<string>());
            }
            catch (TranslationUpdateException)
            {
                throw new TranslationRunException("Update sheets or entries are duplicated or invalid.");
            }
            catch (TextAssetDecodeException)
            {
                throw new TranslationRunException("Update source TextAsset could not be decoded.");
            }
            catch (XmlException)
            {
                throw new TranslationRunException("Update source XML is invalid.");
            }
            catch (XmlEntrySelectionException)
            {
                throw new TranslationRunException("Update entry selection is invalid.");
            }
            catch (ProtectedContentException)
            {
                throw new TranslationRunException("Update entries contain invalid protected content.");
            }
        }

        if (options.SheetName is not null && selected.Length != 1)
        {
            var duplicateResults = selected.Select(candidate =>
                new FileRunResult(candidate.RelativePath, candidate.Sheet.Name, false, 0, 0, 0, "Sheet name is not unique in the input folder.")).ToArray();
            return new RunReport(
                paths.Count,
                loaded.Errors.Concat(duplicateResults).ToArray(),
                "Select a unique sheet name before translating.",
                glossaryBuild);
        }

        if (options.DryRun)
        {
            var dryRunResults = new List<FileRunResult>(loaded.Errors);
            foreach (var candidate in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (preparedUpdates is null)
                {
                    dryRunResults.Add(AnalyzeCandidate(
                        candidate,
                        crypto,
                        options.EntryXPath,
                        glossaryBuild?.Terms.ToArray() ?? Array.Empty<string>()));
                }
                else
                {
                    dryRunResults.Add(AnalyzeUpdateCandidate(
                        preparedUpdates.Single(prepared => ReferenceEquals(prepared.Candidate, candidate))));
                }
            }

            return new RunReport(paths.Count, dryRunResults, glossaryBuild: glossaryBuild);
        }

        if (_provider is null || options.Provider is null)
        {
            throw new TranslationRunException("A translation provider is required for translation.");
        }

        var expectedProviderName = options.Provider.Value.ToString().ToLowerInvariant();
        if (!_provider.Name.Equals(expectedProviderName, StringComparison.OrdinalIgnoreCase))
        {
            throw new TranslationRunException("Configured provider does not match the selected provider.");
        }

        var outputRoot = GetFullPath(
            options.OutputDirectory ?? throw new TranslationRunException("Output directory is required."),
            "Output");
        EnsureDisjointDirectories(inputRoot, outputRoot);
        var referenceRoots = GetReferenceRoots(options);
        foreach (var referenceRoot in referenceRoots)
        {
            EnsureDisjointDirectories(referenceRoot, outputRoot);
        }
        foreach (var updateRoot in GetUpdateRoots(options))
        {
            EnsureDisjointDirectories(updateRoot, outputRoot);
        }
        if (selected.Any(candidate =>
                candidate.RelativePath.Equals(TranslationCacheFileName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new TranslationRunException(
                $"Input contains the reserved output filename '{TranslationCacheFileName}'.");
        }

        var sheetsSendingText = preparedUpdates is null
            ? selected.Length
            : preparedUpdates.Count(prepared => prepared.Eligible.Count > 0);
        if (sheetsSendingText > 0)
        {
            await EnsureRemoteConsentAsync(options, sheetsSendingText, cancellationToken);
        }
        EnsureOutputDirectory(outputRoot);

        TranslationCache cache;
        try
        {
            cache = TranslationCache.Load(Path.Combine(outputRoot, TranslationCacheFileName));
        }
        catch (TranslationCacheException exception)
        {
            throw new TranslationRunException(exception.Message, exception);
        }

        var coordinator = new TranslationCoordinator(_provider, cache, _delay);
        var results = new List<FileRunResult>(loaded.Errors);
        var stopAfterAuthenticationFailure = false;

        foreach (var candidate in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stopAfterAuthenticationFailure)
            {
                results.Add(new FileRunResult(
                    candidate.RelativePath,
                    candidate.Sheet.Name,
                    false,
                    0,
                    0,
                    0,
                    "Run stopped after provider authentication failed."));
                continue;
            }

            var processed = await TranslateCandidateAsync(
                candidate,
                inputRoot,
                outputRoot,
                crypto,
                options,
                glossaryBuild?.Terms.ToArray() ?? Array.Empty<string>(),
                preparedUpdates?.Single(prepared => ReferenceEquals(prepared.Candidate, candidate)),
                coordinator,
                cancellationToken);
            results.Add(processed.Result);
            stopAfterAuthenticationFailure = processed.AuthenticationFailure;
        }

        return new RunReport(paths.Count, results, glossaryBuild: glossaryBuild);
    }

    private static FileRunResult AnalyzeCandidate(
        Candidate candidate,
        CryptoConfiguration crypto,
        string entryXPath,
        IReadOnlyCollection<string> retainedTerms)
    {
        try
        {
            var sourceXml = DecodeXml(candidate.Sheet, crypto);
            var entries = XmlEntryProcessor.Select(sourceXml, entryXPath);
            var eligibleCount = entries.Count(entry =>
                ProtectedContent.Prepare(entry.Element, retainedTerms).HasTranslatableText);
            return new FileRunResult(
                candidate.RelativePath,
                candidate.Sheet.Name,
                true,
                eligibleCount,
                0,
                entries.Count - eligibleCount,
                null);
        }
        catch (TextAssetDecodeException exception)
        {
            return Failed(candidate, exception.Message);
        }
        catch (XmlException)
        {
            return Failed(candidate, "Decoded XML is invalid.");
        }
        catch (XmlEntrySelectionException exception)
        {
            return Failed(candidate, exception.Message);
        }
        catch (ProtectedContentException exception)
        {
            return Failed(candidate, exception.Message);
        }
    }

    private static FileRunResult AnalyzeUpdateCandidate(PreparedUpdateCandidate prepared) =>
        new(
            prepared.Candidate.RelativePath,
            prepared.Candidate.Sheet.Name,
            true,
            prepared.Eligible.Count,
            0,
            prepared.SkippedCount,
            null,
            EntriesReused: prepared.Plan.ReusedCount,
            EntriesRemoved: prepared.Plan.RemovedCount);

    private static IReadOnlyList<PreparedUpdateCandidate> PrepareUpdateCandidates(
        IReadOnlyList<Candidate> candidates,
        UpdateReferenceSheets updateSheets,
        CryptoConfiguration crypto,
        string entryXPath,
        IReadOnlyCollection<string> retainedTerms)
    {
        var prepared = new List<PreparedUpdateCandidate>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var sourceXml = DecodeXml(candidate.Sheet, crypto);
            var translatedXml = new XDocument(sourceXml);
            var emptyDocument = new XDocument(new XElement("root"));
            updateSheets.Source.TryGetValue(candidate.Sheet.Name, out var oldSourceSheet);
            updateSheets.Translated.TryGetValue(candidate.Sheet.Name, out var oldTranslatedSheet);

            var plan = TranslationUpdatePlanner.Create(
                translatedXml,
                oldSourceSheet?.Document ?? emptyDocument,
                oldTranslatedSheet?.Document ?? emptyDocument,
                entryXPath,
                retainedTerms);

            foreach (var entry in plan.Entries.Where(entry => entry.ReuseTranslation))
            {
                XmlEntryProcessor.Apply(
                    entry.CurrentEntry.Element,
                    entry.ReusableInnerXml!);
            }

            var nonReusableEntries = plan.Entries.Where(entry => !entry.ReuseTranslation).ToArray();
            var eligible = nonReusableEntries
                .Select(entry => new EligibleEntry(
                    entry.CurrentEntry,
                    ProtectedContent.Prepare(entry.CurrentEntry.Element, retainedTerms)))
                .Where(entry => entry.Content.HasTranslatableText)
                .ToArray();
            prepared.Add(new PreparedUpdateCandidate(
                candidate,
                sourceXml,
                translatedXml,
                plan,
                eligible,
                nonReusableEntries.Length - eligible.Length));
        }

        return prepared;
    }

    private async Task<ProcessedFile> TranslateCandidateAsync(
        Candidate candidate,
        string inputRoot,
        string outputRoot,
        CryptoConfiguration crypto,
        RunOptions options,
        IReadOnlyCollection<string> retainedTerms,
        PreparedUpdateCandidate? preparedUpdate,
        TranslationCoordinator coordinator,
        CancellationToken cancellationToken)
    {
        var eligibleCount = 0;
        var skippedCount = 0;
        var reusedCount = preparedUpdate?.Plan.ReusedCount ?? 0;
        var removedCount = preparedUpdate?.Plan.RemovedCount ?? 0;
        IReadOnlyList<EligibleEntry> eligible = [];
        try
        {
            XDocument sourceXml;
            XDocument translatedXml;
            IReadOnlyList<XmlEntry> entries;
            if (preparedUpdate is not null)
            {
                sourceXml = preparedUpdate.SourceXml;
                translatedXml = preparedUpdate.TranslatedXml;
                eligible = preparedUpdate.Eligible;
                skippedCount = preparedUpdate.SkippedCount;
            }
            else
            {
                sourceXml = DecodeXml(candidate.Sheet, crypto);
                translatedXml = new XDocument(sourceXml);
                entries = XmlEntryProcessor.Select(translatedXml, options.EntryXPath);
                eligible = entries
                    .Select(entry => new EligibleEntry(entry, ProtectedContent.Prepare(entry.Element, retainedTerms)))
                    .Where(item => item.Content.HasTranslatableText)
                    .ToArray();
                skippedCount = entries.Count - eligible.Count;
            }

            eligibleCount = eligible.Count;

            if (eligible.Count > 0)
            {
                var translatedTexts = await coordinator.TranslateAsync(
                    eligible.Select(item => item.Content.ProtectedText).ToArray(),
                    options.SourceLanguage!,
                    options.TargetLanguage!,
                    (index, translated) => IsProtectedContentValid(translated, eligible[index].Content),
                    cancellationToken);

                for (var index = 0; index < eligible.Count; index++)
                {
                    var restored = ProtectedContent.Restore(translatedTexts[index], eligible[index].Content);
                    XmlEntryProcessor.Apply(eligible[index].Entry.Element, restored);
                }
            }

            var updatedJson = candidate.Sheet.WithScript(TextAssetCodec.Encode(
                translatedXml.ToString(SaveOptions.DisableFormatting),
                crypto));
            var destinationPath = Path.GetFullPath(Path.Combine(outputRoot, candidate.RelativePath));
            if (!AssetScanner.IsWithinRoot(outputRoot, destinationPath))
            {
                throw new TranslationRunException("Output path resolved outside the output directory.");
            }

            await WriteValidatedOutputAsync(
                destinationPath,
                outputRoot,
                updatedJson,
                candidate.Sheet,
                sourceXml,
                crypto,
                options.EntryXPath,
                cancellationToken);

            return new ProcessedFile(
                new FileRunResult(
                    candidate.RelativePath,
                    candidate.Sheet.Name,
                    true,
                    eligibleCount,
                    eligibleCount,
                    skippedCount,
                    null,
                    EntriesReused: reusedCount,
                    EntriesRemoved: removedCount),
                false);
        }
        catch (TranslationValidationException exception)
        {
            var entryIndex = exception.InputIndex >= 0 && exception.InputIndex < eligible.Count
                ? eligible[exception.InputIndex].Entry.Index
                : (int?)null;
            return new ProcessedFile(
                new FileRunResult(
                    candidate.RelativePath,
                    candidate.Sheet.Name,
                    false,
                    eligibleCount,
                    0,
                    skippedCount,
                    entryIndex is null
                        ? "A provider result requires review because protected content changed."
                        : $"Entry {entryIndex} requires review because protected content changed.",
                    entryIndex,
                    reusedCount,
                    removedCount),
                false);
        }
        catch (TranslationProviderException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), exception.FailureKind == TranslationFailureKind.Authentication);
        }
        catch (TranslationCacheException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (TextAssetDecodeException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (XmlException)
        {
            return new ProcessedFile(Failed(candidate, "Decoded XML is invalid.", eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (XmlEntrySelectionException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (ProtectedContentException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (OutputValidationException exception)
        {
            return new ProcessedFile(Failed(candidate, exception.Message, eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (UnauthorizedAccessException)
        {
            return new ProcessedFile(Failed(candidate, "Input or output file access was denied.", eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
        catch (IOException)
        {
            return new ProcessedFile(Failed(candidate, "Input or output file operation failed.", eligibleCount, skippedCount, reusedCount, removedCount), false);
        }
    }

    private static async Task WriteValidatedOutputAsync(
        string destinationPath,
        string outputRoot,
        string updatedJson,
        TextAssetJsonDocument sourceJson,
        XDocument sourceXml,
        CryptoConfiguration crypto,
        string entryXPath,
        CancellationToken cancellationToken)
    {
        var destinationDirectory = Path.GetDirectoryName(destinationPath)
            ?? throw new TranslationRunException("Output path has no parent directory.");
        EnsureOutputDirectoryPath(outputRoot, destinationDirectory);
        if (File.Exists(destinationPath) && (File.GetAttributes(destinationPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new TranslationRunException("Output destination must not be a reparse point.");
        }

        var temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, updatedJson, new UTF8Encoding(false), cancellationToken);
            var stagedJson = TextAssetJsonDocument.Parse(await File.ReadAllTextAsync(temporaryPath, cancellationToken));
            var stagedXmlText = TextAssetCodec.Decode(stagedJson.Script, crypto);
            XDocument stagedXml;
            try
            {
                stagedXml = XDocument.Parse(stagedXmlText, LoadOptions.PreserveWhitespace);
            }
            catch (XmlException exception)
            {
                throw new OutputValidationException("Staged output XML is invalid.", exception);
            }

            OutputValidator.Verify(sourceJson, stagedJson, sourceXml, stagedXml, entryXPath);
            File.Move(temporaryPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private async Task EnsureRemoteConsentAsync(RunOptions options, int selectedSheetCount, CancellationToken cancellationToken)
    {
        if (_provider?.Name.Equals("mock", StringComparison.OrdinalIgnoreCase) != false)
        {
            return;
        }

        var providerLabel = _provider.Name.ToLowerInvariant() switch
        {
            "google" => "Google Cloud Translation",
            "gemini" => "Google Gemini API",
            "deepl" => "DeepL",
            "copilot" => "GitHub Copilot CLI",
            _ => "the configured remote provider"
        };
        var authenticationDisclosure = _provider.Name.ToLowerInvariant() switch
        {
            "google" => "Authentication credential: its API key is sent to Google over HTTPS as a request parameter and is never logged.",
            "gemini" => "Authentication credential: its AI Studio API key is sent to Google in the x-goog-api-key HTTPS header and is never logged.",
            "deepl" => "Authentication credential: its API key is sent to DeepL over HTTPS in the authorization header and is never logged.",
            "copilot" => "Authentication credential: Copilot CLI uses your signed-in Copilot account; the translator does not collect or transmit a separate provider key.",
            _ => "Authentication credential: authentication is handled by the configured provider."
        };
        var sessionDisclosure = _provider.Name.ToLowerInvariant() == "copilot"
            ? "Prompts and responses are stored locally in Copilot CLI session history; syncing is disabled for these runs, but local history is not automatically deleted."
            : string.Empty;
        await _output.WriteLineAsync(
            $"Remote data disclosure: {providerLabel} will receive selected translated entry text, opaque protection tokens for retained terms and placeholders/markup/control text, and language codes '{options.SourceLanguage}' to '{options.TargetLanguage}'. Reference sets are read and processed locally and are not sent. {authenticationDisclosure} {sessionDisclosure} Sheet names, keys/IDs, attributes, and other JSON metadata are not sent. Selected sheets: {selectedSheetCount}; provider fees and data policies apply.");

        if (options.ConfirmRemote)
        {
            await _output.WriteLineAsync("Remote sending confirmed with --confirm-remote.");
            return;
        }

        if (!_inputIsInteractive())
        {
            throw new RemoteConfirmationRequiredException(
                "Remote translation was not started; rerun with --confirm-remote after reviewing the data disclosure.");
        }

        await _output.WriteAsync("Allow this remote translation? [y/N]: ");
        var response = await _confirmationInput.ReadLineAsync(cancellationToken);
        if (!string.Equals(response, "y", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(response, "yes", StringComparison.OrdinalIgnoreCase))
        {
            throw new RemoteConfirmationRequiredException("Remote translation was not confirmed; no provider request was sent.");
        }
    }

    private static async Task<LoadedCandidates> LoadCandidatesAsync(
        IReadOnlyList<string> paths,
        string inputRoot,
        CancellationToken cancellationToken)
    {
        var candidates = new List<Candidate>();
        var errors = new List<FileRunResult>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(inputRoot, path);
            try
            {
                var json = await File.ReadAllTextAsync(path, cancellationToken);
                candidates.Add(new Candidate(path, relativePath, TextAssetJsonDocument.Parse(json)));
            }
            catch (TextAssetJsonException exception)
            {
                errors.Add(new FileRunResult(relativePath, null, false, 0, 0, 0, exception.Message));
            }
            catch (UnauthorizedAccessException)
            {
                errors.Add(new FileRunResult(relativePath, null, false, 0, 0, 0, "Input file access was denied."));
            }
            catch (IOException)
            {
                errors.Add(new FileRunResult(relativePath, null, false, 0, 0, 0, "Input file could not be read."));
            }
        }

        return new LoadedCandidates(candidates, errors);
    }

    private static async Task<GlossaryBuildResult?> LoadReferenceGlossaryAsync(
        RunOptions options,
        CryptoConfiguration currentCrypto,
        CancellationToken cancellationToken)
    {
        var hasSource = options.ReferenceSourceDirectory is not null;
        var hasTranslated = options.ReferenceTranslatedDirectory is not null;
        if (hasSource != hasTranslated ||
            (options.ReferenceCryptoConfigPath is not null && !hasSource))
        {
            throw new TranslationRunException("Reference directories and crypto options are invalid.");
        }

        if (!hasSource)
        {
            return null;
        }

        var sourceRoot = GetFullPath(options.ReferenceSourceDirectory!, "Reference source");
        var translatedRoot = GetFullPath(options.ReferenceTranslatedDirectory!, "Reference translated");
        var referenceCrypto = currentCrypto;
        if (options.ReferenceCryptoConfigPath is not null)
        {
            try
            {
                referenceCrypto = CryptoConfiguration.Load(options.ReferenceCryptoConfigPath);
            }
            catch (Exception exception) when (
                exception is CryptoConfigurationException or
                ArgumentException or
                NotSupportedException or
                UnauthorizedAccessException or
                IOException)
            {
                throw new TranslationRunException("Reference crypto configuration is invalid or unreadable.");
            }
        }

        var sourceSheets = await LoadReferenceSheetsAsync(sourceRoot, referenceCrypto, cancellationToken);
        var translatedSheets = await LoadReferenceSheetsAsync(translatedRoot, referenceCrypto, cancellationToken);
        try
        {
            return RetainedTermGlossary.Create(sourceSheets, translatedSheets);
        }
        catch (RetainedTermGlossaryException)
        {
            throw new TranslationRunException("Reference sheets or entry names are duplicated or missing.");
        }
    }

    private static async Task<UpdateReferenceSheets?> LoadUpdateSheetsAsync(
        RunOptions options,
        CryptoConfiguration currentCrypto,
        string inputRoot,
        CancellationToken cancellationToken)
    {
        var hasSource = options.UpdateSourceDirectory is not null;
        var hasTranslated = options.UpdateTranslatedDirectory is not null;
        if (hasSource != hasTranslated ||
            (options.UpdateCryptoConfigPath is not null && !hasSource))
        {
            throw new TranslationRunException("Update directories and crypto options are invalid.");
        }

        if (!hasSource)
        {
            return null;
        }

        var updateCrypto = currentCrypto;
        if (options.UpdateCryptoConfigPath is not null)
        {
            try
            {
                updateCrypto = CryptoConfiguration.Load(options.UpdateCryptoConfigPath);
            }
            catch (Exception exception) when (
                exception is CryptoConfigurationException or
                ArgumentException or
                NotSupportedException or
                UnauthorizedAccessException or
                IOException)
            {
                throw new TranslationRunException("Update crypto configuration is invalid or unreadable.");
            }
        }

        var sourceRoot = GetFullPath(options.UpdateSourceDirectory!, "Update source");
        var translatedRoot = GetFullPath(options.UpdateTranslatedDirectory!, "Update translated");
        if (AssetScanner.IsWithinRoot(inputRoot, sourceRoot) ||
            AssetScanner.IsWithinRoot(sourceRoot, inputRoot) ||
            AssetScanner.IsWithinRoot(inputRoot, translatedRoot) ||
            AssetScanner.IsWithinRoot(translatedRoot, inputRoot))
        {
            throw new TranslationRunException(
                "Current input and old update directories must be disjoint.");
        }

        if (AssetScanner.IsWithinRoot(sourceRoot, translatedRoot) ||
            AssetScanner.IsWithinRoot(translatedRoot, sourceRoot))
        {
            throw new TranslationRunException(
                "Old source and translated update directories must be disjoint.");
        }

        var sourceSheets = await LoadReferenceSheetsAsync(sourceRoot, updateCrypto, cancellationToken);
        var translatedSheets = await LoadReferenceSheetsAsync(translatedRoot, updateCrypto, cancellationToken);
        try
        {
            return new UpdateReferenceSheets(
                IndexUpdateSheets(sourceSheets),
                IndexUpdateSheets(translatedSheets));
        }
        catch (TranslationUpdateException)
        {
            throw new TranslationRunException("Update sheets or entries are duplicated or invalid.");
        }
    }

    private static Dictionary<string, ReferenceSheet> IndexUpdateSheets(
        IReadOnlyCollection<ReferenceSheet> sheets)
    {
        var indexed = new Dictionary<string, ReferenceSheet>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            if (string.IsNullOrWhiteSpace(sheet.Name) || !indexed.TryAdd(sheet.Name, sheet))
            {
                throw new TranslationUpdateException("Update sheet names must be unique and non-empty.");
            }
        }

        return indexed;
    }

    private static async Task<IReadOnlyList<ReferenceSheet>> LoadReferenceSheetsAsync(
        string root,
        CryptoConfiguration crypto,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> paths;
        try
        {
            paths = AssetScanner.FindJsonFiles(root);
        }
        catch (AssetScannerException)
        {
            throw new TranslationRunException("Reference directory could not be scanned.");
        }

        var sheets = new List<ReferenceSheet>(paths.Count);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TextAssetJsonDocument sheet;
            try
            {
                var json = await File.ReadAllTextAsync(path, new UTF8Encoding(false, true), cancellationToken);
                sheet = TextAssetJsonDocument.Parse(json);
            }
            catch (TextAssetJsonException)
            {
                throw new TranslationRunException("Reference TextAsset JSON is malformed.");
            }
            catch (DecoderFallbackException)
            {
                throw new TranslationRunException("Reference TextAsset JSON is not valid UTF-8.");
            }
            catch (UnauthorizedAccessException)
            {
                throw new TranslationRunException("Reference TextAsset JSON could not be read.");
            }
            catch (IOException)
            {
                throw new TranslationRunException("Reference TextAsset JSON could not be read.");
            }

            var xmlText = DecodeReferenceScript(sheet, crypto);
            try
            {
                sheets.Add(new ReferenceSheet(
                    sheet.Name,
                    XDocument.Parse(xmlText, LoadOptions.PreserveWhitespace)));
            }
            catch (XmlException)
            {
                throw new TranslationRunException("Reference TextAsset XML is invalid.");
            }
        }

        return sheets;
    }

    private static string DecodeReferenceScript(TextAssetJsonDocument sheet, CryptoConfiguration crypto)
    {
        try
        {
            return TextAssetCodec.Decode(sheet.Script, crypto);
        }
        catch (TextAssetDecodeException)
        {
            throw new TranslationRunException("Reference TextAsset could not be decoded.");
        }
    }

    private static IReadOnlyList<string> GetReferenceRoots(RunOptions options)
    {
        if (options.ReferenceSourceDirectory is null || options.ReferenceTranslatedDirectory is null)
        {
            return [];
        }

        return
        [
            GetFullPath(options.ReferenceSourceDirectory, "Reference source"),
            GetFullPath(options.ReferenceTranslatedDirectory, "Reference translated")
        ];
    }

    private static IReadOnlyList<string> GetUpdateRoots(RunOptions options)
    {
        if (options.UpdateSourceDirectory is null || options.UpdateTranslatedDirectory is null)
        {
            return [];
        }

        return
        [
            GetFullPath(options.UpdateSourceDirectory, "Update source"),
            GetFullPath(options.UpdateTranslatedDirectory, "Update translated")
        ];
    }

    private static XDocument DecodeXml(TextAssetJsonDocument sheet, CryptoConfiguration crypto)
    {
        var xml = TextAssetCodec.Decode(sheet.Script, crypto);
        try
        {
            return XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException exception)
        {
            throw new XmlException("Decoded XML is invalid.", exception);
        }
    }

    private static bool IsProtectedContentValid(string translated, ProtectedTranslation original)
    {
        try
        {
            _ = ProtectedContent.Restore(translated, original);
            return true;
        }
        catch (ProtectedContentException)
        {
            return false;
        }
    }

    private static bool MatchesSelection(string sheetName, RunOptions options)
    {
        if (options.SheetName is not null && !sheetName.Equals(options.SheetName, StringComparison.Ordinal))
        {
            return false;
        }

        if (options.SheetFilter is null)
        {
            return true;
        }

        return MatchesWildcard(sheetName, options.SheetFilter);
    }

    private static bool MatchesWildcard(string value, string pattern)
    {
        var valueIndex = 0;
        var patternIndex = 0;
        var lastStarIndex = -1;
        var lastStarMatchIndex = 0;

        while (valueIndex < value.Length)
        {
            if (patternIndex < pattern.Length &&
                (pattern[patternIndex] == '?' ||
                 char.ToUpperInvariant(pattern[patternIndex]) == char.ToUpperInvariant(value[valueIndex])))
            {
                patternIndex++;
                valueIndex++;
            }
            else if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                lastStarIndex = patternIndex++;
                lastStarMatchIndex = valueIndex;
            }
            else if (lastStarIndex >= 0)
            {
                patternIndex = lastStarIndex + 1;
                valueIndex = ++lastStarMatchIndex;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    private static void EnsureDisjointDirectories(string inputRoot, string outputRoot)
    {
        if (AssetScanner.IsWithinRoot(inputRoot, outputRoot) || AssetScanner.IsWithinRoot(outputRoot, inputRoot))
        {
            throw new TranslationRunException("Input and output directories must be disjoint.");
        }
    }

    private static string GetFullPath(string path, string kind)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (ArgumentException exception)
        {
            throw new TranslationRunException($"{kind} path is invalid.", exception);
        }
        catch (NotSupportedException exception)
        {
            throw new TranslationRunException($"{kind} path is invalid.", exception);
        }
    }

    private static void EnsureOutputDirectory(string outputRoot)
    {
        try
        {
            if (Directory.Exists(outputRoot) && (File.GetAttributes(outputRoot) & FileAttributes.ReparsePoint) != 0)
            {
                throw new TranslationRunException("Output directory must not be a reparse point.");
            }

            Directory.CreateDirectory(outputRoot);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new TranslationRunException("Output directory cannot be created.", exception);
        }
        catch (IOException exception)
        {
            throw new TranslationRunException("Output directory cannot be created.", exception);
        }
    }

    private static void EnsureOutputDirectoryPath(string outputRoot, string destinationDirectory)
    {
        var relativePath = Path.GetRelativePath(outputRoot, destinationDirectory);
        if (!AssetScanner.IsWithinRoot(outputRoot, destinationDirectory))
        {
            throw new TranslationRunException("Output directory resolved outside the configured output root.");
        }

        var current = outputRoot;
        if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
        {
            throw new TranslationRunException("Output directory must not be a reparse point.");
        }

        foreach (var segment in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (File.Exists(current) && !Directory.Exists(current))
            {
                throw new TranslationRunException("Output path conflicts with an existing file.");
            }

            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new TranslationRunException("Output path contains a reparse point.");
            }

            Directory.CreateDirectory(current);
        }
    }

    private static FileRunResult Failed(
        Candidate candidate,
        string message,
        int eligible = 0,
        int skipped = 0,
        int reused = 0,
        int removed = 0) =>
        new(
            candidate.RelativePath,
            candidate.Sheet.Name,
            false,
            eligible,
            0,
            skipped,
            message,
            EntriesReused: reused,
            EntriesRemoved: removed);

    private sealed record Candidate(string FullPath, string RelativePath, TextAssetJsonDocument Sheet);
    private sealed record EligibleEntry(XmlEntry Entry, ProtectedTranslation Content);
    private sealed record UpdateReferenceSheets(
        IReadOnlyDictionary<string, ReferenceSheet> Source,
        IReadOnlyDictionary<string, ReferenceSheet> Translated);
    private sealed record PreparedUpdateCandidate(
        Candidate Candidate,
        XDocument SourceXml,
        XDocument TranslatedXml,
        TranslationUpdatePlan Plan,
        IReadOnlyList<EligibleEntry> Eligible,
        int SkippedCount);
    private sealed record LoadedCandidates(IReadOnlyList<Candidate> Candidates, IReadOnlyList<FileRunResult> Errors);
    private sealed record ProcessedFile(FileRunResult Result, bool AuthenticationFailure);
}
