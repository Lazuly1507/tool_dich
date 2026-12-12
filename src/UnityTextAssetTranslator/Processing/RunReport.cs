using UnityTextAssetTranslator.Translation;

namespace UnityTextAssetTranslator.Processing;

public sealed record FileRunResult(
    string RelativePath,
    string? SheetName,
    bool Success,
    int EntriesEligible,
    int EntriesTranslated,
    int EntriesSkipped,
    string? Error,
    int? EntryNeedingReview = null,
    int EntriesReused = 0,
    int EntriesRemoved = 0);

public sealed class RunReport(
    int filesDiscovered,
    IReadOnlyList<FileRunResult> files,
    string? error = null,
    GlossaryBuildResult? glossaryBuild = null)
{
    public int FilesDiscovered { get; } = filesDiscovered;
    public IReadOnlyList<FileRunResult> Files { get; } = files;
    public string? Error { get; } = error;
    public bool HasReferenceGlossary { get; } = glossaryBuild is not null;
    public int MatchedReferenceSheets { get; } = glossaryBuild?.MatchedSheetCount ?? 0;
    public int MatchedReferenceEntries { get; } = glossaryBuild?.MatchedEntryCount ?? 0;
    public int MissingReferenceSheets { get; } = glossaryBuild?.MissingSheetCount ?? 0;
    public int MissingReferenceEntries { get; } = glossaryBuild?.MissingEntryCount ?? 0;
    public int RetainedTermCount { get; } = glossaryBuild?.Terms.Count ?? 0;
    public int FilesSucceeded => Files.Count(file => file.Success);
    public int FilesFailed => Files.Count(file => !file.Success);
    public int EntriesEligible => Files.Sum(file => file.EntriesEligible);
    public int EntriesTranslated => Files.Sum(file => file.EntriesTranslated);
    public int EntriesSkipped => Files.Sum(file => file.EntriesSkipped);
    public int EntriesReused => Files.Sum(file => file.EntriesReused);
    public int EntriesRemoved => Files.Sum(file => file.EntriesRemoved);
}
