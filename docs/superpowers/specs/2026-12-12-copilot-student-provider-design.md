# Copilot Student Translation Provider Design

## Intent

Add a local Copilot CLI-backed translation provider to the Unity TextAsset translator. It should work through the first-party Copilot CLI available to a verified Copilot Student account, keep the current single-sheet-first safety model, and send translation batches sequentially without sharing conversation context between batches.

## Goals

- Integrate through the existing `ITranslationProvider` contract and the installed `copilot` CLI in non-interactive prompt mode.
- Start one CLI process per batch and await its completion before sending the next batch. Each process is an isolated prompt with no carried conversation history.
- Keep cache behavior, protected-content validation, remote-data disclosure, and explicit multi-sheet confirmation.
- Use automatic model selection; do not assume the Student plan permits choosing a model.
- Keep the existing practical limit of 20 entries per batch, not token-minimal micro-batches. Return exactly one indexed translation per input in order.
- Keep Copilot CLI calls out of tests; tests use a fake prompt executor.

## Non-goals

- Guarantee a specific number of credits or promise translations are free. Actual credit use varies with input/output tokens and Copilot model selection.
- Read or estimate account credit balance, change account billing settings, or select a specific model.
- Parallelize requests, call third-party translation services, or bypass the CLI's consent flow.

## Approaches

1. Spawn `copilot -p` for each batch. This avoids an SDK dependency but repeatedly starts a process and relies on parsing CLI text/JSON output.
2. Use the official Copilot SDK .NET client. It avoids shell-output parsing and can reuse a runtime, but it adds a package/runtime dependency and is a less direct fit for a Student plan that excludes third-party agents.

The direct CLI invocation is selected: it uses the supported first-party CLI route, avoids a new dependency and shared conversation context, and is simpler to audit. Per-run cloud syncing is disabled, but local CLI session history remains. Process startup overhead is acceptable; credit use is driven by actual model/token usage and will not be promised or estimated as a fixed amount.

## Design

Add `copilot` as a provider choice. Each `TranslateBatchAsync` call launches `copilot` in non-interactive prompt mode, supplies a concise instruction plus a structured JSON payload containing only protected entry strings and their numeric positions, awaits the process, validates response shape/count/index order, and then disposes it. Pass `--model auto` so Copilot selects an available model within Student plan rules. Disable custom instructions and built-in MCPs for the process; make no tool, path, or URL grants. Existing XML protection validates placeholders and markup after the provider returns. Prompt-executor injection allows unit tests to avoid running Copilot or consuming credits.

The CLI must disclose that selected protected entry text and language codes are sent to GitHub Copilot before the first request. It must also disclose that account syncing is disabled for these runs while local session history persists. Pass `--sync-session=off` for each CLI process. Use the CLI's existing interactive confirmation or `--confirm-remote`. Authentication is delegated to the user's Copilot CLI login; do not accept or log tokens.

## Acceptance

- The normal one-sheet trial can use `--provider copilot`; the all-sheets path still requires `--all-sheets`.
- Batch calls are awaited and never overlap. Cache hits do not invoke the provider.
- Each batch has a new non-interactive CLI process; it completes before the next process is started.
- Malformed, incomplete, reordered, or empty structured results fail explicitly and are not cached or written.
- Unit tests use only a deterministic fake and assert sequential calls, batch ordering, prompt payload, and sanitized failures.
- README documents Student auto-model limits, variable credit use, cache, sequential behavior, and disclosure.
