# Anonymize Engine Integration for the Avalonia Client

**Status:** DRAFT v1
**Date:** 2026-12-17
**Owner:** TBD (a named owner is required before approval, as in Plan A)
**Parent plan:** `2026-05-11-avalonia-replacement-plan-a.md`, section 1.5
**ADO:** Feature AB#1124 (statement redaction), Feature AB#1125 (AI prompt redaction), spikes AB#1126 and AB#1128

## 1. Decision

Keep anonymization on the device, in the Avalonia desktop client, as Plan A decided on 2026-05-13. Do not move it to a React web client.

Reasons:

- The engine is a .NET library. Its managed assemblies target `net11.0` only and there is no JavaScript or WebAssembly client today. A React web client would have to send the original to a server that runs the engine, or wait for a new browser build of the engine. The first removes the guarantee Plan A section 1.5 documents (the original never leaves the device). The second does not exist.
- Keeping React while running the engine on the device means wrapping React in a desktop shell. Plan A section 2 rejected Electron. A Tauri shell would still need the .NET engine as a bundled process, so it would add a second stack with no benefit over Avalonia.
- The Avalonia client and the engine share the .NET stack, and the engine expects the host to supply salts from an OS credential store (Windows Credential Manager, macOS Keychain). That is natural in a desktop app.
- The React SPA stays running as the rollback path during the parallel run (Plan A section 6.6). This decision does not change that.

If a web-only product is ever required, redaction would have to run on a server that sees the originals, or on a new browser build of the engine. The first is a different trust model that needs its own decision record, and it must also solve the framework gap: the API is `net10.0` and the engine is `net11.0` only.

## 2. Scope

| Surface | What is redacted | Boundary | ADO |
|---|---|---|---|
| A. Statement uploads | PDF, CSV and XLSX statement content that the redaction profile covers | On the device, before upload | AB#1124 |
| B. AI prompts | Text the user types into AI Ask, for the values the redaction policy covers | On the device, before the request | AB#1125 |

Out of scope:

- Share-with-advisor exports (Plan A, Phase 5 and later).
- Server-side re-redaction or DLP scanning. It could limit what the server stores or forwards, but the original has already reached the server by then, so it cannot enforce the device boundary. Plan A section 1.5 keeps the redaction promise client-attested. A hard device-boundary guarantee would need a different control and its own decision record.
- Masking database rows for development or test data. The engine works on documents and text, not on database tables.

## 3. What the engine provides today

These facts come from reading the engine repository (`README.md`, `docs/sdk-dotnet.md`, the `Anonymize.Extensions.AI` README and `DefaultTextExtensions.cs`). Nothing was built or run for this document.

| Topic | Fact |
|---|---|
| Target framework | Managed engine and client packages target `net11.0` only. Runtime packages carry native assets for `win-x64`, `osx-x64`, `osx-arm64` and `linux-x64`. |
| Hosting model | In-process by default through `AnonymizeEngine.Create()`. The sidecar (`Anonymize.Engine.Client`) is optional and also `net11.0`. The self-contained CLI emits NDJSON protocol v2.0 on stdout. |
| File types | PDF (with OCR), plain text, DOCX, XLSX, email, ZIP and GZIP. `.csv`, `.tsv` and `.psv` are built-in text extensions. The CLI includes the email adapter; confirm it is available to an in-process host in AB#1126. Legacy `.doc` and `.xls` are not supported. |
| Output filenames | Effective content replacements are applied to filename stems by default. Directory names and extensions are unchanged. The engine does not separately discover values that appear only in a filename. |
| Verification | Apply verifies the output after writing and fails closed. A separate `verify` command also exists. Verification covers what the engine scans. Its text scan does not detect pixel-only (raster) text in a PDF, and PII that the profile does not cover is not found. |
| Salts | Profiles hold a `saltRef`, not the salt. The host supplies `IProfileSaltProvider`. The default provider is unavailable, so a missing or locked credential fails with `E_PROFILE_SALT_UNAVAILABLE` before any output. |
| Conversations | In-process sessions issue session-scoped opaque tokens and restore only allow-listed identifiers. |
| AI middleware | `Anonymize.Extensions.AI` wraps any `IChatClient`. It is text-only in v1, uses a fail-closed allow-list and rejects tools, non-text content and non-empty `AdditionalProperties` by default. |
| Local AI | Optional detection through a caller-provided local Ollama server for documents. The in-process text engine used for prompts rejects it (`E_TEXT_LOCAL_AI_UNSUPPORTED`). |
| Distribution | Packages are on private GitHub Packages and need a `read:packages` token. The README says the `develop` source is not ready for production distribution, and the `engine-v0.4.0` tag predates the .NET 11 engine. |
| License | The `LICENSE` file is the proprietary Anonymize Engine Commercial License. Use requires a separate written commercial license, redistribution needs express permission, and the license states that the software does not guarantee all personal data is found or removed. The README license badge still says Apache 2.0, which contradicts the license text. |
| Diagnostics | Treat every diagnostic as potentially sensitive unless its contract says otherwise. |

## 4. Drift from Plan A

Plan A section 1.5 records the engine as it was planned on 2026-05-13. The engine has moved since.

| Topic | Plan A assumes | Engine today | Consequence |
|---|---|---|---|
| Target framework | `net8.0` and `net10.0` | `net11.0` only | The client is `net10.0` today (`Client.App`, `Client.Core`). It cannot reference the engine without a change. |
| License | Apache-2.0 (relicensed from AGPL-3.0), "all bundled dependencies are permissive" | Proprietary commercial license that restricts redistribution | Shipping the engine inside the RAJ Financial client is redistribution. A written commercial license that covers it is needed before Phase 4b ships. Plan A section 13 items 13 and 18 and the client-license statement need updating. |
| Architecture | Python PyInstaller sidecar | .NET engine, in-process by default | The typed `IAnonymizeEngine` API is richer, but the process-isolation story changes. |
| Feed | nuget.org, public | Private GitHub Packages | Local builds and CI need a read-only token that is never committed. |
| Release | `v1.0.0` pending | `develop` marked not production-ready | Phase 4b stays gated on a usable, versioned release. |
| Installer size | About 50 MB per RID | Runtime packages carry OCR and PDF natives and the sidecar | Re-measure per RID. |
| Salts | Not covered | Host-supplied `IProfileSaltProvider` | New client work (AB#1130). |

AB#1126 decides these and updates Plan A.

### Options for the framework gap

| Option | Benefit | Cost |
|---|---|---|
| 1. Move `Client.App` and `Client.Core` to `net11.0` and use the in-process engine | Typed API, no extra process, simplest code | Client moves ahead of the API and `Shared`. Confirm Avalonia and every client dependency support `net11.0`. `Shared` targets `net9.0;net10.0`, which a `net11.0` project can reference. |
| 2. Keep the client on `net10.0` and run the self-contained CLI, reading its NDJSON events directly | No framework coupling, process isolation | We own the protocol client, cancellation and version negotiation that `Anonymize.Engine.Client` would otherwise provide. |
| 3. Wait for a `net10.0`-compatible engine | No client change | Blocks Phase 4b on an engine change that is not planned. |

Option 1 or 2 should be chosen by the spike in AB#1126 with a working proof on `win-x64`. The recommendation here is to prefer option 1 if Avalonia supports `net11.0`, because the typed API removes the most client code, and to fall back to option 2 otherwise. The engine documents conversation sessions (used for AI prompts, Surface B) as an in-process API, so option 2 would cover documents only and would need a separate answer for prompts.

## 5. Surface A: statement uploads (AB#1124)

Flow on the device:

1. The user picks a statement file on an Assets screen.
2. `IStatementRedactionService` (in `Client.Core`) runs the engine with the user's redaction profile. Use the strict OCR policies (the CLI flags are `--ocr always`, `--ocr-empty-page error` and `--ocr-image-content error`; use the SDK equivalents) so a page that was not scanned is an error, not a silent pass.
3. Engine events drive a progress view model. Cancellation is honored.
4. The engine verifies the redacted output. Treat any warning about unscanned or skipped content as a failure.
5. Only if verification succeeds with no warnings, the client uploads the redacted artifact with the `Statement-Redacted: true` header (AB#1127).
6. The client deletes the temporary redacted file and never keeps the original.

Upload under a generated, non-identifying filename, for example a random identifier plus the original extension. The engine rewrites a filename stem only for values the profile already knows, and it does not discover values that appear only in the filename. Neither the original name nor the engine's output name is safe to send on its own.

### Limits of detection

- The engine's text scan and verification do not detect pixel-only (raster) text in a PDF. Scanned pages rely on OCR, and OCR can miss text.
- A profile only covers the values and patterns it contains. PII the profile does not describe is not removed, and verification cannot find it.
- The engine license says the software does not guarantee that all personal data is found or removed. Product copy must not promise complete removal.

### Failure behavior

| Failure | Behavior |
|---|---|
| Engine or runtime missing for this RID | Show a localized message, offer manual asset entry, upload nothing. |
| Engine crash or non-zero exit mid-run | Cancel, show an error, upload nothing. |
| Verification fails, the engine refuses a part of the file, or it warns that content was not scanned | Upload nothing and say why in plain language. |
| User cancels | Stop the engine, delete partial output, upload nothing. |
| Salt unavailable (`E_PROFILE_SALT_UNAVAILABLE`) | Prompt the user to unlock or recreate the credential, upload nothing. |

The rule for every row: never fall back to uploading the original.

### Trust boundary

The redaction promise is client-attested. A modified or buggy client can still upload an unredacted file. The server validates structure (extension allow-list, magic-byte check, size cap) and records the `Statement-Redacted` flag for audit, as Plan A section 1.5 states. Server-side re-redaction would limit what the server stores or forwards, but the original would already have reached the server, so it cannot enforce the device boundary. If a requirement needs a hard guarantee that originals never leave the device, it needs a different control (for example a controlled client with attestation) and its own decision record.

### Open product question

Detection is not perfect, and the engine's own guidance is to review output before sharing. Decide whether the client shows the redacted result and asks the user to confirm before upload. The limits listed above make this step more important, not less.

## 6. Surface B: AI prompts (AB#1125)

Today `AiAskService` sends a fixed system prompt and the user's question to the provider resolved by `IChatClientFactory`, using a plain `ChatOptions` with no tools. The user's typed text is the only user-supplied content in that request. The factory installs tool-invocation middleware when an `IAiToolRegistry` has registered tools, but tool results only reach the conversation if a caller also populates `ChatOptions.Tools`, which `AiAskService` does not do today. AB#648 is expected to change that, and it matters below.

### Options

| Option | Behavior | Assessment |
|---|---|---|
| A. Client-side tokenize and restore | The client replaces the PII that its policy covers in the question with session-scoped tokens, sends tokens to the API, and restores them in the reply. | Preferred. Needs no .NET 11 on the Functions host and keeps the covered originals on the device. Needs the in-process engine in the client, so it depends on framework option 1 in section 4. Text the policy does not cover is sent unchanged. |
| B. Server-side `IChatClient` middleware | `Anonymize.Extensions.AI` wraps the client in the API. | Blocked by the framework gap (API is `net10.0`) unless the API moves or a `net11.0` worker is added. The server sees the original. |
| C. No redaction | Rely on the field-dropping `AiDataSanitizer` in `09-ai-insights.md`. | Rejected. It cannot scrub names or account numbers inside free text. |

Tokenization replaces only what the policy covers: literal pairs or a configuration profile. The engine documents that "anonymized with your profile" does not mean free of personal information: an unconfigured name passes through unchanged. The client must provision the policy (for example from the user's own known names, account numbers and addresses), show a preview, and let the user review it before sending. The feature must not promise that all PII is removed. Optional local-model detection is not available for prompt sessions (`E_TEXT_LOCAL_AI_UNSUPPORTED`), so treat it as separate future work.

### Coverage gap

Client-side redaction only covers text the client sends. If the server adds context or tool results to a prompt (the AI Tool Calling Host, AB#648), that content reaches the provider without passing through the client. Decide in AB#1128 whether the server must also redact that content, and with what.

### Other constraints to settle in AB#1128

- Citation validation (AB#649) runs on the server against the model's reply, and the system prompt asks the model to echo the question. Confirm both tolerate placeholders.
- `Anonymize.Extensions.AI` is text-only in v1, so tool calling cannot go through it as is.
- The reverse map lives in client memory for the session and is never written unencrypted.
- Restoring tokens that are split across streamed chunks.

## 7. Security and privacy requirements

These apply to both surfaces.

- Fail closed. Any redaction, verification or salt error blocks the send.
- No PII in diagnostics. Original paths, original bytes, raw findings and full engine event payloads never reach logs, telemetry, exception messages or crash reports. Plan A section 8.10 scrub rules apply.
- Salts come from the OS credential store through `IProfileSaltProvider`. They never appear in profile files, command-line arguments, environment variables or logs.
- Reverse maps and the salt are sensitive data. Do not persist them unencrypted.
- Delete temporary files after upload or cancellation.
- The API validates the structural and input rules the client validates (extension allow-list, magic bytes, size, schema, field limits). The client check is a usability aid, not the control. The API cannot verify that redaction happened; see Trust boundary in section 5.
- Accessibility to WCAG 2.2 AA: keyboard operation, screen-reader announcements for progress and errors, and visible focus.
- Localization: all new messages go through the resource files.
- Fictional data only in tests, spikes and examples.

## 8. Work items

| ID | Type | Title |
|---|---|---|
| AB#1124 | Feature (Epic AB#309) | Statement redaction with Anonymize engine (Avalonia Phase 4b) |
| AB#1126 | Task | Spike: reconcile engine contract with Plan A |
| AB#1129 | Task | Client: statement redaction service (fail-closed) |
| AB#1130 | Task | Client: OS credential-store salt provider |
| AB#1127 | Task (Feature AB#670) | API: `Statement-Redacted` header contract |
| AB#1125 | Feature (Epic AB#393) | Client-side PII redaction for AI prompts |
| AB#1128 | Task | Spike: AI prompt redaction boundary and AI Ask contract impact |

Sequencing: AB#1126 first, because it decides how the client consumes the engine. AB#1129 and AB#1130 follow it. AB#1129 also needs the Assets CRUD API (AB#672). AB#1128 can run in parallel with AB#1126.

## 9. Risks and open questions

| Risk or question | Mitigation or owner |
|---|---|
| Engine is not production-ready, is on a private feed and is under a proprietary license | Gate Phase 4b on a tagged release and a written commercial license that covers shipping it in the client. Keep Phase 4a independent, as Plan A already does. |
| Avalonia or a client dependency does not support `net11.0` | AB#1126 proves it, with option 2 as the fallback for documents (prompts need a separate answer). |
| Detection misses PII, including text inside scanned images | Evaluate on a fictional corpus that mimics real statements. Use strict OCR policies. Decide on the confirm-before-upload step. |
| Client-attested guarantee is not enforceable | Documented in Plan A. Server-side re-redaction would not enforce the device boundary; a stronger guarantee needs a different control. |
| Tool calling bypasses client redaction | AB#1128 decides the server-side policy before AB#648 ships tools that read user data. |
| Optional local AI (Ollama) overlaps with the AI Ask local model | One local-model story for the client. Phase 4b can use deterministic rules only, and prompt sessions cannot use local AI today. |
