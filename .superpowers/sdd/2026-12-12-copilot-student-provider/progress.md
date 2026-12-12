# SDD ledger — plan: docs/superpowers/plans/2026-12-12-copilot-student-provider.md

## Setup
- Workspace remains isolated under `unity-textasset-translator`; the parent and project have no Git repository, so no worktree/commit range or task-start/task-done script can be used.
- Design: `docs/superpowers/specs/2026-12-12-copilot-student-provider-design.md`; plan: `docs/superpowers/plans/2026-12-12-copilot-student-provider.md`.
- Pre-flight: one task consumes the existing `ITranslationProvider` contract and produces the CLI-selectable Copilot provider; no cross-task interfaces.
- Ruling: use direct non-interactive Copilot CLI instead of SDK — Student plans include the first-party CLI, while plan documentation says Student excludes third-party agents; direct invocation also avoids an additional package/runtime dependency. Cost if wrong: per-batch process startup adds latency, but it does not increase provider call parallelism.

## Tasks
- Task 1: complete (no commits; Release tests 87/87 passed; Release build 0 warnings, 0 errors).
- Task 1: RED verified — targeted build failed because `ICopilotPromptExecutor` was not yet implemented.
- Task 1: targeted suite GREEN — `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter 'FullyQualifiedName~CopilotTranslationProviderTests|FullyQualifiedName~CopilotProviderDisclosure|FullyQualifiedName~Parse_AcceptsCopilot|FullyQualifiedName~Translate_WaitsForEachBatch'` → 8/8 passed.
- Task 1: existing and new consent disclosure tests GREEN — targeted runner tests 2/2 passed.
- Task 1: cancellation sequencing tests GREEN — focused provider/coordinator suite 11/11 passed.
- Task 1: indexed response validation RED→GREEN — reordered/malformed/missing/empty output tests run; provider tests 8/8 passed.
- Task 1: final full Release test suite `dotnet test UnityTextAssetTranslator.slnx --configuration Release` → 87/87 passed.
- Task 1: Release build `dotnet build UnityTextAssetTranslator.slnx --configuration Release --no-restore` → 0 warnings, 0 errors.
- Task 1: safe CLI argument smoke `copilot --silent --no-ask-user --no-custom-instructions --disable-builtin-mcps --disable-client-telemetry --no-auto-update --model auto --available-tools --version` → Copilot CLI 1.0.125, exit 0; no prompt/inference was sent.

## Decisions
- Preserve the existing maximum of 20 entries per batch and the coordinator's one-second sequential pacing; no provider call retry is enabled for CLI failures, avoiding accidental duplicate credit usage.
- Run each prompt in a separate process, pipe JSON over stdin, explicitly select `--model auto`, and do not grant CLI tools, paths, or URLs.
- Final review finding: Copilot CLI session records were not covered by the original disclosure; telemetry-off does not disable session syncing or local session history.
- Ruling: retain Copilot CLI's built-in local history rather than attempting unsupported file/database cleanup; pass `--sync-session=off` and disclose that local prompt/response history persists and is not automatically deleted. Cost if wrong: local copies remain under COPILOT_HOME until the user removes them.
- Regression test `CopilotProviderDisclosureNamesCliAuthenticationWithoutClaimingAnApiKey` was extended to assert local persistence, disabled sync, and no automatic deletion; it failed first on the missing disclosure.
- Final privacy fix: add `--sync-session=off` to each Copilot process; disclose local prompt/response session retention in the consent text and README; update the design/plan to distinguish no shared conversation context from local history persistence.
- Verification: focused disclosure regression → 1/1 passed; Copilot CLI 1.0.125 accepted the sync-off argument with `--version` and no inference prompt; full Release tests → 87/87 passed; Release build → 0 warnings, 0 errors.
- Capacity verification: official plan docs list Copilot Student as having an AI-credit allowance but do not publish its amount; credits depend on model and input/output tokens, and Student uses auto model selection only. Current coordinator batches by at most 20 entries, not characters, and does not split a single long entry; a 667,772-character payload therefore has no guaranteed fit or cost without a character-aware splitter and account usage check.
