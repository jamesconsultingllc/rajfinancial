# Anonymize Engine Integration (Server-Side, Plan R)

**Status:** DRAFT v3
**Date:** 2026-12-18. v3 replaces the v2.1 on-device (Avalonia) design after [ADR 0004](../adr/0004-stay-on-react-archive-avalonia.md) archived the Avalonia client.
**Owner:** TBD (a named owner is required before approval)
**Answers:** [Plan R](2026-12-18-react-web-mobile-shared-packages-plan.md) section 9, question 1, with option (a): run the engine server-side. Owner decision, 2026-12-18.
**ADO:** Feature AB#1124 (statement redaction), Feature AB#1125 (AI prompt redaction), spikes AB#1126 and AB#1128, tasks AB#1127, AB#1129, AB#1130, AB#1137 and AB#1138
**Engine source read:** `jamesconsultingllc/anonymize` `origin/develop` at commit `9f25c689` (2026-12-18): `README.md`, `LICENSE`, `docs/api.md`, `docs/sdk-dotnet.md`, `docs/entity-sections.md` and the `Anonymize.Engine.Api` source and Dockerfile. Nothing was built or run for this document. Re-check these facts before acting on them; the engine changes often.
**RAJ Financial source read:** `develop` at commit `8d82f7c`.

## 1. Decision

Run the Anonymize engine on our servers, for statement uploads and for AI Ask prompts.

Reasons:

- The React SPA (ADR 0004) and the planned Expo app (Plan R phase R5) cannot run the engine. It is a .NET library that targets `net11.0` only, it ships native PDF and OCR code, and it has no JavaScript or WebAssembly build. Plan R's option (b), a browser path, would be a new engine. Option (c) defers statement uploads.
- Server-side redaction also covers content the server itself adds to AI prompts: the values it resolves from an `AskContext` (Plan R section 6) and the results of tools that read user data (AB#648). Redaction in a client could never cover those.
- One server path serves the web app and the mobile app alike.
- The engine's owner also owns RAJ Financial and has decided to license this use (section 3, License).

What changes from the v2.1 (Avalonia) design:

- **Privacy claim.** "The original never leaves your device" no longer holds. The new claim is in section 5.4.
- **Who attests redaction.** The server runs the redaction itself, so redaction status is server-attested. The client-sent `Statement-Redacted` header planned in v2.1 is dropped.
- **Salts and profiles.** Document salts move from OS credential stores to Azure Key Vault; AI Ask token sessions generate their own. Redaction profiles are built for each request from data the server already holds and are not stored. For documents, the hosted engine stages each profile in its temporary spool while the request runs (section 5.1); the API keeps AI Ask text and its session profile in memory. Provider handling is separate (section 6.1).

## 2. Scope

| Surface | What is redacted | Where | ADO |
|---|---|---|---|
| A. Statement uploads | Statement content for the values the redaction profile covers. Only explicitly verified formats, not the engine's entire format list (section 5.1). | On the server, before anything is stored | AB#1124 |
| B. AI Ask prompts | The user's question, values resolved from the `AskContext`, and tool results | On the server, before the model provider; tokens restored in the reply | AB#1125 |
| C. AI Ask attachments | PDF and image attachments to `POST /api/ai/ask/multimodal` | On the server. PDFs can be redacted; images cannot (section 6.3) | AB#1125 |

State today: no client uploads statements or calls AI Ask (no such calls exist under `src/Client/src`). `AiAskMultimodalFunction` (`src/Api/Functions/Ai/AiAskMultimodalFunction.cs`) accepts `image/png`, `image/jpeg`, `image/gif`, `image/webp` and `application/pdf` attachments from callers with the Advisor or Administrator role and sends them to the vision deployment unredacted. Not calling it from a client does not enforce anything, so section 6.3 adds a server-side gate.

Out of scope:

- Masking database rows for development or test data. The engine works on documents and text, not on database tables.
- Share-with-advisor exports.
- Sending stored statements to a model for parsing (AB#528). Even a redacted copy needs a separate provider disclosure review under section 6.1.
- Mobile receipt images (Plan R phase R5b). The engine cannot redact a standalone image (section 6.3), so receipts belong to Plan R section 9, question 4 (receipt data-handling policy).

## 3. What the engine provides today

| Topic | Fact |
|---|---|
| Target framework | The managed engine targets `net11.0` only. PDFium natives ship with the engine. The OCR runtime for image-only pages comes from the separate `Anonymize.Engine.Runtime.<rid>` packages (`win-x64`, `osx-x64`, `osx-arm64`, `linux-x64`). |
| Hosting models | In-process (`AnonymizeEngine.Create()`); an optional sidecar (`Anonymize.Engine.Client`); a self-contained CLI that emits NDJSON protocol v2.0; and a hosted HTTP API, `Anonymize.Engine.Api`. |
| Hosted HTTP API (v1) | An ASP.NET Core host (`net11.0`, not shipped as a package) that adds transport, authentication and limits and no engine logic. Endpoints: `GET /health`, `GET /ready`, `GET /v1/capabilities`, `GET /openapi/v1.json`, `POST /v1/documents/anonymize` and `POST /v1/json/anonymize`. Every route except the two health probes needs an `X-Api-Key` header; the host stores only SHA-256 digests of keys. Both anonymize endpoints need at least one rule source (`profile` or `replacements`), each limited to 4 MiB, inside a 50 MiB request limit. Other defaults: 1 to 4 concurrent jobs, a queue of 8, and 120 seconds per request. Refusals are `E_*` problem responses and are never partial results. Not in v1: chat sessions and reply restoration, verify, review, attachment endpoints and OCR options. |
| Document endpoint | Multipart parts in order: optional `profile`, optional `replacements`, then `file` last. The upload streams into an owner-only spool directory, and the engine writes the profile there too; the directory is deleted when the request ends. If it cannot be deleted, the host logs the count (EventId 2706) but still returns success with no warning to the caller. Success is `200` with the redacted bytes, `X-Anonymize-Redactions` and an optional `X-Anonymize-Warnings` list of `W_*` codes. The JSON endpoint returns the count and warnings in its response body instead. |
| A `200` is not proof | The host's own documentation says to check the warnings: a warning such as `W_PDF_IMAGE_CONTENT_NOT_SCANNED` means personal data may remain. The host passes only the profile and replacements to the engine, so the strict OCR policies that the CLI offers (`--ocr always`, `--ocr-image-content error`) are not available through it. Without the OCR runtime, an image-only page is refused (`422` `E_PDF_IMAGE_PAGE_NO_OCR`) and never written unredacted. |
| Host deployment guidance | Terminate TLS in front of the host. Keep the spool on `tmpfs` or an `emptyDir`. Scale with replicas, because PDF work is serialized within a process. The shipped Dockerfile (non-root `aspnet:11.0` image) "has not been built in CI" and is "a starting point, not a verified deployment". The host treats tenants as trusted: job slots are shared by every tenant and file output size is not bounded, so the documentation advises a container memory limit and a low `MaxConcurrentJobs`. |
| File types | PDF; plain text and markup; DOCX; XLSX; RTF; JSON and JSON Lines; CSV, TSV and PSV as a structured delimited format (engine issue #215); email; ZIP and GZIP. There is no standalone image format, and legacy `.doc` and `.xls` are not supported. A delimited file that is not UTF-8 (or UTF-16/32 with a byte order mark) is refused with `E_FORMAT_MISMATCH` unless its code page is declared, and the hosted API v1 has no way to declare it. |
| Detection model | Rule-driven. A profile lists entities (people, organizations, addresses, identifiers), and the engine expands each into a recall-first set of match variants ([entity sections](https://github.com/jamesconsultingllc/anonymize/blob/develop/docs/entity-sections.md)). Declared values skip discovery's allocation and checksum checks, but typed profile fields still have shape rules (section 5.1). A separate, opt-in discovery path can find undeclared identifiers with validation rules (for example US SSN shape and allocation checks, and checksums for Luhn card numbers, ABA routing numbers and IBANs); this integration relies on declared values. Values the profile does not list are not found. Optional local-AI detection through a caller-provided Ollama server exists for documents; the hosted API does not enable it, and the text engine rejects it (`E_TEXT_LOCAL_AI_UNSUPPORTED`). |
| Conversation text | In-process only: `AnonymizeEngine.CreateTextEngine()` tokenizes one chat message per call (`AnonymizeTextAsync`) and restores a reply with `RehydrateText(session, reply, allowedTokens)`, which restores only tokens on the allow-list (a null allow-list fails with `E_TEXT_ALLOW_LIST_REQUIRED`) and reports each occurrence it could not restore. There is no CLI or sidecar mode for it. A session defaults to `ReplacementStyle.Realistic` (fake values); chat needs `ReplacementStyle.Token`, which emits opaque tokens such as `[[ANON_PERSON_...]]`. Tokens are stable within a conversation, and a new conversation gets a fresh namespace. |
| Attachment text | In-process only: `AnonymizeEngine.CreateAttachmentTextExtractor()` reads an attachment's text in memory so a session can tokenize it before it is sent. |
| AI middleware | `Anonymize.Extensions.AI` wraps any `IChatClient`. It is text-only in v1 and by default rejects tools, non-text content and non-empty `AdditionalProperties`. It is not published; publishing it is the engine owner's call. |
| Salts | For documents, a profile names a salt by `saltRef` and never carries the salt itself. In-process hosts supply `IProfileSaltProvider`. The hosted API resolves each `saltRef` from its caller's tenant configuration (salts of at least 16 characters) and refuses a profile that carries a plaintext salt (`E_PROFILE_SALT_MIGRATION_REQUIRED`). An unresolvable reference fails with `E_PROFILE_SALT_UNAVAILABLE` before any output. A text token session instead generates a random salt of its own and resolves no `saltRef`. |
| Distribution | Stable packages go to a private BaGetter feed on the James Consulting LAN, served over plain HTTP (`allowInsecureConnections`). The `JamesConsulting.Facets` dependency comes from the private Azure Artifacts `anonymize` feed, which needs a credential; the Dockerfile passes it as a BuildKit secret. The README says the `develop` source is not ready for production distribution. |
| Diagnostics | The hosted API's error contract: no error response or log the host writes carries document content, rules, file names, keys or salts. A successful response carries the redacted document, which can still contain personal information, so treat it as sensitive. Logs use EventIds 2700 to 2799 and carry codes, sizes and counts. Treat any other engine diagnostic as sensitive unless its contract says otherwise. |
| License | The `LICENSE` file is the proprietary Anonymize Engine Commercial License, adopted on 2026-11-28 (engine commit `b266233a`). Section 4(a) forbids redistribution and section 4(b) forbids hosted or software-as-a-service use unless a commercial license allows them. Section 8 says the software does not guarantee that all personal data is found or removed. The README license badge still says Apache 2.0. **Owner decision (2026-12-17):** the engine's owner, who also owns RAJ Financial, will change the license so RAJ Financial can use the engine where it needs to, including on the server. The license is not a constraint for this plan. Housekeeping: land that change before the first production release that uses the engine. |

## 4. Hosting the engine (AB#1126)

Facts that constrain the choice:

- The API is Azure Functions v4, isolated worker, `net10.0`, on a Windows Consumption (`Y1`) plan (`infra/modules/functions.bicep`). That plan has no virtual network integration.
- .NET 11 is supported in the Functions isolated worker model on runtime 4.x. Projects that target it need `Azure.Functions.Sdk` 1.0.1 or later as the project SDK ([Microsoft Learn: isolated worker guide](https://learn.microsoft.com/azure/azure-functions/dotnet-isolated-process-guide)). .NET 11 is a Standard Term Support release and .NET 10 is Long Term Support; both reach end of support in November 2028.
- `RajFinancial.Shared` targets `net9.0;net10.0`, which a `net11.0` project can reference.

| Option | How | Benefit | Cost |
|---|---|---|---|
| H1. Hosted engine API in Azure Container Apps | The Functions API calls `POST /v1/documents/anonymize` over HTTPS with an API key | Untrusted files are parsed in a separate container that holds no application secrets (no SQL, Entra or model-provider credentials), only the key digest and the salts. The engine owner maintains the host. Scales with replicas. | Documents and JSON only: no prompt sessions or reply restoration. New Azure resources (Container Apps environment, registry, Bicep). We must build and scan the image ourselves, because the shipped Dockerfile is not built in CI. With `Y1` the container app needs a public endpoint, and IP restrictions cannot reliably admit only our app, because Consumption apps can use outbound addresses outside their listed set when they scale. Limiting access to our app needs a Functions plan with virtual network integration (for example Flex Consumption) and an internal Container Apps environment (AB#1126). Container Apps documents no memory-backed volume for the spool (section 5.1). Scale-to-zero adds a cold start to the first upload. |
| H2. In-process engine in the Functions API | Move the API to `net11.0` and reference the engine | Typed API, including text sessions and restoration. No extra service. | Native PDF and OCR parsers of untrusted files run in the process that holds SQL, Entra and model-provider credentials, and a native crash ends the worker. The whole API and its test projects move to `net11.0`. PDFium and OCR natives inside the Consumption sandbox are untested. |
| H3. Self-contained CLI spawned by the Functions worker | Run the CLI per file and read its NDJSON events | A separate process | Same host and same identity, so it is not a sandbox. We would own the protocol client. Consumption sandbox limits on child processes. Documents only. Not recommended. |
| H4. Engine also targets `net10.0` | The engine owner adds a target | No framework move for the API | Engine work, the owner's call. Same isolation concern as H2 for documents. |

**Recommendation: split by surface.**

- **Documents (Surface A, and Surface C PDFs if routed this way): isolated hosted API.** Choose H1 only if it meets the spool requirements in section 5.1. Otherwise use a memory-backed host for the same container, such as AKS. Before selecting it, AB#1126 must prove equivalent private ingress and caller restrictions, managed-identity Key Vault access, revision-specific routing, probes and cleanup, and compare operational cost and rollback. Parsing untrusted files stays out of the process that holds application secrets.
- **Prompt text (Surface B): the in-process text engine, through H2 or H4.** The text engine reads no files, its session state must live in the request's memory, and the hosted API has no session or restore endpoint. A hosted session endpoint is an alternative only if the engine owner adds one; it would have to keep session state between the tokenize call and the restore call.

AB#1126 proves the choice and records:

- The browser-to-API route. The SPA defaults to the Static Web Apps `/api` proxy (`src/Client/src/services/api-client.ts`). Its [30 MB request limit](https://learn.microsoft.com/azure/static-web-apps/quotas) and [45-second API timeout](https://learn.microsoft.com/azure/static-web-apps/apis-overview#api-constraints) apply even to linked backends. Prove a cap including multipart overhead and a deadline covering upload, cold start, processing, storage and response. Set the engine HTTP timeout within the remaining budget and propagate cancellation. If that cannot work, prove a direct Entra-authenticated API route with restricted CORS and equivalent authorization and limits before enabling uploads. Never expose the engine to the browser.
- The network path from the Functions API to the container app. The recommended production path is a Functions plan with virtual network integration that calls an internal Container Apps environment (no public endpoint), where the engine app's ingress is set to external so that it is published on the environment's internal load balancer. App-level internal ingress would not work: it admits only apps in the same Container Apps environment ([Microsoft Learn: ingress](https://learn.microsoft.com/azure/container-apps/ingress-overview)). Restrict ingress to an integration subnet dedicated to this API, separate from the environment subnet, and retain API-key authentication. Prove the API connects, another subnet in the virtual network is refused and requests without a valid key fail even on the allowed path. A public endpoint with only an API key is acceptable for development.
- Request body handling. `ContentNegotiationMiddleware` copies every request body into memory before the function runs, so the upload route must be exempt from that capture. The endpoint reads the raw body as a stream with a read-time size limit that includes multipart overhead; ASP.NET Core form binding (`IFormFile`) would buffer large files to temporary files instead. Test that the deployed route neither buffers the whole body in memory nor writes it to disk in the Functions host or worker.
- The image pipeline: build from a pinned engine commit, supply the Azure Artifacts credential as a CI secret, push to the registry, scan the image, and deploy it by immutable digest. Package integrity is not in place today: at `9f25c689` the engine commits no `packages.lock.json`, its Dockerfile does not restore in locked mode, and its `NuGet.Config` maps `Anonymize.*` packages to the LAN feed over plain HTTP. Before an image or an in-process engine reference ships, restore only over HTTPS (mirror any `Anonymize.*` package the build needs into an authenticated feed) and enforce locked restore against committed lockfiles in CI. Ask the engine owner to commit lockfiles.
- The spool's storage (section 5.1).
- Partial identifiers: which labeled or masked profile forms the engine matches for a stored last four digits without also matching an amount cell (section 5.1, step 4).
- Egress: the engine needs no outbound network access. Deny it where the platform allows, or record why it is accepted.
- The cost of H2 (API to `net11.0`) against H4 (engine targets `net10.0`) for Surface B.
- Cold start and cost of the container app.

## 5. Surface A: statement uploads (AB#1124)

### 5.1 Flow

AB#1126 verifies the upload allow-list before enabling any format. Start with PDF, CSV and XLSX candidates only. Require bounded processing, including expansion and embedded content, and fail closed on unscanned content. Reject known foreign signatures even for CSV. Test that a PDF named as CSV, an unsupported archive and oversized output all save nothing. Email and general archive uploads are out of scope.

1. The client (web now, mobile later) uploads a statement to a new API endpoint over TLS with the user's Entra token. Substitute a random file name retaining only the validated extension before transmission. Test that the multipart request omits the original name. The API independently validates and renames the file.
2. The API enforces `[RequireRole]`, scopes the request to the caller's object ID, applies rate limiting, and validates the extension allow-list, a size cap, and the file signature for formats that have one. A CSV without a byte-order mark has no signature, so the engine validates its decoding and structure; a test uploads a valid one. The cap must fit both the upload route (including multipart overhead) and the engine's request limit (including the profile and multipart overhead). The route is exempt from request body capture (section 4).
3. The API names the file with a random identifier plus the original extension. The engine picks the format from the extension. The original file name is never sent to the engine, stored or logged, because the engine does not discover values that appear only in a file name.
4. The API builds a redaction profile for this request from data it already holds and the caller may read: names from the user profile, contact and entity names, addresses, and account and card identifiers. A partial identifier, such as a stored last four digits, is declared only in a labeled or masked form that the engine matches next to an account or card label; AB#1126 confirms which forms exist. It is never declared as a bare digits value, because a bare value can also match an amount cell and silently change a transaction. Until AB#1126 confirms a labeled form, an upload whose profile would need a partial identifier is refused. A test puts the same four digits in an account reference and in an amount cell; only the reference may change. A full identifier is never invented from a partial one, because typed fields have shape rules (a declared card number must have 12 to 19 digits) and a value that breaks them fails the whole request. The profile names the environment's `saltRef`. The API never stores or logs it.
5. The API streams the profile and then the file to the engine's document endpoint without buffering the file.
6. Require `200`, a complete nonempty output within the API's response size cap, one valid `X-Anonymize-Redactions` integer count and no warnings. Reject missing, duplicate, malformed or negative counts and malformed warning metadata with a stable error code; test that nothing is saved. Treat every `W_*` warning as a failure. Any future exception requires both safety evidence from AB#1126 and revised acceptance criteria in AB#1124, AB#1129 and AB#1127 before implementation. `W_PDF_IMAGE_CONTENT_NOT_SCANNED` is never safe, because the hosted API cannot enforce the strict OCR policies (section 3).
7. Require a positive redaction count. A warning-free `200` with zero redactions can return the original unchanged. Refuse it with a stable code and store nothing. AB#1124's open product question is not permission to store originals under this design.
8. Otherwise the API stores only the redacted bytes, plus the redaction count, the engine version and the time. The document response carries no engine version, and a separate `GET /v1/capabilities` call can reach a different revision during a rollout. Ask the engine owner to return the version on the document response; until then, deploy the engine image by immutable digest and send the document and capabilities calls to the same revision-specific address. The record attests that redaction ran with this engine version. It does not attest that no PII remains.
9. Any engine refusal or failure stores nothing and returns a stable error code that the client localizes. The API does not retry: the upload stream is consumed once it is forwarded, and buffering it to allow a retry would hold the original longer. Retryable codes (`E_API_BUSY`, a transient `E_IO`) go back to the client as retryable, and the client uploads again.

During processing the original exists in the API's memory as it streams through, and in the engine's spool, where the engine also writes the profile. The engine deletes the spool directory when the request ends. If deletion fails, the host logs EventId 2706 but still reports success.

Spool requirements:

- Our default requires a memory-backed spool. The engine's `emptyDir` suggestion alone does not guarantee that.
- Container Apps documents no memory-backed volume. Its container file system and its `EmptyDir` volumes are ephemeral storage on the replica's host, and an `EmptyDir` volume survives a container restart ([Microsoft Learn: storage mounts](https://learn.microsoft.com/azure/container-apps/storage-mounts)). AB#1126 checks the actual mount. If it is not memory-backed, choose between a host that offers one (for example AKS with an `emptyDir` volume of `medium: Memory`) and an owner-approved exception for ephemeral disk, recorded with its residual risk. The default is the memory-backed host.
- Verify that engine logs preserve EventId 2706 and alert on it within the engine resource, not across unrelated services. The remediation must destroy the storage that holds the leftover files: replace the replica, because restarting a container does not clear an `EmptyDir` volume. Ask the engine owner to make a leftover spool fail the request or the readiness probe.
- A killed process skips the engine's `finally` block and emits no EventId 2706. Both a Container Apps `EmptyDir` volume and a Kubernetes memory-backed `emptyDir` survive a container restart. Empty the dedicated spool before starting the host. If the entrypoint cannot verify an empty directory, emit a distinct content-free failure signal and exit without becoming ready. Alert on that signal and restart loops, and replace the replica and its volume. Test the alert, readiness refusal and replacement after failed cleanup. Kill the container during an upload and assert that the restarted container's spool is empty before it reports ready.

The flow is synchronous on purpose. The shortest deadline on the route governs, not the engine's 120-second default (section 4). Queuing the original or staging it in a blob would break the "not kept" claim in section 5.4. An asynchronous design would need a separate decision on disclosure, quarantine, expiry, deletion on every outcome and exclusion from backups.

### 5.2 Profiles and salts

- Scope profiles to the statement owner or the verified Ask scope (household and selected entity, including Personal, Business or Trust), then filter by the caller's read permissions. Without a selected scope, use only the caller's own records. Never enumerate unrelated grants. Test with an advisor authorized for two households and for two entities within one household: selecting one must not load the other's data into the profile or protected set. Refuse oversized profiles rather than truncating them.
- Profiles are built per request from server-held data, so there is nothing to store. If users can add their own extra values to redact (an employer, a relative's name), those values are PII at rest: store them encrypted and decide the design in AB#1129.
- The hosted API reads tenant salts and key digests from configuration. Supply them through the selected host's managed-identity integration with Key Vault (for H1, Container Apps secret references). The Functions API reads the raw API key from Key Vault. Salts and keys never appear in Bicep parameter files, source, arguments or logs.
- Replacements are seeded from the salt, the entity id and the field path. AB#1130 and AB#1129 agree on stable, owner-scoped entity ids before the salt decision. AB#1129 implements them in the profile builder and tests that the same counterparty has a stable id for one owner and distinct ids across owners. This limits linkage through deterministic replacements, not through undetected names or distinctive transactions. AB#1130 decides whether separate salts are needed; per-user salt derivation would need engine work, because the hosted API v1 does not offer it.
- A new salt changes every replacement, so earlier redacted statements no longer line up with new ones. Pin the Key Vault salt secret version and treat salt rotation as a data migration, not a routine secret rotation.

### 5.3 Limits of detection

- Only values in the profile, and their variants, are replaced. Unknown payees and undeclared identifiers (including full account numbers when only the last four are known) may remain.
- The text scan does not see pixel-only text in a PDF. Image-only pages need the OCR runtime in the image; without it they are refused. OCR can miss text.
- CSV files from banks are often in a Windows code page. The hosted API cannot declare an encoding, so such files are refused. Show a localized refusal; never re-encode the file silently.
- The engine license says the software does not guarantee that all personal data is found or removed. Product copy must not promise complete removal.

### 5.4 Privacy claim

Product copy, store listings and privacy labels must keep two claims apart:

1. **"Your original statement is processed on our servers and is not kept. We save only the redacted copy."** During processing the original is staged temporarily in memory and in the engine's spool, normally deleted when the request ends (section 5.1). After a crash, files can remain until the startup sweep or replica replacement removes them. Failed deletion or a failed sweep raises an alert and requires replica replacement. Zero redactions always means refusal under this design. Tests assert that no original file reaches durable storage, the database, queues, logs, telemetry or crash dumps.
2. **"The redacted copy can still contain personal information."** Redaction covers only what the profile and OCR detect.

"Never leaves your device" must not appear anywhere.

### 5.5 Open product questions

AB#1124 asks whether notice could ever justify storing an unchanged, zero-redaction statement. That is outside this design. Any change requires a separate owner decision and revision of sections 5.1, 5.4 and 7, AI Insights privacy safeguards and Plan R section 9 before implementation.

The user can no longer preview redaction before upload. Decide in AB#1124 whether the client shows the redacted result afterwards and lets the user keep or discard it. Either way, only the redacted copy is stored. Before release, the owner must define retention, deletion (including discard) and backup handling for that sensitive copy.

## 6. Surfaces B and C: AI Ask (AB#1125)

**[AB#1128 findings and offline proof](../spikes/api-ask-tokenization-spike.md) (2026-12-20).** Use a request-local token session behind function invocation for text only. Keep PDFs and images blocked, reject streaming, grant no restored-number exemptions and defer R3 context disclosure and user-data tools until the boundary is deployed and verified. This is a proposal pending owner sign-off on redaction responsibility, retention and provider disclosure; the experiment does not authorize release. The options and open questions below describe the original design.

### 6.1 What reaches the model today

`AiAskService` sends a fixed system prompt (which asks the model to echo the question) and the user's question with a plain `ChatOptions` and no tools. The provider configured in infrastructure is Azure AI Foundry in our own subscription. Two planned changes add server-side content to prompts: AB#648 adds tools that read user data, and Plan R phase R3 resolves `AskContext` ids into values. Redaction limits what reaches any model provider, including providers added later.

Our subscription does not guarantee local processing or zero retention. The `GlobalStandard` deployments in `infra/modules/foundry.bicep` can process data across regions; flagged prompts and completions may be stored for abuse review ([Microsoft Learn: Foundry data privacy](https://learn.microsoft.com/azure/foundry/responsible-ai/openai/data-privacy)). AB#1128 records actual provider use, retention, monitoring and processing locations. Before releasing these flows, including any pre-tokenization R3 rollout or attachment processing, obtain owner approval for residual exposure, who may authorize disclosure of another person's data and what notice or consent is required. Read permission alone is not consent. Reassess on provider changes.

`ChatClientFactory` builds this pipeline, outermost first: deployment tagging, capability enforcement, citation validation (AB#649), function invocation (only when tools are registered), then the provider client. Clients are cached per provider and capability profile.

### 6.2 Design: a tokenizing client next to the provider

- Add an anonymizing `DelegatingChatClient` as the innermost layer, between function invocation and the provider client. For every call it builds a provider-bound copy of the request from an explicit allow-list and sends only that copy:
  - message text (`TextContent`), joining contiguous parts in order within the same message before tokenization and residual scanning. Test a protected identifier split across parts: the fake provider sees a token or receives no call;
  - authorized `AskContext` values, kept as typed fields until the provider copy is built. Apply the same protected-field and amount/date/enum rules as for tool results before rendering the context; do not flatten it into free text first;
  - function calls (`FunctionCallContent`). Function invocation replays earlier calls on the next round trip of a tool loop, with the arguments restored for the tool. Tokenizing those restored arguments again could expose a value the engine replaced only in context (a city after a residence phrase, but not on its own). So the tokenizer keeps the provider's own form of each assistant message that contains function calls (its text and its tokenized arguments), keyed by call id, and replays that form. A replayed message with an unknown call id, or with text or arguments that differ from the ones restored for it, fails closed. The call id and function name pass unchanged. Argument names, including nested property names, must match the tool's declared parameter schema, or the call fails;
  - function results (`FunctionResultContent`). The call id passes unchanged. The result is serialized to JSON. Its string values are tokenized, except fields the contract types as amounts, dates or server-defined category values (enums), which pass unchanged so the model can compare and cite them: token sessions also tokenize unrelated occurrences of an account's last four digits, so tokenizing an amount could silently change it. User-defined labels, such as a custom asset category, are free text and are tokenized like any other string. If a typed amount matches a declared identifier's digits (an amount of `1881` on an account ending in `1881`), the call is refused, because the amount cannot be sent without also exposing the identifier. Tool result types use fixed property names, never keys built from user data, and return identifiers as strings; a test enforces both for every registered tool. Tokenizing a string is not enough on its own, because the engine replaces only values its profile lists, and a tool can return an identifier that is in neither the statement profile nor the `AskContext`. Each tool's result contract marks its protected fields (names, account and card numbers, addresses). Every protected value is added to the session's profile before the result is tokenized, or the field is omitted. AB#1128 confirms whether a session accepts values added after it is created;
  - `ChatOptions.Instructions`, tokenized;
  - settings that come from our own code, unchanged: the `ChatOptions.Tools` declarations from the tool registry (names, descriptions and schemas), `ToolMode`, `ResponseFormat`, `ModelId` and sampling settings. Test that registry declarations are static and contain no user-derived names, descriptions, enums or defaults.

  A profile entry does not guarantee replacement: in token mode the engine replaces a city on its own only after a residence phrase. Seed the request's protected-value set with all protected values in the session profile **before the first call**. Add every protected context and tool field value (even if omitted from the copy) and every value replaced so far. Typed amounts, dates and server-defined categories are not themselves protected; a collision with a protected value still refuses the call.

  Scan the whole provider-bound copy before each send. Skip only exact spans of tokens issued by this session, so a business named `Business` does not match the `BUSINESS` label inside its own token. Compare the remaining decoded text against every protected value and all its supported profile match variants, even where the engine requires context to replace them. On both sides, apply Unicode NFKC normalization, fold case independently of culture and collapse each run of Unicode whitespace to one space. Do this only for comparison; never change the outgoing content. Refuse any remaining match, including substrings.

  This conservative rule can block ordinary questions, even when a short name occurs in fixed instructions (`Mark` in `markdown`). AB#1128 measures false refusals, including short and common names, before rollout; do not silently relax the scan. Before relying on the scan, AB#1128 must demonstrate that the fake provider receives no call when any of the following survives tokenization outside an issued token. AB#1138 must repeat these tests:
  - a profile city `New York` written as `New\nYork` (a decoded newline), with repeated spaces or with a tab;
  - a protected name with decomposed accents or an identifier containing fullwidth digits;
  - each supported match variant of a protected profile entry without its usual context.

  AB#1128's proof and AB#1138 tests also check the serialized provider request or refusal for these cases:
  - an identifier that first appears in a tool result;
  - a profile-listed city on its own in the first question, without tools or context (refuse if not replaced);
  - a protected value repeated in an unmarked field;
  - a bare city that only the first call of a tool loop tokenized, in its arguments or its text;
  - a resolved context that holds both an amount and a protected account identifier (the amount is sent, the identifier is not);
  - amounts and dates containing a protected last four, including an account ending in `2026` and a date in that year (refuse the call, never change the typed value);
  - a profile-listed name that appears only in a user-defined category label (it is tokenized);
  - an issued token that contains a protected value's text (it passes).

  The copy is rebuilt from these fields only. Raw representations and content-level additional properties on incoming messages are dropped, not forwarded: the OpenAI adapter sends a message's raw representation in place of its fields, and it attaches one to every function call it returns, which function invocation then replays. Any other content type, a non-empty `ChatOptions.AdditionalProperties`, a `ChatOptions.RawRepresentationFactory`, or a `ConversationId` (history held by the provider) makes the call fail closed. Tests assert what the provider receives on both calls of a tool loop, with adapter-populated raw representations on the replayed messages, and that the tool runs with the original arguments.
- Require an explicit per-request reply contract (JSON for AI Ask); test that a missing contract fails before any provider call. Restore with `RehydrateText` using only tokens emitted for the copy sent in that call. Rebuild the reply without raw representations. Join `TextContent` parts in order within each assistant message before parsing or restoring, never across messages. Test JSON with a token split between parts.
  - function calls in the reply: reject argument parse errors (`FunctionCallContent.Exception`) before rebuilding calls, even for a tool with all optional parameters. Restore inside decoded argument values, then validate them against the tool's schema. Reject the call before invocation if any token is unresolved, altered or not allow-listed, even in a valid string argument. Test that the tool is never called in these cases;
  - final text, when the per-request AI context marks the reply contract as JSON (AI Ask asks for JSON in its prompt and sends no `ResponseFormat`, so `ResponseFormat` alone cannot select this): strip a code fence with `CitationResponseParser.StripCodeFence`, the parser the citation validator uses, then parse, restore inside decoded string values and serialize again. Substituting into raw JSON text breaks the reply if an original contains a quote, backslash or newline;
  - final text that does not parse: return it unrestored, without throwing. The citation validator then rejects it as malformed. Its bounded retry runs only when the request is eligible today (a retry budget above zero, no tools, and a retry-eligible output mode); otherwise the request fails. The corrective prompt carries only the failure kind, never the response text;
  - a reply that contains function calls is not final: its text is restored as plain text, and a turn with only function calls has no final text to parse.

  With tools, `ChatResponse.Text` joins text across messages, so prose sent with a function call can break the JSON parse of an otherwise valid answer. Restoration of the final answer, citation validation and AI Ask deserialization must all use the last assistant message. If the loop ends without one or with calls still pending, fail with a stable code rather than parsing intermediate prose. AB#1138 tests both cases before AB#648 registers tools.

  Numeric citation checks do not prove that a cited source supports a claim. AB#1128 evaluates answers against authorized fictional source data, including two swapped account names with unchanged amounts and citations. Count that as a grounding failure even if numeric validation passes.

  **No citation exemptions today.** `RehydrateTextResult` reports positions only for occurrences it did not restore. Ask the engine owner for exact restored ranges in the decoded `answer` and each range's profile field. The token itself does not identify that field: an address is tokenized under its owner's kind.

  Only once those ranges exist may the tokenizer record them with the restored `answer` in the per-request context. Replace them on every attempt. Use them only for the identical decoded answer, before normalization shifts offsets. Exempt only a plain count inside a restored address containing a letter, never an identifier or amount. The validator's classifier reads the whole answer, including currency symbols, scale suffixes, percentages and currency carried into the second number of a range.

  AB#1138 tests fenced JSON, malformed JSON, calls without text and calls with prose followed by valid JSON. An uncited house number in a restored street address next to a cited amount must fail today and may pass only with the verified ranges and conditions above. Five cases must always fail: an uncited amount after a restored address that follows an ISO date, a restored ZIP code used as an uncited balance, a restored unit number `12B` used as an uncited balance, an uncited `$3M` restored from a business name, and `$5 to 12 Oak Street` with only `$5` cited.
- Because the client is innermost, the rest of the API sees original values and only the provider sees tokens. Citation validation and its retries run on restored replies, and tools run with restored arguments.
- The cached client is shared and stores no request state. Keep the `ReplacementStyle.Token` session (the default is `Realistic`), protected set, emitted tokens, reverse map, restored spans and replay map (including original arguments) in the per-request AI context only. Discard all of it when the request ends; never persist, log or trace it. Test that a missing session or another request's call id fails before sending and that text-only multimodal Ask creates a session even when attachments are disabled.
- The session's profile reuses Surface A's entity-building logic, plus the protected fields of values resolved from the `AskContext`, but carries no `saltRef`: a token session generates its own random salt and does not call `IProfileSaltProvider`. `saltRef`, the Key Vault salts and `E_PROFILE_SALT_UNAVAILABLE` apply to documents only.
- Surface A's labeled-form rule is for documents. For AI Ask, include the known last four in the protected set even when the engine cannot accept a partial identifier in its profile. AB#1128 must prove how to declare it safely. Until then omit it from the engine profile and refuse matches in the copy. Refuse ambiguous numeric replacements in free text rather than silently changing a year or amount; measure these collisions in AB#1128 and test them in AB#1138.
- Exclude cross-request history unless the server can verify the same caller, household and selected entity scope, recheck access and reconstruct all protected values for each turn, including values first seen in tool results. Never trust client scope labels. Re-tokenize and scan only authorized user text and final answers in the new session, never old tokens, calls, results or replay state. AB#1138 tests switching between readable households and between readable entities in one household: both exclude prior turns. Within the same scope, exclude any turn whose restored tool-only identifier cannot be protected again. Durable history or session persistence needs a separate design.
- The model can drop, alter or reorder a token. Restore only exact allow-listed tokens; leave unknown placeholders in display text, never in executable arguments.
- Override `GetStreamingResponseAsync` in the tokenizer itself. Reject streaming with a stable code before invoking the inner client, even if citation validation is bypassed. AB#1138 tests that the fake provider receives no call. Streaming needs its own redaction, restoration and validation design before it can be enabled.
- `AiAskLimits.MaxQuestionLength` (2,000 characters) applies to the user's input before tokenization, so tokens do not push a question over it.
- Fail closed: if tokenization fails (any engine error), the request fails with a stable error code and nothing is sent.
- `Anonymize.Extensions.AI` could replace our middleware if it is published, but in v1 it rejects tools and non-text content by default, so it does not fit tool calling as it is.
- The allow-list above admits extracted text, not binary `DataContent`. If AB#1128 selects a binary option in section 6.3, AB#1138 must first specify and test a Vision-only exception for server-verified content under that policy. Enabling the attachment setting alone cannot authorize binary forwarding.

### 6.3 Attachments (Surface C)

- **PDFs.** The options are:
  - extract the text in process with the attachment text extractor, tokenize it, and send text instead of the PDF (the reply can be restored, but untrusted PDFs are parsed in the API process, the H2 concern);
  - send the PDF through the hosted document endpoint and attach the redacted PDF (isolated, but the replacements are realistic fakes rather than tokens, so the answer cannot be restored and may mention fake names);
  - block PDF attachments.
- **Images.** The engine cannot redact a standalone image. Block images, or allow them only with explicit consent and a disclosure that the image goes to the model provider unredacted. The default is blocked.
- **Server-side gate (AB#1137).** `Ai:Safety:Multimodal:AllowAttachments` defaults to `false`. After successful parsing, refuse the entire attachment-bearing request before any provider call, including the accompanying question. Return `422` (`AI_ASK_ATTACHMENTS_DISABLED`) without file names or content. Keep the setting off until the handling AB#1128 chooses is implemented and verified. Test it with a direct request from an authorized caller, not only by the absence of a client call. AB#1137 does not depend on the spike; ship it first.
- AB#1128 decides PDFs and images.

### 6.4 Sequencing with Plan R phase R3

Until the tokenizing client (AB#1138) is deployed, values resolved from an `AskContext` reach the provider as they are. Decide in AB#1128 whether R3 context resolution waits for AB#1138 or ships first with that disclosed.

## 7. Security and privacy requirements

These apply to every surface.

- **Fail closed.** A failed redaction, an engine error or any warning blocks storage or sending; for documents, so does a salt error. If hosted PDF attachments are selected, enforce section 5.1's response checks and require a positive count before forwarding. Test zero redactions with a direct authorized request and assert no provider call.
- **Originals are not kept by RAJ.** Statement originals are staged temporarily in memory and in the engine's spool (including crash recovery under section 5.1); the API keeps AI Ask text, replay maps and session profiles in memory. Tests assert these inputs never reach RAJ-controlled durable storage, databases, queues, logs, telemetry or crash dumps. This is not a provider retention guarantee (section 6.1). Failed cleanup requires an alert and replica replacement. A result with zero redactions is refused rather than stored unchanged.
- **No PII in diagnostics.** Original file names and bytes, profiles, salts, reverse maps and findings never reach logs, telemetry, exception messages or responses. Log engine codes, sizes and counts only. Ids are hashed in logs (Plan R section 6).
- **Engine container hardening.** Non-root user, a read-only root file system where the platform allows it, a memory-backed spool (section 5.1), a memory limit and a low `MaxConcurrentJobs`, TLS terminated at ingress, ingress limited to the Functions API (section 4), no application secrets in the container, and outbound traffic denied where the platform allows.
- **Health probes.** Request unauthenticated, status-only `/health/live` and `/health/ready` aliases for `/health` and `/ready` from the engine owner. AB#1130 must pin a host version with these routes before deployment, probe them directly within the private environment and verify readiness covers required dependencies. Never put the API key in probe configuration.
- **Secrets.** Document salts and the API key live in Key Vault and are read through managed identities.
- **Authorization.** `[RequireRole]` and ownership scoping on the new upload endpoint, with IDOR tests. Profiles are built only from data the caller may read, the same rule as Plan R's "ids, not data".
- **Validation.** The API validates everything the client validates.
- **Observability.** AB#1129 reserves the statement domain and EventId range in AGENTS.md, registers its `ActivitySource` and centralized `TelemetryMeters` meter in OpenTelemetry and wraps the engine HTTP call in an activity. AB#1127 reuses this instrumentation and emits domain counters through `BusinessEventsInterceptor` when the redacted statement row is saved. Verify crash dump collection is disabled for the API and engine processing these inputs.
- **Accessibility.** WCAG 2.2 AA, the Plan R target: upload progress and errors are announced, keyboard operation works, and focus is visible.
- **Localization.** The API returns stable codes, and the clients translate them through `@raj/i18n`.
- **Script everything.** Define the selected host, registry, Key Vault secret references and image build in Bicep and self-hosted CI.
- **Fictional data only** in tests, spikes and examples.

## 8. Work items (re-scoped 2026-12-18)

| ID | Type | Title |
|---|---|---|
| AB#1124 | Feature (Epic AB#309) | Server-side statement redaction with the Anonymize engine (Plan R) |
| AB#1126 | Task | Spike: host the Anonymize engine server-side |
| AB#1130 | Task | Infra: engine container app, Key Vault salts and API key |
| AB#1129 | Task | API: statement redaction service and engine client (fail closed) |
| AB#1127 | Task (Feature AB#670) | API: statement upload endpoint with server-side redaction |
| AB#1125 | Feature (Epic AB#393) | Server-side PII redaction for AI prompts and attachments |
| AB#1128 | Task | Spike: AI Ask tokenization in the chat pipeline (includes Surface C) |
| AB#1137 | Task | API: server gate that refuses AI Ask attachments (default off) |
| AB#1138 | Task | API: tokenizing chat client for AI Ask (provider-bound copy, fail closed) |

AB#1137 has no dependency and ships first. The spikes AB#1126 and AB#1128 run in parallel. AB#1130 and AB#1129 follow AB#1126, and AB#1127 needs AB#1129. AB#1138 requires both AB#1128's design and a buildable, supported text-engine target from AB#1126 (H2 or H4). AB#648 must not ship tools that read user data until AB#1138 is deployed and verified. AB#670 still carries an Avalonia-era name; Plan R phase R0 re-scopes it.

Before starting each spike or implementation task, reconcile the earlier feature and task checklists with this plan:

- AB#1126: [local hosting findings](../spikes/platform-anonymize-hosting-spike.md) compare H2/H4 migration costs and define candidate route budgets, format checks and equivalent host controls (sections 4 and 5.1). AB#1126 remains open for deployed proof (RAJ owner approval required for an isolated environment and costs) and text target qualification (engine owner supplies H4 or RAJ owner authorizes a separate H2 migration). These findings do not select a host or satisfy the dependency for AB#1130 infrastructure, AB#1129 integration, AB#1127 uploads or AB#1138 tokenization.
- AB#1124, AB#1129 and AB#1127: refuse zero-redaction results even with a notice, and reject all warnings. Spike evidence alone cannot authorize an exception (section 5.1).
- AB#1125, AB#1128 and AB#1138: use section 6.2's full acceptance criteria, including normalized variant matching, scoped history, streaming refusal and no citation exemptions without verified ranges.
- AB#1129 registers the domain; AB#1127 reuses it (section 7). AB#1130 deployment waits for the engine owner to release the host-level `/health/live` and `/health/ready` aliases; the existing short paths alone do not meet the repository gate.

## 9. Risks and open questions

| Risk or question | Mitigation or owner |
|---|---|
| The engine is not production-ready, and its packages come from a plain-HTTP LAN feed with no committed lockfiles | Gate production use on a tagged stable release. Restore only over HTTPS with locked restore against committed lockfiles (section 4, AB#1126). |
| The shipped Dockerfile is not built in CI | Build our own image in CI, pin the base image, and scan it (AB#1126, AB#1130). |
| The current engine lacks the required host-level probe aliases | AB#1130 deployment waits for the engine owner's change (section 7). |
| The hosted API trusts its tenants and does not bound file output | We are its only tenant. Set a memory limit, a low job count and our own size cap. |
| The original reaches our servers | The honest claim in section 5.4. The original is staged temporarily in memory and the engine's spool, is not kept, and tests assert it. Alert on EventId 2706 (spool not deleted) and replace the replica. Zero-redaction results are refused. |
| Container Apps offers no memory-backed volume for the spool | AB#1126 checks the mount. Default: a host with a memory-backed volume; ephemeral disk only as an owner-approved exception (section 5.1). |
| The API buffers request bodies in memory today, and the Functions host may buffer uploads to disk | Exempt the upload route from body capture and stream it (section 4). Block uploads until AB#1126 proves the deployed route meets the storage requirements. |
| A `Y1` plan cannot limit the engine's ingress to our app | Production uses a Functions plan with virtual network integration and a private path to whichever engine host AB#1126 selects. On Container Apps that means an internal environment, with ingress restricted to the Functions integration subnet (section 4). |
| Detection misses PII the server does not know, or text in images | Evaluate on a fictional corpus that mimics real statements. Fail closed on warnings. Decide the keep-or-discard step (section 5.5). |
| A shared salt can link redacted output across users when profiles share entity ids | AB#1129 implements and tests the owner-scoped ids agreed with AB#1130 before the salt decision (section 5.2). |
| AI tools and `AskContext` values reach the model unredacted until AB#1138 ships | The innermost tokenizing client covers every message (section 6.2). Sequencing in sections 6.4 and 8. |
| Restored numbers the model never saw may fail citation checks | AB#1128 measures refusals for addresses and identifiers. Until field-specific restored ranges exist, AB#1138 expects refusal for an uncited house number next to a cited amount. Only after ranges are available may that case pass under section 6.2; never exempt identifiers. |
| Images cannot be redacted, and the multimodal endpoint already forwards them | AB#1137: a server setting, off by default, refuses attachments until AB#1128's decision is implemented (section 6.3). Receipt images follow Plan R section 9, question 4. |
| .NET 11 is a Standard Term Support release | Both .NET 10 and .NET 11 reach end of support in November 2028. Plan the move to .NET 12. |
| The license text still forbids hosted use | Owner decision (section 3). Land the license change before the first production release. |
