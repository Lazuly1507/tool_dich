# Gemini AI Studio Provider Implementation Plan

> **For agentic workers:** Implement inline with TDD. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Gemini API provider that accepts a Google AI Studio API key without changing Google Cloud Translation.

**Architecture:** Add `--provider gemini` using the official Gemini `generateContent` REST API via the existing `HttpClient` patterns. Read `GEMINI_API_KEY` and optional `GEMINI_MODEL` from the process environment; send one indexed JSON request per existing sequential batch and validate its response.

**Tech Stack:** .NET 10, C#, `HttpClient`, `System.Text.Json`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-gemini-ai-studio-provider-design.md`

## Global Constraints

- The existing `google` provider remains Google Cloud Translation and keeps its current behavior.
- Send Gemini requests only to `https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent`.
- Send the API key only in the `x-goog-api-key` HTTPS header; never put it in a URL, source, or log.
- Disable automatic redirects on the Gemini `HttpClient` so the key header cannot follow a redirect to another host.
- Default the model to `gemini-3.5-flash-lite`; allow an optional `GEMINI_MODEL` override.
- Tests use fake HTTP handlers and never call Google or consume paid/free-tier quota.
- This change does not add character/token splitting for an individual long entry.

## Review Focus

- Missing/control-character API key must fail before any request is sent.
- Invalid model values must not redirect a request or expose the API key to a non-Google host.
- Gemini errors, malformed JSON, missing candidates/parts, or reordered results must fail without exposing prompt/key content.
- A response that is syntactically valid but changes item indices must be rejected.

---

### Task 1: Add and wire the Gemini provider

**Files:**
- Create: `src/UnityTextAssetTranslator/Translation/GeminiTranslationProvider.cs`
- Modify: `src/UnityTextAssetTranslator/Cli/RunOptions.cs`
- Modify: `src/UnityTextAssetTranslator/Cli/CommandLineParser.cs`
- Modify: `src/UnityTextAssetTranslator/Program.cs`
- Modify: `src/UnityTextAssetTranslator/Processing/TranslationRunner.cs`
- Modify: `src/UnityTextAssetTranslator/README.md`
- Test: `tests/UnityTextAssetTranslator.Tests/Translation/ProviderAdapterTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Cli/CommandLineParserTests.cs`
- Test: `tests/UnityTextAssetTranslator.Tests/Processing/TranslationRunnerTests.cs`

**Interfaces:**
- Consumes: `ITranslationProvider`, `TranslationProviderException.FromStatus`, and the `HttpClient` lifecycle in `Program.Main`.
- Produces: `GeminiTranslationProvider(HttpClient, string? apiKey, string? model = null)`, named `gemini`, with `GEMINI_API_KEY` as its credential environment variable and `FromEnvironment(HttpClient)`.

- [x] **Step 1: Add failing tests** for Gemini parser selection; request URL, `x-goog-api-key`, request JSON/language instructions, and ordered response parsing; missing key no-send; malformed/reordered response rejection; sanitized HTTP auth failure; and Gemini consent disclosure.
- [x] **Step 2: Run focused tests** with `dotnet test tests\UnityTextAssetTranslator.Tests\UnityTextAssetTranslator.Tests.csproj --configuration Release --filter "FullyQualifiedName~ProviderAdapterTests|FullyQualifiedName~CommandLineParserTests|FullyQualifiedName~TranslationRunnerTests"` and verify the new Gemini cases fail before implementation.
- [x] **Step 3: Implement `GeminiTranslationProvider`** with the fixed official HTTPS host, API key in `x-goog-api-key`, default model `gemini-3.5-flash-lite`, optional environment override, one structured indexed prompt per batch, strict response index/count validation, timeout, and sanitized provider errors. Construct its production `HttpClient` with automatic redirects disabled.
- [x] **Step 4: Wire `gemini` provider selection and disclosure** while preserving `google` as Google Cloud Translation; disclose the Gemini provider and that the key is sent to Google in an HTTPS header.
- [x] **Step 5: Update README** with AI Studio key setup via `$env:GEMINI_API_KEY`, optional model override, a single-sheet example, privacy/usage caveat, and distinction from `--provider google`.
- [x] **Step 6: Run focused tests, the full Release suite, and Release build**; all must pass without any real provider call.
