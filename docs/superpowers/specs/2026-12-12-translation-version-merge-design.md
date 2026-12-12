# Translation Version Merge Design

## Intent

Continue a translation from an older Unity TextAsset version while avoiding provider calls for entries whose source text is unchanged and whose old translation can safely fit the new entry.

## Goals

- Accept three read-only data sets: previous English source, previous translated output, and current English source.
- Pair JSON assets by case-insensitive basename. A duplicate basename that makes a pairing ambiguous fails that current sheet instead of guessing.
- Pair selected XML entries by their non-empty, unnamespaced `entry/@name` value using ordinal exact comparison. Missing or duplicate names in a participating decoded sheet fail that sheet.
- Compare the previous and current source entry content locally. Reuse an old translation only when its matching old source content equals the new source content and its translated inner XML can be safely restored against the new entry's protected placeholders, markup, entities, and controls.
- Start from current-source XML so current metadata, entry order, and newly added entries remain authoritative. Translate new, changed, or non-reusable entries with the existing sequential coordinator and cache.
- Ignore entries removed from the current source. If a prior source or translation asset/entry is absent, do not reuse an unverified translation; translate the current entry.
- Keep all inputs read-only and use the existing staged output decode/validation process. Report reused entries separately from provider-translated and skipped entries.
- Keep one-sheet runs as the default. Multi-sheet runs still require explicit `--all-sheets`.

## Non-goals

- Pair by XML row number, XML `id`/`key`, or text similarity.
- Infer renamed entries or reuse a translation without a matching old source entry.
- Download game data or modify any source set.
- Change provider batching, caching, or remote-consent behavior.

## Approaches

1. Two-set merge: previous translated files plus current source files. This is simpler, but cannot distinguish unchanged English from edited English under the same `name`; reusing such a translation may be wrong.
2. Three-set source-aware merge: previous source, previous translation, and current source. This adds a folder but allows local source comparison so changed entries are sent for translation again.

Use approach 2, as chosen by the user, because version updates must not blindly reuse translations when text changes under a stable entry name.

## Design

Add required pair options `--previous-source <folder>` and `--previous-translated <folder>` for merge translation mode. Add optional `--previous-crypto-config <file>` for decoding both previous-version folders; when omitted, use `--crypto-config`. These options are available for translation and dry-run, but not list-only. All three input roots must be pairwise disjoint, and output must be disjoint from all three input roots.

For each selected current-source JSON file, locate at most one matching asset by case-insensitive basename in each previous-version folder. Ambiguous basenames fail the sheet. If either previous asset is absent, current entries are translated normally without reusing prior translations. Decode and parse each available counterpart with the configured crypto settings. In every participating XML, selected entries must have a non-empty, unique unnamespaced `name` attribute; otherwise fail the sheet.

Create name-indexed maps for the prior source, prior translation, and current source entries. A current entry is eligible for reuse only if the same name exists in both prior maps and the prepared protected source content from previous English equals the prepared protected source content from current English. Copy the old translated inner XML only by attempting `ProtectedContent.Restore` with the current entry's protection definition; if that validation fails, send the current text through the normal provider flow. Entries with new names or changed source text also use the provider. Old entries absent from the current version are ignored, and prior entries without a matching source/translation counterpart are not reused.

Apply reusable translations to a clone of the current XML, then translate remaining eligible entries. Extend per-file reporting with the count of reused entries, while keeping provider-translated, skipped, and review counts meaningful. Dry-run performs the same local matching and safety checks but makes no provider calls and reports how many entries would be reused versus translated. Existing output validation remains authoritative for current entry count and ordered key/ID identity; it must also verify current `name` values remain in order.

README usage must show a one-sheet three-folder command and explain pairing, changed-text behavior, missing/duplicate names, previous crypto configuration, privacy, and recovery. Tests use synthetic JSON/XML and mock providers only.
