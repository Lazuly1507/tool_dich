# Unity TextAsset Translation CLI design

## Intent

Create an isolated .NET 10 CLI for translating user-authorized Unity TextAsset JSON files. It must not discover or process anything outside the explicitly supplied input folder, modify source files, or contact a translation service without explicit provider configuration and user confirmation.

## Goals and non-goals

- Decode `m_Script` from Base64, allowing a leading U+FEFF, then decrypt and parse UTF-8 XML using only an explicit user-supplied crypto configuration.
- Support AES/Rijndael-compatible 128-bit block encryption in ECB mode with PKCS7 padding. Do not infer algorithms, keys, or encodings.
- Translate entry content only. Preserve XML structure, metadata, ordering, keys/IDs, inline markup, placeholders, and valid escaping. Abort a sheet if protected tokens cannot be preserved.
- Write translated JSON under a separate output directory with input-relative paths, then decode and validate each output against its source.
- Provide list-only, dry-run, single-sheet and explicit all-sheets workflows; mock, Google Cloud Translation, and DeepL providers; batching, local hash/language cache, rate limiting, and retry only for transient failures.
- Do not download games/assets, provide game-specific keys, log content or credentials, or call paid services in tests.

## Approaches considered

1. **Official provider SDKs:** less HTTP plumbing, but adds provider dependencies and makes isolated/mock testing heavier.
2. **Official REST APIs with `HttpClient` (chosen):** keeps the project dependency-light, supports both providers through one interface, and allows deterministic mock-provider tests. Provider request/response handling will be isolated and will never log request bodies, key-bearing URLs, or credentials.

## Proposed design

- Add a self-contained `unity-textasset-translator` project targeting .NET 10, with a CLI, focused unit-test project, and README; do not alter or inspect the existing dump folders.
- Split responsibilities into input discovery/JSON handling, strict crypto codec, XML entry selection and protected-token validation, `ITranslationProvider`, cache/retry/rate control, output validation, and aggregate reporting.
- Default to selecting XML `<entry>` elements; accept an explicit selector for other schemas. Only their content is eligible for translation; element names and attributes remain metadata.
- Require `--sheet` for a normal translation run, or an explicit `--all-sheets` flag. List and dry-run make no provider calls.
- For remote providers, require a configured environment API key and a clear preflight disclosure that entry text will be sent to the chosen provider; require explicit confirmation before the first request. Read credentials only from environment variables, never command-line arguments or logs.
- Use a user-authored crypto config file containing algorithm, mode, padding, key representation, and encoding. Do not include an example game key.
- Use mock-only tests with synthetic XML/JSON for BOM handling, protected markup/placeholders, ordering and IDs, provider errors, invalid payloads, round-trip codec, and source immutability.
- Reject overlapping input/output directories, preserve relative paths, and verify output by decoding it again and comparing entry count and key/ID sequence before reporting success.

## Important implementation decisions

- Translation requests may contain source entry text and placeholders, but not keys, IDs, JSON fields, or unrelated files. Local cache entries contain hashes, language pair, provider identity, and translated results.
- Temporary/authentication/invalid-input failures will not be conflated: only transient provider/network failures receive bounded exponential backoff; authentication and invalid-input failures stop without retry.
- Errors and reports identify file/sheet and entry index or identifier without printing entry text or secrets.
- Because no existing project or XML sample was inspected, the default entry selector is conservative and configurable; users must dry-run first and choose the correct selector for their own XML schema.
- CLI syntax uses named options: `--input`, `--output`, `--crypto-config`, `--provider`, `--source-lang`, `--target-lang`, and `--sheet` for a normal translation. `--all-sheets` is the explicit batch confirmation; `--sheet-filter`, `--entry-xpath`, `--list-only`, `--dry-run`, and `--confirm-remote` are optional workflow options.
- Crypto JSON requires `algorithm`, `mode`, `padding`, `keyFormat`, `key` (or an environment-variable name), and `encoding`. Key formats are Base64 or hex; accepted algorithm/mode/padding/encoding values are explicitly validated against AES/Rijndael, ECB, PKCS7, and UTF-8. Credentials and keys are never emitted in diagnostics.
- Remote sending displays a disclosure naming the provider and stating that selected entry text and placeholders will be sent. Interactive runs require a yes response; noninteractive runs require `--confirm-remote`. API credentials come only from provider-specific environment variables.
- Source and target language codes are required and passed through as supplied (no hidden auto-detection). Provider batches contain at most 20 entries; requests are spaced by at least one second, use a 30-second timeout, and retry transient network/408/429/5xx failures at most three times with exponential backoff. Auth and invalid-input responses are not retried.
- The cache is a JSON file in the output directory, keyed by source-text SHA-256, source/target language, and provider. It is local and contains translated results; deleting the cache file clears it. Cache errors are reported rather than silently ignored.
- Protected XML markers are deterministic for identical entry markup/text so cached translations remain reusable across runs; a content-derived prefix is checked against the source to avoid collisions.
- Google uses the official Cloud Translation v2 REST endpoint and `GOOGLE_TRANSLATE_API_KEY`. DeepL uses the official v2 translate endpoint and `DEEPL_AUTH_KEY`; `DEEPL_API_URL` may select only the official `api.deepl.com` or `api-free.deepl.com` endpoint. DeepL requests over 128 KiB are rejected before sending.
- Each output file is staged and validated before atomic publication. In a multi-file run, a failed sheet produces no new output for that sheet, while already-published successful files remain. The run continues and reports failures.
- Input and output directories must be disjoint; input traversal skips reparse points to avoid following links outside the supplied folder.

## Acceptance checks

- `--list-only` and `--dry-run` make no network calls; translation requires explicit single-sheet or all-sheets scope.
- Missing/invalid crypto configuration and malformed Base64/XML fail explicitly without guessing.
- Mock tests cover preservation, failure handling, round-trip, output re-decode validation, and no source overwrite.
- README documents configuration, commands, privacy/cost disclosure, output recovery, and mock-only tests.
