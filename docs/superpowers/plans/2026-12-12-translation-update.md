# Updating Existing Translations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reuse unchanged Vietnamese entries from an older release and translate only new or changed entries in the current English TextAsset set.

**Architecture:** Add an update mode to the existing CLI with old English and old translated directories. A pure planner pairs sheets by `m_Name` and selected entries by exact `entry/@name`, marks an entry reusable only when its old/current English inner XML is exactly equal and a prior translation exists, then the runner copies only that old translated inner content into the current XML. All other current entries use the existing protected-content, provider, cache, output-validation, and round-trip paths.

**Tech Stack:** .NET 10, C#, `System.Xml.Linq`, existing CLI parser, runner, xUnit tests.

**Spec:** `docs/superpowers/specs/2026-12-12-translation-update-design.md`

## Global Constraints

- “The current input directory remains the new English source.”
- “Pair sheets by `m_Name` and entries by exact `entry/@name`.”
- “Reuse an old Vietnamese entry only when its corresponding old English entry and current English entry have identical inner XML content, including text, markup, placeholders, and whitespace, and the old translation preserves the current entry's protected placeholders, markup, entities, and controls.”
- “Send only new or changed current entries to the configured translation provider.”
- “Entries only present in the old version are counted as removed and are not written.”
- “Keep input and reference folders read-only; write and validate output using the existing separate-output and round-trip safeguards.”
- “Current input, old English source, and old translated folders must be separate, disjoint directories to prevent accidental self-matching or using source text as a translation.”
- “Dry-run computes reuse/translation/removal counts without provider calls or output.”
- “A selected single sheet remains the safe initial workflow; multiple sheets still require `--all-sheets`.”
- “Duplicate or malformed identities fail the update before any provider call.”

## Review Focus

- Duplicate `m_Name` or selected `entry/@name` in any compared set: fail before consent/provider/output; cover in planner and runner tests.
- Missing old sheet/entry or old translation: translate that current entry rather than guessing; cover in planner and integration tests.
- Whitespace, markup, or placeholder changes in source inner XML: classify as changed and retranslate; cover with exact-match edge tests.
- Entries removed from current source: omit them from output and count them as removed; cover with output round-trip test.
- All entries reusable or no translatable content after planning: do not call the provider or request remote consent; cover with a counting provider and disclosure writer.

---

### Task 1: Add update-mode CLI options and report fields

**Files:**
- Modify: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Modify: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Modify: `src/UnityTextAssetTranslator/Processing/RunReport.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`

**Interfaces:**
- Consumes: Existing `RunOptions`, selection flags, and `FileRunResult`.
- Produces: `UpdateSourceDirectory`, `UpdateTranslatedDirectory`, and `UpdateCryptoConfigPath` values in `RunOptions`; per-file and aggregate update counts for reused and removed entries.

- [x] **Step 1: Add parser tests** for `--update-from-source <dir>` and `--update-from-translated <dir>` as a required pair, optional `--update-crypto-config <file>`, acceptance in dry-run and translation mode, rejection in list-only mode, rejection of an unpaired option or crypto config without the pair, and unchanged explicit `--sheet`/`--all-sheets` requirements.
- [x] **Step 2: Run the parser test class** with `dotnet test UnityTextAssetTranslator.slnx --configuration Release --filter FullyQualifiedName~CommandLineParserTests`; confirm the new cases fail before implementation.
- [x] **Step 3: Extend `RunOptions` and parser validation** with the three update properties. Default old-folder crypto to the current crypto config in the runner, not in command-line parsing.
- [x] **Step 4: Add `EntriesReused` and `EntriesRemoved` to `FileRunResult` and aggregate properties to `RunReport`**, defaulting both to zero so existing call sites preserve behavior.
- [x] **Step 5: Rerun the parser test class** and verify all parser tests pass.

### Task 2: Implement deterministic update planning

**Files:**
- Create: `src/UnityTextAssetTranslator/Processing/TranslationUpdatePlanner.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationUpdatePlannerTests.cs`

**Interfaces:**
- Consumes: `XmlEntryProcessor.Select(XDocument, string)` and three decoded XML documents: current English, old English, and old translated.
- Produces:
  - `TranslationUpdatePlanner.Create(XDocument currentSource, XDocument oldSource, XDocument oldTranslated, string entryXPath) -> TranslationUpdatePlan`
  - `TranslationUpdatePlan(IReadOnlyList<TranslationUpdateEntry> Entries, int ReusedCount, int RemovedCount)`
  - `TranslationUpdateEntry(XmlEntry CurrentEntry, string? ReusableInnerXml, bool ReuseTranslation)`
  - `TranslationUpdateException` for duplicate/missing selected entry names or ambiguous input identities.

- [x] **Step 1: Write tests** for exact unchanged inner XML reuse; changed text, whitespace, markup, or placeholder requiring translation; missing old sheet/entry/translation requiring translation; exact ordinal entry-name matching; duplicate or missing selected entry names failing; and removed count based on old-source names absent from current source.
- [x] **Step 2: Run the planner tests** with `dotnet test UnityTextAssetTranslator.slnx --configuration Release --filter FullyQualifiedName~TranslationUpdatePlannerTests`; confirm they fail before implementation.
- [x] **Step 3: Implement the planner** using `XmlEntryProcessor.Select` for the configured selector, case-insensitive sheet pairing at the runner boundary, exact ordinal entry-name keys, and equal node counts plus `XNode.DeepEquals` for each corresponding inner node to enforce strict source equality.
- [x] **Step 4: Rerun the planner tests** and verify all classification and duplicate-input cases pass.

### Task 3: Integrate update planning into the runner

**Files:**
- Modify: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Modify: `src/UnityTextAssetTranslator/Processing/RunReport.cs`
- Modify: `src/UnityTextAssetTranslator/Processing/OutputValidator.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/OutputValidatorTests.cs`

**Interfaces:**
- Consumes: `RunOptions` update properties and `TranslationUpdatePlanner.Create(...)`.
- Produces: Update-aware `RunReport` counts; output files based on current JSON/XML with unchanged prior translated inner content copied into current entries and only non-reusable translatable entries sent through `TranslationCoordinator`.

- [x] **Step 1: Add runner tests** proving unchanged entries are reused with zero provider calls; new and changed entries alone are passed to the provider; removed entries are absent from output and counted; current entry ordering, attributes, and JSON metadata remain intact; old/current source files remain byte-identical; and dry-run produces counts without output/provider calls.
- [x] **Step 2: Add tests** proving duplicate sheet/entry identities fail before remote consent/provider calls, and all-reusable updates do not request remote consent or invoke the provider.
- [x] **Step 3: Run the targeted runner tests** with `dotnet test UnityTextAssetTranslator.slnx --configuration Release --filter FullyQualifiedName~TranslationRunnerTests`; confirm the new cases fail before implementation.
- [x] **Step 4: Load and validate old source/translation directories** with the selected crypto configuration, pair sheets by case-insensitive `m_Name`, reject duplicate sheets, verify all output roots are disjoint, and produce per-current-sheet plans before any provider call.
- [x] **Step 5: Apply reusable translated inner XML** to a copy of the current XML, select only planned non-reusable entries for the existing protected translation pipeline, and maintain reused/removed counts for success and failure reports.
- [x] **Step 6: Skip remote consent and provider invocation when no update entry needs translation**, while retaining existing consent and disclosure behavior whenever a remote provider will receive text.
- [x] **Step 7: Write through `WriteValidatedOutputAsync`** so the current JSON fields, ordering, identity checks, staging, and round-trip decode safeguards remain in force.
- [x] **Step 8: Keep report semantics explicit:** `EntriesEligible`/`EntriesTranslated` count only entries sent to/returned by the provider; `EntriesSkipped` counts non-translatable new/changed entries; reusable entries and removed entries use their dedicated counters.
- [x] **Step 9: Rerun the targeted runner tests** and verify the source immutability, no-call, selective-translation, removal, and failure cases pass.

### Task 4: Document update workflow and verify the complete CLI

**Files:**
- Modify: `src/UnityTextAssetTranslator/Program.cs`
- Modify: `README.md`

**Interfaces:**
- Consumes: The new update options and report counters from Tasks 1–3.
- Produces: CLI help and README instructions for a one-sheet update trial, dry-run, explicit multi-sheet update, crypto configuration, provider disclosure, and output recovery.

- [x] **Step 1: Update CLI help and README** with commands using current input, old English source, old Vietnamese translation, optional old crypto config, `--dry-run`, a single `--sheet`, and explicit `--all-sheets`; explain exact XML matching and removed-entry handling.
- [x] **Step 2: Run focused tests and CLI help** with `dotnet test UnityTextAssetTranslator.slnx --configuration Release --filter "FullyQualifiedName~CommandLineParserTests|FullyQualifiedName~TranslationUpdatePlannerTests|FullyQualifiedName~TranslationRunnerTests|FullyQualifiedName~OutputValidatorTests"` and `dotnet run --project src\UnityTextAssetTranslator -- --help`; verify commands and update counters appear without breaking existing options.
- [x] **Step 3: Run the full Release suite** with `dotnet test UnityTextAssetTranslator.slnx --configuration Release`; verify zero failed tests.
