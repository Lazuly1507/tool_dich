# Gemini AI Studio Provider Design

## Intent

Add a distinct Gemini API provider so a key created in Google AI Studio can be used to translate authorized Unity TextAsset content. The existing `google` provider remains Google Cloud Translation and keeps its current behavior.

## Goals

- Add `--provider gemini`, authenticated with `GEMINI_API_KEY` from the process environment.
- Call Google's official Gemini `generateContent` REST API over HTTPS, sending the key in `x-goog-api-key`.
- Disable automatic HTTP redirects for Gemini requests so the credential header cannot be forwarded to a redirected host.
- Use `GEMINI_MODEL` when configured; otherwise default to `gemini-3.5-flash-lite`, Google's currently documented efficient model for high-throughput tasks.
- Send the coordinator's existing batches sequentially; do not make real provider calls from tests.
- Parse a structured indexed response, reject malformed or reordered translations, and sanitize errors so prompts and keys are not logged.
- Disclose that entry text is sent to Google Gemini and that the API key is sent in an HTTPS header before remote consent.
- Document that Gemini API usage, free-tier availability, quotas, and pricing depend on the Google AI Studio project/account.

## Non-goals

- Replace or change the existing Google Cloud Translation provider.
- Add SDK dependencies, automatic model discovery, parallel requests, or live translation tests.
- Add character/token-based splitting of long individual entries; this change only adds a Gemini provider to the existing batch coordinator.

## Approaches

1. Use Google's official Gemini SDK. It provides typed request/response helpers but adds a dependency and is unnecessary for the existing small HTTP provider pattern.
2. Call the official Gemini REST endpoint directly using `HttpClient`, as the existing Google Cloud Translation and DeepL providers do. This is selected to reuse existing dependency-free patterns and keep endpoint, authentication, and sanitized error handling explicit.

## Design

Implement `GeminiTranslationProvider` behind `ITranslationProvider`. `Program` creates it with the existing `HttpClient` lifecycle and disables automatic redirects; command-line parsing recognizes `gemini` without changing the existing `google` behavior. Read the API key and optional model from environment variables, use only the fixed official `generativelanguage.googleapis.com` host, and place the key in `x-goog-api-key`, never in the URL or logs. Default to `gemini-3.5-flash-lite`, with an optional model override validated as a safe path segment. Send each batch as one `generateContent` request with a concise instruction and indexed JSON payload; require an exact indexed JSON response and let existing coordinator/XML validation preserve order and protected content. Use the existing remote consent gate, with provider-specific disclosure identifying Google Gemini and the header credential.

Unit tests use fake HTTP handlers to inspect request shape and authentication placement, cover valid and malformed responses, missing credentials, and sanitized authentication failures. No paid/live API request is part of verification.
