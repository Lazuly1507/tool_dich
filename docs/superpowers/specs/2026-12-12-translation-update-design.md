# Updating Existing Translations Design

## Intent

Update a newer English TextAsset set using the existing Vietnamese translation from an older version, so unchanged entries do not need to be translated again.

## Goals

- Pair sheets by `m_Name` and entries by exact `entry/@name`.
- Reuse an old Vietnamese entry only when its corresponding old English entry and current English entry have identical inner XML content, including text, markup, placeholders, and whitespace, and the old translation preserves the current entry's protected placeholders, markup, entities, and controls.
- Send only new or changed current entries to the configured translation provider.
- Omit entries removed from the current source, and preserve current source keys, metadata, ordering, and JSON fields.
- Keep input and reference folders read-only; write and validate output using the existing separate-output and round-trip safeguards.
- Report reused, translated, skipped, and removed entries without printing game text.
- Preserve `--dry-run`, single-sheet selection, and explicit `--all-sheets` safeguards.

## Non-goals

- Fuzzy matching, machine-assisted alignment, or carrying a translation across a changed source sentence.
- Downloading game data or reading outside the supplied input/reference folders.
- Changing how providers, glossary references, or encryption are otherwise configured.

## Approaches

- **Exact source match (chosen):** Reuse only when sheet, entry key, and full inner XML content match. Translate current entries that are new or changed. This avoids silently attaching stale text to revised dialogue.
- **Keep changed translations for review:** Reuse the old translation even when the English changed, then report a warning. This reduces provider calls but risks incorrect translations.
- **Translate everything:** Simplest behavior, but does not solve incremental updates or reduce cost.

## Design

The current input directory remains the new English source. Add an update mode accepting separate old-source and old-translated directories, plus an optional crypto-config path for those directories (defaulting to the current `--crypto-config`). The old folders are paired locally using the same `m_Name`/entry key rules; they are never sent to a provider.

For each current entry, the updater locates its old source and old translation. If the old source inner XML is exactly equal to the current source inner XML and the old translation has a matching entry, copy only the translated inner content into the current entry. Otherwise, send the current entry through the existing protected-content translation pipeline. Entries only present in the old version are counted as removed and are not written. Duplicate or malformed identities fail the update before any provider call.

The update mode uses existing sheet selection, provider, cache, consent, output-path, and validation mechanisms. Dry-run computes reuse/translation/removal counts without provider calls or output. A selected single sheet remains the safe initial workflow; multiple sheets still require `--all-sheets`. If no entries require translation, no remote request or provider consent is needed.

## Constraints and failure behavior

- Never overwrite current source files; output must be separate and disjoint from all input/reference roots.
- Current input, old English source, and old translated folders must be separate, disjoint directories to prevent accidental self-matching or using source text as a translation.
- Preserve the current file's JSON fields and entry order.
- Reject ambiguous duplicate sheet or entry names rather than guessing.
- A failed provider result or invalid output fails that sheet without publishing its output.
- Round-trip decode output and verify valid XML, entry count, and ordered keys/IDs using existing safeguards.
- Verify that current `entry/@name` values remain in order after round-trip output validation.

## Verification

Add focused synthetic tests for unchanged-entry reuse without provider calls, translation of new/changed entries only, deleted-entry omission and reporting, preservation of current order/metadata, duplicate identities, dry-run, provider failure, and source immutability. Run the existing Release test suite and CLI help after implementation.
