# Anonymize Engine Integration for the Avalonia Client

**Status:** DRAFT v2.1
**Date:** 2026-12-17 (v2 revised the same day after review; v2.1 records the owner's license decision)
**Owner:** TBD (a named owner is required before approval, as in Plan A)
**Parent plan:** [Plan A, Avalonia desktop client](2026-05-11-avalonia-replacement-plan-a.md), section 1.5
**ADO:** Feature AB#1124 (statement redaction), Feature AB#1125 (AI prompt redaction), spikes AB#1126 and AB#1128, tasks AB#1127, AB#1129 and AB#1130
**Engine source read:** `jamesconsultingllc/anonymize` `origin/develop` at commit `e742ecc7` (2026-12-17). Re-check these facts before acting on them; the engine changes often.

## 1. Decision

Keep anonymization on the device, in the Avalonia desktop client, as Plan A decided on 2026-05-13. Do not move it to a React web client.

Reasons:

- The engine is a .NET library. Its managed assemblies target `net11.0` only and there is no JavaScript or WebAssembly client today. A React web client would have to send the original to a server that runs the engine, or wait for a new browser build of the engine. The first removes the guarantee Plan A section 1.5 documents (the original never leaves the device). The second does not exist.
- Keeping React while running the engine on the device means wrapping React in a desktop shell. Plan A section 2 rejected Electron. A Tauri shell would still need the .NET engine as a bundled process, so it would add a second stack with no benefit over Avalonia.
- The Avalonia client and the engine share the .NET stack, and the engine expects the host to supply salts from an OS credential store (Windows Credential Manager, macOS Keychain). That is natural in a desktop app.
- The React SPA stays running as the rollback path during the parallel run (Plan A section 6.6). This decision does not change that.

If a web-only product is ever required, redaction would have to run on a server that sees the originals, or on a new browser build of the engine. The first is a different trust model that needs its own decision record. It must also solve the framework gap (the API is `net10.0` and the engine is `net11.0` only). The engine license is not an obstacle: see the owner decision in section 3.

## 2. Scope

| Surface | What is redacted | Boundary | ADO |
|---|---|---|---|
| A. Statement uploads | PDF, CSV and XLSX statement content that the redaction profile covers | On the device, before upload | AB#1124 |
| B. AI prompts | Text the user types into AI Ask, for the values the redaction policy covers | On the device, before the request | AB#1125 |
| C. AI Ask attachments | Images and PDFs sent to `POST /api/ai/ask/multimodal` | Not redacted today; see section 6 | AB#1125 |

Surface C exists on the server today: `AiAskMultimodalFunction` (`src/Api/Functions/Ai/AiAskMultimodalFunction.cs`) accepts `image/png`, `image/jpeg`, `image/gif`, `image/webp` and `application/pdf` attachments and sends them to the vision deployment unredacted. No client in this repository calls it yet. Until AB#1128 decides otherwise, the rule is: a client must not attach a statement or any user document to that endpoint unless it is the verified output of the Surface A pipeline. The engine has no standalone image format, so image attachments cannot be redacted and must not carry statements.

Out of scope:

- Share-with-advisor exports (Plan A, Phase 5 and later).
- Server-side re-redaction or DLP scanning. It could limit what the server stores or forwards, but the original has already reached the server by then, so it cannot enforce the device boundary. Plan A section 1.5 keeps the redaction promise client-attested. A hard device-boundary guarantee would need a different control and its own decision record.
- Masking database rows for development or test data. The engine works on documents and text, not on database tables.

## 3. What the engine provides today

These facts come from reading the engine repository at the commit named in the header (`README.md`, `LICENSE`, `docs/sdk-dotnet.md`, the `Anonymize.Extensions.AI` README and `DefaultTextExtensions.cs`). Nothing was built or run for this document.

| Topic | Fact |
|---|---|
| Target framework | Managed engine and client packages target `net11.0` only. Runtime packages carry native OCR and PDF assets for `win-x64`, `osx-x64`, `osx-arm64` and `linux-x64`. |
| Hosting model | In-process by default through `AnonymizeEngine.Create()`. The sidecar adapter (`Anonymize.Engine.Client`, `SidecarAnonymizeEngine.Auto()`) is optional and also `net11.0`. The self-contained CLI emits NDJSON protocol v2.0 on stdout; the version is negotiated with `--ui-json-version`. |
| File types | PDF (with OCR); plain text and markup through the built-in text extensions; DOCX; XLSX; RTF; JSON and JSON Lines; CSV, TSV and PSV; email; ZIP and GZIP. CSV, TSV and PSV are a structured delimited-record format, not built-in text extensions (engine issue #215): `apply` and `verify` work, `rehydrate` does not, and a file that is not UTF-8 (or UTF-16/32 with a byte order mark) is refused with `E_FORMAT_MISMATCH` unless its code page is declared (`--delimited-encoding`). Email needs the optional `Anonymize.Engine.Formats.Email` package in an in-process host. There is no standalone image format, and legacy `.doc` and `.xls` are not supported. |
| Output filenames | Effective content replacements are applied to filename stems by default. Directory names and extensions are unchanged. The engine does not separately discover values that appear only in a filename. |
| Verification | Apply verifies the output after writing and fails closed. A separate `verify` command also exists. Verification covers what the engine scans. Its text scan does not detect pixel-only (raster) text in a PDF, and PII that the profile does not cover is not found. |
| Salts | Profiles hold a `saltRef`, not the salt. The host supplies `IProfileSaltProvider`. The default provider is unavailable, so a missing or locked credential fails with `E_PROFILE_SALT_UNAVAILABLE` before any output. |
| Conversations | In-process sessions issue session-scoped opaque tokens and restore only allow-listed identifiers. |
| AI middleware | `Anonymize.Extensions.AI` wraps any `IChatClient`. It is text-only in v1, uses a fail-closed allow-list and rejects tools, non-text content and non-empty `AdditionalProperties` by default. It is not published without separate approval, so it is not available to consume today. |
| Local AI | Optional detection through a caller-provided local Ollama server for documents. The in-process text engine used for prompts rejects it (`E_TEXT_LOCAL_AI_UNSUPPORTED`). |
| Distribution | Stable releases from verified merges to `main` go to a private BaGetter feed on the James Consulting LAN, served over plain HTTP, so NuGet needs `allowInsecureConnections` for that source. Dev previews are published only from a manual `develop` build. The `JamesConsulting.Facets` dependency still comes from the private Azure Artifacts `anonymize` feed, which needs a credential. See "Configure the package feeds" in the engine's `docs/sdk-dotnet.md` for the exact sources. The README says the `develop` source is not ready for production distribution, and the `engine-v0.4.0` tag predates the .NET 11 engine. |
| License | The `LICENSE` file is the proprietary Anonymize Engine Commercial License, adopted on 2026-11-28 (engine commit `b266233a`). Use requires a separate written commercial license. Section 4(a) forbids redistribution and section 4(b) forbids hosted or software-as-a-service use unless the commercial license expressly allows them. Section 8 states that the software does not guarantee all personal data is found or removed. The README license badge still says Apache 2.0, which contradicts the license text. **Owner decision (2026-12-17):** the engine's owner, who also owns RAJ Financial, will change the license so RAJ Financial can use the engine wherever it needs to, in the client and on the server. The license is therefore not a constraint for this plan. |
| Diagnostics | Treat every diagnostic as potentially sensitive unless its contract says otherwise. |

## 4. Drift from Plan A

Plan A section 1.5 records the engine as it was planned on 2026-05-13. The engine has moved since.

| Topic | Plan A assumes | Engine today | Consequence |
|---|---|---|---|
| Target framework | `net8.0` and `net10.0` | `net11.0` only | The client is `net10.0` today (`Client.App`, `Client.Core`). It cannot reference the engine without a change. |
| License | Apache-2.0 (relicensed from AGPL-3.0), "all bundled dependencies are permissive" | Proprietary commercial license since 2026-11-28 that restricts redistribution and hosted use | Not a constraint: the owner will change the engine license to allow RAJ Financial use in the client and on the server (section 3). Housekeeping only: land that change in the engine repository before the first release that ships the engine. Plan A sections 4.2 and 13 (items 13 and 18) are updated to match. |
| Architecture | Python PyInstaller sidecar | .NET engine, in-process by default | The typed `IAnonymizeEngine` API is richer, but the process-isolation story changes (see below). |
| Wire protocol | NDJSON protocol v1 (`engine-protocol-v1.schema.json`), `GetProtocolVersionAsync` | NDJSON protocol v2.0, negotiated with `--ui-json-version`; in-process hosts use the event model directly | Plan A's protocol-negotiation question (section 1.5 open question 1) must be re-answered for the chosen hosting model. |
| Feed | nuget.org, public | Private LAN BaGetter feed over plain HTTP, plus Azure Artifacts for `JamesConsulting.Facets` | Restore needs network access to the LAN feed. GitHub-hosted runners cannot reach it, so CI needs a self-hosted runner on that network or a mirrored feed. The Azure Artifacts credential is a CI secret and is never committed. Plain HTTP gives no transport integrity, so the committed `packages.lock.json` hashes are the integrity control. |
| Release | `v1.0.0` pending | `develop` marked not production-ready | Phase 4b stays gated on a usable, versioned release. |
| Installer size | About 50 MB per RID | Runtime packages carry OCR and PDF natives, and the sidecar if used | Re-measure per RID. |
| Salts | Not covered | Host-supplied `IProfileSaltProvider` | New client work (AB#1130). |

AB#1126 decides these and updates Plan A.

### Options for the framework gap

| Option | Benefit | Cost |
|---|---|---|
| 1. Move `Client.App` and `Client.Core` to `net11.0` and use the in-process engine | Typed API, no extra process, simplest code | Client moves ahead of the API and `Shared`. Confirm Avalonia and every client dependency support `net11.0`. `Shared` targets `net9.0;net10.0`, which a `net11.0` project can reference. No process isolation (see below). |
| 2. Keep the client on `net10.0` and run the self-contained CLI, reading its NDJSON events directly | No framework coupling; parsing runs in a separate process (memory and crash separation, not a sandbox) | We own the protocol client, cancellation and version negotiation that `Anonymize.Engine.Client` would otherwise provide. Covers documents only (see below). |
| 3. Hybrid: client on `net11.0`, in-process text engine for prompts, CLI or sidecar process for documents | Moves untrusted file parsing out of the client process, keeps the typed in-process API for prompts | Two integration paths to build, test and version. |
| 4. Wait for a `net10.0`-compatible engine | No client change | Blocks Phase 4b on an engine change that is not planned. |

Decision criteria for AB#1126, with a working proof on `win-x64`:

- **Process isolation.** Statements are untrusted input, and the engine parses them with native PDF and OCR libraries. In process (option 1), those parsers share the client's address space with the MSAL token cache, the profile salts and the prompt reverse maps, and a native crash takes down the client. A separate process (options 2 and 3) separates memory and lets the client report a crash instead of dying, but it is not a sandbox. The child runs as the same user, so an exploited parser could still read anything that user can read, and the sidecar client deliberately passes the profile salt to the child on stdin (`ProfileSaltTransport`). Containing a parser exploit would need OS-level confinement of the child, for example a Windows AppContainer, the macOS App Sandbox, or a Linux namespace or seccomp sandbox. AB#1126 decides whether to require it.
- **Prompt support.** The engine documents conversation sessions (used for Surface B) as an in-process API, so option 2 alone would need a separate answer for prompts.
- **Code size.** The typed in-process API removes the most client code.
- **Support window.** .NET 11 is a Standard Term Support release and .NET 10 is Long Term Support. Under the current .NET support policy both reach end of support in November 2028, so moving the client to `net11.0` does not shorten its support window, but the client must move to .NET 12 or later before then.

The recommendation is option 3 if Avalonia supports `net11.0`, because it moves document parsing out of the client process and keeps the in-process API for prompts. Option 2 is the fallback if the client cannot move to `net11.0`. Option 1 is acceptable only if AB#1126 records why in-process parsing of untrusted statements is an acceptable risk.

## 5. Surface A: statement uploads (AB#1124)

Flow on the device:

1. The user picks a statement file on an Assets screen.
2. `IStatementRedactionService` (in `Client.Core`) runs the engine with the user's redaction profile. Use the strict OCR policies (the CLI flags are `--ocr always`, `--ocr-empty-page error` and `--ocr-image-content error`; use the SDK equivalents) so a page that was not scanned is an error, not a silent pass.
3. Engine events drive a progress view model. Cancellation is honored.
4. The engine verifies the redacted output. Treat any warning about unscanned or skipped content as a failure.
5. Only if verification succeeds with no warnings, the client uploads the redacted artifact with the `Statement-Redacted: true` header (AB#1127). Read success from the per-file events (a `FileCompleteEvent` with no `FileErrorEvent`, `VerifyErrorEvent` or `FileSkippedEvent`), not from reaching the end of the stream: the engine emits `RunCompleteEvent` as the last event of every run, including a failed one.
6. The client deletes the temporary redacted file and never keeps the original.

Upload under a generated, non-identifying filename, for example a random identifier plus the original extension. The engine rewrites a filename stem only for values the profile already knows, and it does not discover values that appear only in the filename. Neither the original name nor the engine's output name is safe to send on its own.

CSV statements exported from banks are often in a Windows code page, not UTF-8. The engine never guesses an encoding and refuses such a file (`E_FORMAT_MISMATCH`). The client must either let the user declare the encoding or show a localized refusal; it must not re-encode the file silently.

### Temporary files and profiles

- Use two separate app-private, per-user directories that only the current user can read (for example under the user's local application data folder), never the system temp folder or the original's folder: a disposable job directory for engine output and scratch files, and a persistent profile directory.
- Delete partial and final output in the job directory on success, cancellation, failure and verification failure. Because a crash skips that cleanup, sweep the job directory (and only that directory) at startup and delete anything left over.
- A redaction profile built from the user's own literal values (names, account numbers, addresses) is itself PII at rest. Store profiles only in the profile directory, which the sweep never touches, protect them with the OS data-protection API, and never log, sync or upload them.

### Limits of detection

- The engine's text scan and verification do not detect pixel-only (raster) text in a PDF. Scanned pages rely on OCR, and OCR can miss text.
- A profile only covers the values and patterns it contains. PII the profile does not describe is not removed, and verification cannot find it.
- The engine license says the software does not guarantee that all personal data is found or removed. Product copy must not promise complete removal.

### Failure behavior

| Failure | Behavior |
|---|---|
| Engine or runtime missing for this RID | Show a localized message, offer manual asset entry, upload nothing. |
| Engine process crash or non-zero exit mid-run (CLI or sidecar hosting) | Cancel, show an error, delete partial output, upload nothing. With in-process hosting a native crash ends the client itself; the startup sweep then removes partial output. This is one reason isolation is a decision criterion in section 4. |
| Verification fails, the engine refuses a part of the file, or it warns that content was not scanned | Upload nothing, delete partial output, and say why in plain language. |
| User cancels | Stop the engine, delete partial output, upload nothing. |
| Salt unavailable (`E_PROFILE_SALT_UNAVAILABLE`) | Ask the user to unlock the credential store, upload nothing. Offer to create a new salt only with a warning: the salt drives the profile's deterministic replacements and hashes, so after a new salt the same value gets a different replacement and earlier redacted output and review decisions no longer match. |

The rule for every row: never fall back to uploading the original.

### Trust boundary

Two separate claims apply, and product copy must keep them apart:

1. **The original is never uploaded.** The client uploads only the redacted output. This holds for an unmodified client.
2. **The uploaded file can still contain PII.** Redaction covers only what the profile and OCR detect, so the redacted file is not guaranteed to be free of personal data.

The redaction promise is client-attested. A modified or buggy client can still upload an unredacted file. The server validates structure (extension allow-list, magic-byte check, size cap) and records the `Statement-Redacted` flag for audit, as Plan A section 1.5 states. Server-side re-redaction would limit what the server stores or forwards, but the original would already have reached the server, so it cannot enforce the device boundary. If a requirement needs a hard guarantee that originals never leave the device, it needs a different control (for example a controlled client with attestation) and its own decision record.

### Open product question

Detection is not perfect, and the engine's own guidance is to review output before sharing. Decide whether the client shows the redacted result and asks the user to confirm before upload. The limits listed above make this step more important, not less.

## 6. Surface B: AI prompts (AB#1125)

Today `AiAskService` sends a fixed system prompt and the user's question to the provider resolved by `IChatClientFactory`, using a plain `ChatOptions` with no tools. The user's typed text is the only user-supplied content in that request. The factory installs tool-invocation middleware when an `IAiToolRegistry` has registered tools, but tool results only reach the conversation if a caller also populates `ChatOptions.Tools`, which `AiAskService` does not do today. AB#648 is expected to change that, and it matters below.

### Options

| Option | Behavior | Assessment |
|---|---|---|
| A. Client-side tokenize and restore | The client replaces the PII that its policy covers in the question with session-scoped tokens, sends tokens to the API, and restores them in the reply. | Preferred. Needs no .NET 11 on the Functions host and keeps the covered originals on the device. Needs the in-process text engine in the client, so it depends on framework option 1 or 3 in section 4. Text the policy does not cover is sent unchanged. |
| B. Server-side `IChatClient` middleware | `Anonymize.Extensions.AI` wraps the client in the API. | Not available today: the package is not published, and publishing it is the engine owner's call. Also blocked by the framework gap (API is `net10.0`) unless the API moves or a `net11.0` worker is added. The license is not an obstacle (section 3). The server sees the original question, so this protects only what reaches the model provider. |
| C. No redaction | Rely on the field-dropping `AiDataSanitizer` shown in `09-ai-insights.md`. | Rejected. That class is a documentation sample that was never implemented, and the approach cannot scrub names or account numbers inside free text. |

Tokenization replaces only what the policy covers: literal pairs or a configuration profile. The engine documents that "anonymized with your profile" does not mean free of personal information: an unconfigured name passes through unchanged. The client must provision the policy (for example from the user's own known names, account numbers and addresses), show a preview, and let the user review it before sending. The feature must not promise that all PII is removed. Optional local-model detection is not available for prompt sessions (`E_TEXT_LOCAL_AI_UNSUPPORTED`), so treat it as separate future work.

### Coverage gap

Client-side redaction only covers text the client sends. If the server adds context or tool results to a prompt (the AI Tool Calling Host, AB#648), that content reaches the provider without passing through the client. Decide in AB#1128 whether the server must also redact that content, and with what.

Running the engine on the server is a real option for this content. The owner's license decision (section 3) removes licensing as a planning constraint, and the trust argument is different from statements: the server already holds this data, so the goal is to limit what reaches the model provider, not to keep anything on the device. It still needs .NET 11 on the server (a `net11.0` worker, or the self-contained CLI), and the same rules apply as on the device: fail closed, no PII in diagnostics, and tokens restored only by exact match.

### Attachments (Surface C)

`POST /api/ai/ask/multimodal` sends image and PDF attachments to the provider as they are. Client-side text tokenization does not touch them. Section 2 sets the interim rule: only verified Surface A output may be attached, and images must not carry statements because the engine cannot redact a standalone image. AB#1128 decides whether to keep that rule, route attachments through the Surface A pipeline automatically, or block statement attachments entirely.

### Other constraints to settle in AB#1128

- Citation validation (AB#649) runs on the server against the model's reply, and the system prompt asks the model to echo the question. Confirm both tolerate placeholders.
- `Anonymize.Extensions.AI` is text-only in v1, so tool calling cannot go through it as is.
- The reverse map lives in client memory for the session and is never written unencrypted.
- Restoring tokens that are split across streamed chunks.
- The model can drop, reorder or alter a token. Restore only exact matches; leave anything else as the placeholder and never guess the original value.
- Tokens can be longer than the values they replace. The API caps the question at 2,000 characters (`AiAskLimits.MaxQuestionLength`), so a question just under the cap can exceed it after tokenization. The client must check the tokenized length and show a localized error rather than truncate.

## 7. Security and privacy requirements

These apply to every surface.

- Fail closed. Any redaction, verification or salt error blocks the send.
- No PII in diagnostics. Original paths, original bytes, raw findings and full engine event payloads never reach logs, telemetry, exception messages or crash reports. Plan A section 8.10 scrub rules apply.
- Salts come from the OS credential store through `IProfileSaltProvider`: Windows Credential Manager, macOS Keychain, and on Linux the Secret Service API (libsecret). The engine ships no store and no fallback. If no store is available, for example on a Linux desktop without a Secret Service provider, redaction is unavailable and fails closed; never fall back to a file or an environment variable. Salts never appear in profile files, command-line arguments, environment variables or logs.
- Reverse maps, salts and redaction profiles are sensitive data. Do not persist them unencrypted.
- Temporary files follow section 5: a disposable app-private job directory, deletion on every outcome, and a startup sweep of that directory only; profiles live in a separate persistent directory.
- Process isolation for parsing untrusted documents is a decision criterion in AB#1126 (section 4). A separate process is not a sandbox.
- The API validates the structural and input rules the client validates (extension allow-list, magic bytes, size, schema, field limits). The client check is a usability aid, not the control. The API cannot verify that redaction happened; see Trust boundary in section 5.
- Accessibility to WCAG 2.1 AA, the AGENTS.md minimum used by Plan A section 3.5: keyboard operation, screen-reader announcements for progress and errors, and visible focus.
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
| AB#1125 | Feature (Epic AB#393) | Client-side PII redaction for AI prompts and attachments |
| AB#1128 | Task | Spike: AI prompt redaction boundary and AI Ask contract impact (includes Surface C) |

Sequencing: AB#1126 first, because it decides how the client consumes the engine. AB#1129 and AB#1130 follow it. AB#1129 also needs the Assets CRUD API (AB#672). AB#1128 can run in parallel with AB#1126.

## 9. Risks and open questions

| Risk or question | Mitigation or owner |
|---|---|
| The engine's current LICENSE text restricts redistribution and hosted use | Not a constraint: the owner decided on 2026-12-17 to change it for RAJ Financial use in the client and on the server. Housekeeping: land the change in the engine repository before the first release that ships the engine. Counsel still reviews the client's overall posture (Plan A section 13 item 13). |
| Engine is not production-ready and is on a private LAN feed | Gate Phase 4b on a tagged stable release. Decide CI feed access (self-hosted runner or mirror) in AB#1126. Keep Phase 4a independent, as Plan A already does. |
| Avalonia or a client dependency does not support `net11.0` | AB#1126 proves it, with option 2 as the fallback for documents (prompts need a separate answer). |
| Native parsers in process with secrets | AB#1126 decides isolation (section 4, options 2 and 3). |
| Detection misses PII, including text inside scanned images | Evaluate on a fictional corpus that mimics real statements. Use strict OCR policies. Decide on the confirm-before-upload step. |
| Client-attested guarantee is not enforceable | Documented in Plan A. Server-side re-redaction would not enforce the device boundary; a stronger guarantee needs a different control. |
| Tool calling bypasses client redaction | AB#1128 decides the server-side policy before AB#648 ships tools that read user data. Running the engine on the server is now an option (section 6, Coverage gap). |
| Multimodal attachments reach the provider unredacted | Interim rule in section 2; AB#1128 decides the long-term rule before any client sends attachments. |
| No Linux credential store on some desktops | Fail closed (section 7); Linux stays best-effort per Plan A section 6.7. |
| Optional local AI (Ollama) overlaps with the AI Ask local model | One local-model story for the client. Phase 4b can use deterministic rules only, and prompt sessions cannot use local AI today. |
