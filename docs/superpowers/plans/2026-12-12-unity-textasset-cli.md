# Unity TextAsset Translation CLI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a .NET 10 CLI that translates only explicitly selected, user-authorized Unity TextAsset JSON files, while preserving source files and XML structure.

**Architecture:** Keep the new CLI isolated from the existing asset dumps. Separate strict JSON/crypto decoding, XML entry protection, translation providers/cache/retries, and per-file orchestration/verification; expose them through a small named-option CLI.

**Tech Stack:** .NET 10, C#, System.Text.Json, System.Xml.Linq, HttpClient, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-unity-textasset-cli-design.md`

## Global Constraints

- Process only JSON files discovered under the explicitly supplied input directory; skip reparse points and reject overlapping input/output directories.
- Never overwrite or modify source files; stage and validate each destination before publishing it.
- Require explicit algorithm, mode, padding, key format/key source, and encoding; accept only AES/Rijndael, ECB, PKCS7, and UTF-8.
- Remote credentials come only from provider-specific environment variables; remote sending requires a clear disclosure and `--confirm-remote` or interactive yes.
- A normal translation requires `--sheet <m_Name>` or explicit `--all-sheets`; tests never call paid services or external hosts.
- Do not log translated/source content, credentials, or key material.
- Only selected entry content may be translated; preserve XML metadata/order, key/ID attributes, placeholders, markup, and control text.

## Review Focus

- Malformed or ambiguous crypto config must fail without trying another algorithm/key; test invalid values and bad key lengths in Task 2.
- Provider changes to protected tokens or authentication failures must stop without unsafe output or retry; test both in Task 4.
- XML with namespaces, nested inline elements, placeholders, whitespace/control content, or malformed translated markup must preserve structure or abort the sheet; test in Task 3.
- Output paths must never collide with or traverse input/reparse-point paths; test source immutability and path rejection in Task 5.
- Re-decode validation must catch changed entry counts or ordered IDs before publication; test output verification in Task 5.

---

### Task 1: Create project and safe CLI contract

**Files:**
- Create: `UnityTextAssetTranslator.slnx`
- Create: `src/UnityTextAssetTranslator/UnityTextAssetTranslator.csproj`
- Create: `src/UnityTextAssetTranslator/Program.cs`
- Create: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Create: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/UnityTextAssetTranslator.Tests.csproj`
- Create: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`

**Interfaces:**
- Produces `RunOptions` with `InputDirectory`, optional `OutputDirectory`, `CryptoConfigPath`, `Provider`, `SourceLanguage`, `TargetLanguage`, `SheetName`, `SheetFilter`, `EntryXPath`, and flags `ListOnly`, `DryRun`, `AllSheets`, `ConfirmRemote`.
- Produces `CommandLineParser.Parse(string[] args) -> RunOptions`; invalid combinations raise a user-safe `CommandLineException`.
- List-only requires only input and filters; dry-run requires input and crypto config; translation additionally requires output, provider, source/target language and exactly one of sheet or all-sheets.

- [ ] **Step 1: Write parser tests** for `--sheet` versus `--all-sheets`, required translation options, list-only, dry-run, duplicate/conflicting modes, and unknown options.
- [ ] **Step 2: Run the targeted tests** with `dotnet test tests/UnityTextAssetTranslator.Tests/UnityTextAssetTranslator.Tests.csproj --filter FullyQualifiedName~CommandLineParserTests`; expect the new test project/types to be absent.
- [ ] **Step 3: Create the .NET 10 solution/projects and implement `RunOptions` and `CommandLineParser.Parse`** with no command-line key/API-key values accepted.
- [ ] **Step 4: Run the targeted parser tests**; expect all pass and invalid combinations produce nonzero CLI exit status without printing sensitive values.

### Task 2: Implement strict crypto configuration and codec

**Files:**
- Create: `src/UnityTextAssetTranslator/Configuration/CryptoConfiguration.cs`
- Create: `src/UnityTextAssetTranslator/Crypto/TextAssetCodec.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Crypto/CryptoConfigurationTests.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Crypto/TextAssetCodecTests.cs`

**Interfaces:**
- `CryptoConfiguration.Load(string path, IReadOnlyDictionary<string,string?> environment) -> CryptoConfiguration` reads `algorithm`, `mode`, `padding`, `keyFormat`, `key` or `keyEnvironmentVariable`, and `encoding`.
- `TextAssetCodec.Decode(string scriptBase64, CryptoConfiguration config) -> string` strips at most one leading U+FEFF, strictly decodes Base64, decrypts using AES-compatible 128-bit block ECB/PKCS7, and strictly decodes UTF-8.
- `TextAssetCodec.Encode(string xml, CryptoConfiguration config) -> string` performs the exact inverse and returns Base64 without a BOM.

- [ ] **Step 1: Write tests** for a leading Base64 BOM, deterministic UTF-8 XML round-trip, Base64/hex key parsing, unsupported algorithm/mode/padding/encoding, missing key, invalid key length, malformed Base64, and invalid padding.
- [ ] **Step 2: Run `dotnet test ... --filter FullyQualifiedName~Crypto`** and confirm the tests fail before implementation.
- [ ] **Step 3: Implement strict config parsing and `TextAssetCodec`**; do not fall back between algorithms, encodings, or keys.
- [ ] **Step 4: Re-run the crypto tests** and verify decode/encode round-trips the synthetic XML exactly at the plaintext-string level.

### Task 3: Parse TextAsset JSON and protect XML entry content

**Files:**
- Create: `src/UnityTextAssetTranslator/Input/TextAssetJsonDocument.cs`
- Create: `src/UnityTextAssetTranslator/Xml/XmlEntry.cs`
- Create: `src/UnityTextAssetTranslator/Xml/ProtectedContent.cs`
- Create: `src/UnityTextAssetTranslator/Xml/XmlEntryProcessor.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Xml/XmlEntryProcessorTests.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Input/TextAssetJsonDocumentTests.cs`

**Interfaces:**
- `TextAssetJsonDocument.Parse(string json) -> TextAssetJsonDocument` requires string `m_Name` and `m_Script`; `WithScript(string script) -> string` preserves all other JSON property values.
- `XmlEntryProcessor.Select(XDocument document, string entryXPath) -> IReadOnlyList<XmlEntry>` selects only configured elements, default XPath `//entry`, and retains document-order index plus ordered `key`/`id` attribute identity.
- `ProtectedContent.Prepare(XElement entry) -> ProtectedTranslation` serializes inner XML, replaces markup, recognized placeholders, and control/whitespace sequences with deterministic unique sentinels, and exposes only the resulting translatable text.
- `ProtectedContent.Restore(string translated, ProtectedTranslation original) -> string` requires the exact protected-token sequence/count and valid XML before returning restored inner XML; otherwise raises an entry-specific safe exception.
- `XmlEntryProcessor.Apply(XElement entry, string restoredInnerXml)` changes child content only, never element/attribute names or attributes.

- [ ] **Step 1: Write synthetic XML tests** proving only entry content is selected, placeholders/tags/control whitespace are protected, namespaced entry XPath works, and entry order/key/ID identity stays unchanged.
- [ ] **Step 2: Write JSON tests** proving `m_Name` and all unrelated nested fields remain semantically unchanged after `m_Script` replacement.
- [ ] **Step 3: Run the targeted XML/JSON tests** and confirm failures before implementation.
- [ ] **Step 4: Implement JSON parsing and the XML protection/restore pipeline**; if a provider changes token count/order or restored content is invalid XML, fail the whole sheet before output.
- [ ] **Step 5: Re-run targeted tests**; verify serialized/reparsed documents retain entry order and attributes.

### Task 4: Add mock and official translation providers

**Files:**
- Create: `src/UnityTextAssetTranslator/Translation/ITranslationProvider.cs`
- Create: `src/UnityTextAssetTranslator/Translation/MockTranslationProvider.cs`
- Create: `src/UnityTextAssetTranslator/Translation/GoogleCloudTranslationProvider.cs`
- Create: `src/UnityTextAssetTranslator/Translation/DeepLTranslationProvider.cs`
- Create: `src/UnityTextAssetTranslator/Translation/TranslationCoordinator.cs`
- Create: `src/UnityTextAssetTranslator/Storage/TranslationCache.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Translation/ProviderAdapterTests.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Translation/TranslationCoordinatorTests.cs`

**Interfaces:**
- `ITranslationProvider.TranslateBatchAsync(IReadOnlyList<string> texts, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken) -> Task<IReadOnlyList<string>>`; expose provider identity and required environment-variable name, never a secret value.
- Google and DeepL adapters use their official REST APIs through injected `HttpClient`; the API key is read from the documented environment variable and is never placed in logs or surfaced in exception text.
- `GoogleCloudTranslationProvider` uses `https://translation.googleapis.com/language/translate/v2` with `GOOGLE_TRANSLATE_API_KEY`; `DeepLTranslationProvider` uses `/v2/translate` on `api.deepl.com` by default, accepts `api-free.deepl.com` through `DEEPL_API_URL`, and reads `DEEPL_AUTH_KEY`. Reject DeepL JSON request bodies larger than 128 KiB before sending.
- `TranslationCoordinator.TranslateAsync(...)` uses batches of at most 20, cache keys of source SHA-256 + source/target language + provider identity, a one-second minimum request interval, 30-second request timeout, and up to three exponential-backoff retries only for network/408/429/5xx failures.
- `TranslationCache` stores local hash/language/provider/translated-result records in the output directory; key material is SHA-256 of provider, source/target language and stable protected source text. It reports malformed or inaccessible cache files instead of silently ignoring them.

- [ ] **Step 1: Write fake-handler tests** for Google/DeepL request shape, language mapping, batch response order, missing credentials, and sanitized auth/input errors; tests must never use live endpoints.
- [ ] **Step 2: Write coordinator tests** for batching, cache hits, rate spacing through an injectable delay, three transient retries, no auth/invalid-input retry, and mock provider errors.
- [ ] **Step 3: Run targeted provider/coordinator tests** and confirm the new interfaces are absent.
- [ ] **Step 4: Implement provider adapters and coordinator**; classify provider responses without including request text, keys, or response bodies in surfaced diagnostics.
- [ ] **Step 5: Re-run targeted tests**; assert no external network calls and exact provider invocation counts.

### Task 5: Orchestrate safe file runs and verify output

**Files:**
- Create: `src/UnityTextAssetTranslator/Input/AssetScanner.cs`
- Create: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Create: `src/UnityTextAssetTranslator/Reporting/RunReport.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`
- Create: `tests/UnityTextAssetTranslator.Tests/Processing/AssetScannerTests.cs`

**Interfaces:**
- `AssetScanner.FindJsonFiles(string inputDirectory) -> IReadOnlyList<string>` recursively discovers JSON under input, skips reparse points, and returns paths contained by the canonical input root.
- `TranslationRunner.RunAsync(RunOptions options, CancellationToken cancellationToken) -> Task<RunReport>` supports list-only, dry-run, one-sheet translation, and explicit all-sheets; dry-run decodes/parses only and never invokes the provider.
- For translation, runner discloses provider and data categories before any remote request, requires `--confirm-remote` when noninteractive or an interactive yes, validates disjoint input/output roots, writes a temporary destination, re-decodes it, parses XML, compares entry count and ordered key/ID attributes, and atomically publishes only validated files.
- A per-file failure yields no new file for that sheet, is reported without content/secrets, and does not erase outputs already completed for other sheets.

- [ ] **Step 1: Write runner tests** for list-only/no API, dry-run/no API and entry counts, mock translation, provider exception, malformed payload, invalid translated XML, key/ID/order mismatch, no source modification, and disjoint-path/reparse-point enforcement.
- [ ] **Step 2: Run targeted runner/scanner tests** and confirm failure before implementation.
- [ ] **Step 3: Implement scanner, run report, and `TranslationRunner.RunAsync`** with temporary-file validation and safe per-file publication.
- [ ] **Step 4: Re-run targeted tests** and compare source file bytes before/after; verify invalid results never publish a new output file.
- [ ] **Step 5: Run all tests** with `dotnet test UnityTextAssetTranslator.slnx`; expect all tests pass, with no network access.

### Task 6: Finish CLI integration and user documentation

**Files:**
- Modify: `src/UnityTextAssetTranslator/Program.cs`
- Create: `README.md`
- Modify: `docs/superpowers/specs/2026-12-12-unity-textasset-cli-design.md` only if verified behavior differs from its decisions.

**Interfaces:**
- `Program.Main(string[] args) -> Task<int>` parses options, dispatches list/dry-run/translation, prints sanitized aggregate file/entry counts, displays remote disclosure and prompts before the first network request, and returns nonzero on validation or run failures.
- README documents crypto config fields and formats without game keys, provider environment variables, input/output and sheet commands, `--list-only`, `--dry-run`, `--sheet`, `--all-sheets`, `--confirm-remote`, privacy/cost disclosure, cache removal, and recovery by discarding output and retaining the untouched input.

- [ ] **Step 1: Add CLI integration tests** invoking the parser/runner with synthetic temporary JSON, confirming default scope refuses folder-wide translation and remote confirmation occurs before provider invocation.
- [ ] **Step 2: Implement `Program.Main` and README**; include no real asset, game-specific key, or live-provider command in tests.
- [ ] **Step 3: Run `dotnet test UnityTextAssetTranslator.slnx`** and verify all tests pass.
- [ ] **Step 4: Run CLI smoke tests** on generated synthetic fixtures only: `--list-only`, `--dry-run`, a one-sheet mock translation, and refusal without `--all-sheets` or remote confirmation as appropriate.
- [ ] **Step 5: Review generated reports and README** to confirm no source text, API keys, or crypto keys appear in logs or documentation.
