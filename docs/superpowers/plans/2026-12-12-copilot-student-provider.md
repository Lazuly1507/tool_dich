# Copilot Student Provider Implementation Plan

> **For agentic workers:** Implement inline with TDD. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Copilot CLI-backed translation provider that can be used sequentially with a Copilot Student account.

**Architecture:** Add a provider behind the existing `ITranslationProvider` that runs the installed Copilot CLI once per batch in non-interactive prompt mode. Each process receives only that batch, exits before the next starts, explicitly uses model auto, and grants no tools, custom instructions, or built-in MCPs. Keep the existing 20-item maximum, translation cache, output checks, and explicit remote-consent gate.

**Tech Stack:** .NET 10, C#, Copilot CLI, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-copilot-student-provider-design.md`

## Global Constraints

- Each `TranslateBatchAsync` call launches a fresh CLI process and completes before the next batch starts.
- Never parallelize translation batches.
- Pass `--model auto`; the Student plan uses auto model selection only.
- The translator must not log prompts, translated text, credentials, or session secrets; disclose that Copilot CLI stores its own local session history.
- Pass `--sync-session=off` for each Copilot process; do not claim this removes locally stored session history.
- Tests use a fake process executor and never launch Copilot or consume credits.
- Remote sending retains the existing disclosure and confirmation requirements.

## Review Focus

- Copilot CLI startup/authentication failure must produce a sanitized CLI failure without leaking prompt content.
- Invalid JSON, missing results, empty results, or wrong result count must fail without cache/output publication.
- Cancellation during a request must stop the run and must not start another batch.
- Consecutive requests must not share conversation history or overlap.
- Student usage/credits vary; documentation must not promise a fixed credit cost or selectable model.

---

### Task 1: Add a sequential Copilot provider

**Files:**
- Modify: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Modify: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Modify: `src/UnityTextAssetTranslator/Program.cs`
- Modify: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Create: `src/UnityTextAssetTranslator/Translation/CopilotTranslationProvider.cs`
- Create: `src/UnityTextAssetTranslator/Translation/CopilotCliPromptExecutor.cs`
- Create: `src/UnityTextAssetTranslator/Translation/ICopilotPromptExecutor.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Translation/CopilotTranslationProviderTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`
- Modify: `README.md`

**Interfaces:**
- Consumes: `ITranslationProvider.TranslateBatchAsync(texts, sourceLanguage, targetLanguage, cancellationToken)`.
- Produces: `CopilotTranslationProvider` named `copilot`, constructed with `ICopilotPromptExecutor`; executor accepts one prompt and cancellation token and returns one response string.
- The production CLI executor starts `copilot` with stdin/stdout redirected for each prompt; it disables custom instructions and built-in MCPs, does not grant tools/paths/URLs, waits for exit, and returns only the response.
- A selected remote provider gets no request until `TranslationRunner` has completed its existing disclosure and confirmation flow.

- [ ] **Step 1: Add failing tests** for `--provider copilot`, indexed JSON request/response conversion, malformed/wrong-count/reordered response rejection, runner disclosure without an API-key claim, and the runner/coordinator awaiting one batch before starting the next.
- [ ] **Step 2: Run the targeted tests** and verify they fail because the provider/parser/disclosure support is absent.
- [ ] **Step 3: Implement the CLI executor and provider** using one process per request; pipe a concise prompt and indexed JSON payload over stdin, pass `--model auto`, disable custom instructions and built-in MCPs, grant no tools/paths/URLs, and sanitize failures. Keep provider batches subject to the existing coordinator's 20-item cap and sequential `await`.
- [ ] **Step 4: Wire provider selection** through `Program.Main`; update provider-name validation and the disclosure so Copilot identifies the signed-in CLI and does not claim an API key is sent.
- [ ] **Step 5: Update README** with setup, authentication prerequisite, sequential behavior, Student auto-model/variable-credit caveat, and remote-data disclosure.
- [ ] **Step 6: Run targeted tests, full Release tests, and Release build**; all must pass, with no external Copilot calls.
