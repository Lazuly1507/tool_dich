# Unity TextAsset Translator

A .NET 10 command-line tool for translating Unity TextAsset JSON files that you own or are authorized to modify. It does not download games, inspect files outside the input folder, or modify source files.

For a concise project overview and code map, see [docs/PROJECT_CONTEXT.md](docs/PROJECT_CONTEXT.md).

## Requirements

- .NET SDK 10.
- Extracted TextAsset JSON files in an input folder. Only files with a `.json` extension under that folder are considered; reparse points are skipped.
- A user-authored crypto configuration with the exact settings for the target data. The tool does not guess an algorithm or key.

The supported codec is AES/Rijndael-compatible 128-bit block encryption in ECB mode with PKCS7 padding, followed by strict UTF-8 decoding. AES keys must decode to 16, 24, or 32 bytes. `Rijndael` here means Rijndael with AES's 128-bit block size; other Rijndael block sizes are not supported.

## Crypto configuration

Create a private JSON file, for example `crypto.config.json`:

```json
{
  "algorithm": "AES",
  "mode": "ECB",
  "padding": "PKCS7",
  "keyFormat": "Base64",
  "keyEnvironmentVariable": "UNITY_TEXTASSET_AES_KEY",
  "encoding": "UTF-8"
}
```

Accepted values are `AES` or `Rijndael`, `ECB`, `PKCS7`, `Base64` or `Hex`, and `UTF-8`. Specify exactly one of `key` or `keyEnvironmentVariable`. Prefer the environment-variable form so key material is not stored in the config file. The variable contains the key in the configured Base64 or hex format.

PowerShell example using a key you obtained and are authorized to use:

```powershell
$env:UNITY_TEXTASSET_AES_KEY = '<your-authorized-key>'
```

Do not use a key from a game you are not authorized to modify. Do not put keys in command-line arguments, source control, or logs. The configuration file itself should be kept private.

## Commands

Run commands from this project directory.

### List sheets

This reads JSON fields only; it does not decode `m_Script`:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --list-only
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --list-only --sheet-filter 'EN_*'
```

### Dry-run one sheet or a filtered set

Dry-run decrypts and parses XML, then reports eligible and skipped entry counts. It creates no output and makes no provider calls:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --crypto-config 'C:\private\crypto.config.json' --dry-run --sheet 'EN_UI'
```

To also build the retained-term glossary locally during a dry-run, supply the English and Vietnamese reference folders. Reference JSON files are paired by their `m_Name` values (case-insensitive), not their filenames; entries pair by exact, unnamespaced `entry/@name`. If references use another key, provide `--reference-crypto-config`; otherwise the current `--crypto-config` is reused:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --crypto-config 'C:\private\crypto.config.json' --reference-source 'C:\work\reference-en' --reference-translated 'C:\work\reference-vi' --dry-run --sheet 'EN_UI'
```

Reference sets are read locally and are never sent to a provider or written as plaintext. Missing sheet or entry pairs are skipped and counted. Duplicate sheet names, duplicate or missing entry names in paired sheets, malformed JSON, decryption failures, or invalid XML stop the run before remote consent or provider calls.

### Try one sheet with the local mock

Start with one small sheet. `--sheet` matches `m_Name` exactly; the mock provider is local and is not a real translation service:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider mock --source-lang en --target-lang vi --sheet 'EN_UI'
```

Add both reference folders to enable retained-term protection in dry-runs and translations. Use the same crypto config for all folders unless the reference files have a separate key:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --reference-source 'C:\work\reference-en' --reference-translated 'C:\work\reference-vi' --provider mock --source-lang en --target-lang vi --sheet 'EN_UI'
```

The glossary is global across matched reference sheets and entries: any ASCII English word present in the English source entry and retained as a whole word in the corresponding Vietnamese reference entry can be kept untranslated everywhere, including common words such as “gate” or “shell.” Matching is case-insensitive; recognized regular plural patterns include consonant + `y` → `ies`, endings `s`, `x`, `z`, `ch`, or `sh` → `es`, and the default `s` plural (with `o` also accepting `es`). Punctuation and hyphens separate words; embedded forms next to digits or underscores are not matched during protection. Irregular forms such as `wolf`/`wolves`, other spelling changes, non-ASCII spellings, synonyms, and terms absent from the source side are not inferred. Source spelling and capitalization are restored in output. The report shows only counts, never terms or text.

### Update translations from an older release

Use the current English TextAsset folder as `--input`, then supply the old English and Vietnamese folders. Sheets are paired by `m_Name`, and entries by exact `entry/@name`. An old Vietnamese entry is reused only when its matching old English entry has exactly the same parsed inner XML as the current entry, including text, whitespace, markup, and placeholders. New entries, changed entries, and entries without an old translation are sent through the selected provider; old entries no longer present in the current source are omitted. Current entry order, attributes, and JSON metadata are retained.

Preview one sheet first. This only decodes, compares, and counts; it creates no output and makes no provider calls:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets-new' --crypto-config 'C:\private\crypto.config.json' --update-from-source 'C:\work\textassets-1.0.30' --update-from-translated 'C:\work\translation-1.0.30' --dry-run --sheet 'EN_Greymoor'
```

Then update one sheet into a separate output directory. Add `--update-crypto-config` only if the two older folders use a different key/configuration:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets-new' --output 'C:\work\translation-new' --crypto-config 'C:\private\crypto.config.json' --update-from-source 'C:\work\textassets-1.0.30' --update-from-translated 'C:\work\translation-1.0.30' --provider mock --source-lang en --target-lang vi --sheet 'EN_Greymoor'
```

For a real provider, replace `mock` with the configured provider and review/confirm the normal remote-data disclosure. Only new or changed current entry text is sent; old source and translated folders are processed locally and are not sent. Use `--all-sheets` explicitly for a multi-sheet update. The report includes counts for `reused` and `removed` entries. Changed source entries are translated anew rather than carrying forward a potentially stale translation. The old folders and current input remain untouched; to restore the prior translation, keep using its original folder and discard or rename the separate output folder.

For an explicitly confirmed multi-sheet update:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets-new' --output 'C:\work\translation-new' --crypto-config 'C:\private\crypto.config.json' --update-from-source 'C:\work\textassets-1.0.30' --update-from-translated 'C:\work\translation-1.0.30' --provider deepl --source-lang EN --target-lang VI --sheet-filter 'EN_*' --all-sheets --confirm-remote
```

Keep the current input, old English source, and old translated folders in separate, non-overlapping directories. The output folder must also be disjoint from all of them.

### Use an official remote provider

Set the provider key in the current process environment. Do not pass keys as CLI options:

```powershell
$env:GOOGLE_TRANSLATE_API_KEY = '<your-Google-Cloud-Translation-key>'
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider google --source-lang en --target-lang vi --sheet 'EN_UI'
```

For DeepL:

```powershell
$env:DEEPL_AUTH_KEY = '<your-DeepL-key>'
# Optional for DeepL API Free; the default endpoint is the Pro endpoint.
$env:DEEPL_API_URL = 'https://api-free.deepl.com/v2/translate'
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider deepl --source-lang EN --target-lang VI --sheet 'EN_UI'
```

### Use a Google AI Studio API key (Gemini)

The `google` provider above is for Google Cloud Translation and does not accept an AI Studio key. For a key created in [Google AI Studio](https://aistudio.google.com/apikey), use the separate `gemini` provider. Create the key there, then set it only in the current PowerShell session:

```powershell
$env:GEMINI_API_KEY = '<your-AI-Studio-key>'
# Optional: the default is gemini-3.5-flash-lite.
$env:GEMINI_MODEL = 'gemini-3.5-flash-lite'
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider gemini --source-lang en --target-lang vi --sheet 'EN_UI'
```

The program sends the key to Google's official Gemini `generateContent` API in the HTTPS `x-goog-api-key` header and never writes it to logs. It discloses the provider and data categories and asks for confirmation before the first remote request. Gemini API quota, free-tier eligibility, and charges depend on the Google project, model, and current Google AI Studio terms; check the project's usage page before large runs. `GEMINI_MODEL` may select another model enabled for that key. The current coordinator sends up to 20 entries sequentially per request; it does not split a single very long entry by character/token count.

### Use Copilot CLI (including Copilot Student)

Install [Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli) and sign in once with the account you intend to use. Confirm `copilot` is available on `PATH`, then start with a single sheet:

```powershell
copilot login
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider copilot --source-lang en --target-lang vi --sheet 'EN_UI'
```

The tool leaves model selection automatic and does not send an API key. Each batch contains up to 20 entries and is sent by a separate non-interactive Copilot CLI process; that process must finish before the next batch starts. It disables tools, custom instructions, built-in MCPs, and per-run session syncing, and does not run Copilot concurrently. Existing translation-cache hits are skipped.

Copilot Student uses automatic model selection and has an AI-credit allowance ([plan details](https://docs.github.com/en/copilot/get-started/plans)). Actual credit use varies with the selected model and input/output tokens, so the tool does not promise a fixed credit cost. Translation text and protected placeholder/markup tokens are sent to GitHub Copilot services after the normal disclosure and confirmation. Check your current Copilot usage/credit information in GitHub; do not treat a prior estimate as a guaranteed cap.

Before the first remote request, the CLI prints a disclosure naming the provider and stating that selected translated entry text, opaque protection tokens for retained terms and placeholder/markup/control text, and source/target language codes will be sent. It states that reference sets are processed locally and are not sent, and that sheet names, keys/IDs, attributes, and other JSON metadata are excluded. Interactive runs ask for confirmation; use `--confirm-remote` only after reviewing this disclosure when running non-interactively or when explicitly confirming in advance. Provider fees, retention, and privacy terms apply.

Copilot CLI keeps a local session history containing prompts and responses, even though this tool passes `--sync-session=off` to prevent syncing these runs to your GitHub account. Local history is not automatically deleted; it is stored under the configured `COPILOT_HOME` (by default `%USERPROFILE%\\.copilot\\session-state\\`, with an index in the adjacent session store). Review and delete sessions using Copilot CLI's supported session controls if needed. Do not proceed if retaining this local history is unacceptable.

Google Cloud Translation uses its official v2 HTTPS endpoint; its API key is sent to Google as an encoded HTTPS query parameter. Gemini uses Google's official `generateContent` HTTPS endpoint and the `x-goog-api-key` header. DeepL uses its official HTTPS v2 endpoint and sends its key in the authorization header. Copilot CLI uses the signed-in Copilot account. The translator itself does not log credentials or request/response text, but Copilot CLI's local session history is an exception and is described above. If using a proxy or diagnostics outside this application, ensure they do not capture credentials or payloads.

### Explicit multi-sheet run

Folder-wide translation is never the default. Pass `--all-sheets` explicitly; optionally narrow it with a name filter:

```powershell
dotnet run --project src\UnityTextAssetTranslator -- --input 'C:\work\textassets' --output 'C:\work\translated' --crypto-config 'C:\private\crypto.config.json' --provider deepl --source-lang EN --target-lang VI --sheet-filter 'EN_*' --all-sheets --confirm-remote
```

The output directory must be disjoint from the current input folder, both glossary reference folders, and both update reference folders. Update mode also requires the current input, old English source, and old translated folders to be separate and non-overlapping. The output preserves input-relative paths. The root output filename `.translation-cache.json` is reserved for the local cache.

## XML selection and preservation

By default, the tool selects elements matching `//entry`; use `--entry-xpath` for another schema, and run `--dry-run` first. Only selected element content is translated. Element/attribute names, keys/IDs, order, placeholders, inline XML or escaped markup, CDATA boundaries, and whitespace/control sequences are protected. If protected content changes or translated content cannot form valid XML, the sheet fails and no new output is published for it.

The tool only understands the configured entry selector; it does not infer a game's XML schema. Entry text is not printed to logs. Error reports identify the file and entry index where possible.

## Output, cache, and recovery

- Original input files are read-only to this tool. Each output file is staged, decoded again, checked for valid XML, entry count, and ordered key/ID identity, then atomically published.
- A failed sheet does not publish a new output file. Previously completed output files remain available if a later sheet fails.
- `.translation-cache.json` is local to the output directory and stores hashes, provider/language identifiers, and translated results. It can contain translated text. Delete this file to clear the cache; malformed caches are reported, and symlinks/reparse points are rejected.
- To revert, use the untouched input folder and discard or rename the separate output folder. Do not copy translated output back over source files.

## Tests

```powershell
dotnet test UnityTextAssetTranslator.slnx
```

Tests use synthetic JSON/XML, fake HTTP handlers, a fake Copilot prompt executor, or the mock provider. They do not call Copilot, Google, DeepL, or any paid/external translation service.
