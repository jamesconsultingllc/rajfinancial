# AI Compliance Controls Mapping

> **Audience:** auditors (SOC 2, SR 11-7, EU AI Act notified body), internal risk
> & compliance reviewers, engineers building or reviewing AI features.
>
> **Purpose:** trace each external control / standard our AI features must
> answer to → the implementation in this codebase → the evidence (file,
> test, telemetry signal) that demonstrates the control is in place.
>
> **Scope:** the AI tool-calling assistant under parent ADO #393. Web-tier
> controls (OWASP Top 10 web, OWASP WSTG) are covered separately in
> [`AGENTS.md` § Security](../../AGENTS.md#security) and are out of scope here
> except where they intersect with AI-specific risks.
>
> **Honesty disclaimer:** this document records *current implementation
> state*. Items marked **GAP** are known unimplemented controls with a PR
> reference. We do not claim third-party certification (SOC 2 Type II, ISO
> 42001) — this mapping is the engineering substrate that would support such
> an audit, not the audit itself.

---

## 1. Source standards index

| ID | Standard / Framework | Version | Why it applies |
|----|----------------------|---------|----------------|
| **S1** | [OWASP Top 10 for LLM Applications](https://genai.owasp.org/llm-top-10/) | 2025 | LLM-specific application security baseline |
| **S2** | [NIST AI Risk Management Framework (AI RMF 1.0)](https://www.nist.gov/itl/ai-risk-management-framework) + [Generative AI Profile (NIST AI 600-1)](https://nvlpubs.nist.gov/nistpubs/ai/NIST.AI.600-1.pdf) | RMF 1.0 (Jan 2023) + GenAI Profile (Jul 2024) | Voluntary US framework; widely cited by US regulators |
| **S3** | [Microsoft Responsible AI Standard](https://www.microsoft.com/en-us/ai/principles-and-approach) | v2 (2022) | Our chosen platform's first-party guidance |
| **S4** | [ISO/IEC 42001:2023 — AI Management Systems](https://www.iso.org/standard/81230.html) | 2023 | First international AI management-system standard; SOC 2 / ISO 27001 readers expect it |
| **S5** | [Federal Reserve SR 11-7 — Model Risk Management](https://www.federalreserve.gov/supervisionreg/srletters/sr1107.htm) | Apr 2011 (still current guidance) | LLM outputs used in advisor workflows = "models" in the SR 11-7 sense |
| **S6** | [EU AI Act (Regulation 2024/1689)](https://artificialintelligenceact.eu/) | Jul 2024 | Annex III §5(b): credit scoring / financial eligibility = high-risk AI |
| **S7** | [NIST SP 800-53 Rev 5](https://csrc.nist.gov/projects/risk-management/sp800-53-controls/release-search) | Rev 5 (Sep 2020) | Federal control baseline; required for FedRAMP and many enterprise customers |
| **S8** | [Anthropic Tool Use Best Practices](https://docs.anthropic.com/en/docs/build-with-claude/tool-use) + [Responsible Scaling Policy](https://www.anthropic.com/news/anthropics-responsible-scaling-policy) | 2024–2025 | Provider-specific guidance for our default model family |

---

## 2. OWASP LLM Top 10 (2025) — control matrix

| ID | Risk | Implementation | Evidence |
|----|------|----------------|----------|
| **LLM01** | Prompt Injection | System-prompt isolation; tool descriptions are static and never reflect user input verbatim into instructions; entity-scope guard runs *outside* the prompt — a successful injection cannot bypass the IDOR check | `src/Api/Services/Ai/Safety/SafetyAIFunction.cs`; future PR-D synthetic suite |
| **LLM02** | Sensitive Information Disclosure | Per-user entity-scope enforcement on every tool call; tool args & results never logged with PII placeholders (architecture test enforces logger placeholder allowlist — **GAP, see §10**) | `src/Api/Services/Ai/Safety/SafetyAIFunction.cs:155-172`; `tests/Architecture.Tests/AiSafetyArchitectureTests.cs` |
| **LLM03** | Supply Chain | Pinned model + provider versions; `IChatClientProvider` strategy contract; provider capability matrix prevents silent provider downgrade | `src/Api/Services/Ai/Providers/AnthropicChatClientProvider.cs`; `src/Api/Services/Ai/Safety/CapabilityEnforcingChatClient.cs`; PR-A2 |
| **LLM04** | Data & Model Poisoning | We don't fine-tune. Provider model identity is a fixed enum (`AiProviderId`); no user-mutable model name path | `src/Shared/Contracts/Ai/AiProviderId.cs` |
| **LLM05** | Improper Output Handling | Citation validator: every numeric in the answer must match a citation pulled from a tool; unmatched numerics → `422 AI_CITATION_VALIDATION_FAILED`. JSON schema enforced; markdown-fenced JSON allowed but free-text preamble rejected | `src/Api/Services/Ai/Citation/CitationValidatingChatClient.cs`; `src/Api/Services/Ai/Citation/AiCitationValidator.cs`; PR-A3 |
| **LLM06** | Excessive Agency | Read-only tools today (PR-A3.5). Write-tool guard with explicit preview/confirm token protocol — **GAP, scheduled for PR-B**. Until PR-B ships, no `AiToolKind.WritePreview` / `AiToolKind.Confirm` tools are registered (the enum's only non-read kinds; there is no `AiToolKind.Write`) | `src/Api/Services/Ai/Tools/AiToolDescriptor.cs`; `src/Api/Services/Ai/Safety/AiToolKind.cs` |
| **LLM07** | System Prompt Leakage | System prompts never include secrets; entity-scope is enforced server-side, not via prompt instructions; future PR-D will add synthetic "leak the prompt" tests — **GAP** | None yet (planned PR-D) |
| **LLM08** | Vector & Embedding Weaknesses | N/A — no RAG/vector store in scope today |
| **LLM09** | Misinformation | Citation validator + provider capability matrix together force grounded numerics; non-numeric prose is *not* validated (documented limitation) | Same as LLM05 |
| **LLM10** | Unbounded Consumption | Per-user rate limiter (Azure Table Storage backed) on `/api/ai/ask` and all future AI endpoints; `[RateLimitPolicy(AiToolCalling)]` enforced by architecture test | `src/Api/Middleware/RateLimit/RateLimitMiddleware.cs`; `src/Api/Functions/Ai/AiAskFunction.cs:70`; `tests/Architecture.Tests/AiSafetyArchitectureTests.cs::All_Ai_functions_must_carry_AiToolCalling_RateLimitPolicy` |

### 2.1 Tool entity-scope requirements

Every registered AI tool declares an `EntityScopeRequirement`
(`src/Api/Services/Ai/Safety/EntityScopeRequirement.cs`). `SafetyAIFunction`
checks it on every invocation, and `AiConfirmFunction` checks it again when a
confirmation token is redeemed. `AiToolRegistry` validates the declarations at
startup: a preview tool and its confirm tool must declare the same value. It also refuses a tool name that the
provider would not accept (anything but 1 to 64 letters, digits, underscores or
dashes).

| Value | Requirement |
|-------|-------------|
| `Unknown` | Default value. The registry rejects it at startup. |
| `None` | No entity check. Allowed only on `Diagnostic` tools. |
| `RequiresEntityClaim` | The `entity_id` argument must match an `entity_id` claim on the caller. |
| `RequiresHouseholdClaim` | The caller must hold a non-empty `household_id` claim. |
| `CallerOwned` | The tool acts only on the signed-in caller's own records. The caller must be authenticated and have exactly one valid object id (`oid`) that matches the request's caller hash. See below. Only the read-only asset tools (§2.2) use this value; tests list them. |

For `CallerOwned`, the boundary is where the owner comes from. After the check,
the caller's object id is published as a `VerifiedCaller`, and a tool takes the
owner from that value only. It never reads claims, and it never takes an owner
from the model. The registry refuses a tool that does not take a
`VerifiedCaller`. A grant or an administrator role does not widen the scope.

These checks are defense in depth. They do not replace the boundary:

- **Names:** an argument or schema property named like an owner, another person
  or group (for example user, household, member or tenant) or a caller identity
  is rejected, at any nesting level. A list of
  names can never be complete.
- **Closed schema:** at registration, every object in the input schema must set
  `additionalProperties: false`, and every value must have a type.
  `CallerOwnedTool.Create` builds such a schema.
- **Matching arguments:** a call is rejected if it carries an argument that the
  schema does not declare, text where an object or array is declared, or text
  that is itself a JSON object or array.
- **Confirm:** a token can be redeemed only by the caller it was issued to, and
  only if no entity is bound to it.

Each `CallerOwned` tool needs its own tests that a caller who holds a grant on
another person's records, and an administrator, still get only their own records.

Rejections return `AI_ENTITY_SCOPE_VIOLATION` with a fixed message that does
not say why. The reason is one of a fixed set of codes (for example
`caller_owned_forbidden_argument`), never an argument name or value. It is kept
internal: it is in the log, in the `error.type` tag of the safety counters and
in the exception's `ReasonCode`, and not in the response, the answer to the
model or a span. Evidence: `tests/Api.Tests/Services/Ai/Safety/CallerOwnedScopeTests.cs`;
`tests/Architecture.Tests/AiSafetyArchitectureTests.cs::Production_code_names_CallerOwned_only_in_reviewed_files`
and `tests/Architecture.Tests/AssetAiToolsArchitectureTests.cs`.

### 2.2 Read-only asset tools (off by default)

`assets_list` and `assets_summary` are registered only when
`Ai:Tools:Assets:Enabled` is `true`; it is off by default, and no asset tool is
registered without it. The Ask endpoint does not offer tools to the model.

| Control | Implementation |
|---------|----------------|
| Own records only | `CallerOwned`; the owner is the caller's `oid` from the request context. Grants and the administrator role widen nothing. No tool takes a record ID. |
| Data minimization (LLM02) | Allow-listed projection: opaque reference, type, value, dates, counts. No names, descriptions, addresses, notes, institutions, identifiers (masked or not) or custom fields. A unit test pins every returned property. |
| Bounded results (LLM10) | 25 assets per page; fixed-size items with no free text. |
| Bounded work (LLM10) | The database orders (by value, then reference, never by name), pages and adds up; a list reads one page of the columns it returns, and no name, text, metadata or protected column. |
| Bounded tool rounds (LLM10) | At most 5 rounds of tool calls for one chat request; then the model is offered no tools and has to answer. Of the calls in one answer of the model at most 3 run; each further one is answered without running it. This applies to every tool, in `ChatClientFactory`. |
| Unambiguous tool names | A tool name is unique across all scopes, ignoring case; the registry rejects a second use. |
| No excessive agency (LLM06) | Read only; no write tool. |

Evidence: `src/Api/Services/Ai/Tools/Assets/`;
`src/Api/Services/AssetService/AssetValueReader.cs`;
`tests/Api.Tests/Services/Ai/Tools/Assets/AssetAiToolsTests.cs`.

---

### 2.3 MCP endpoint (off by default)

`POST /api/mcp` exports `assets_list` and `assets_summary` to approved MCP
clients. It exists only when `Mcp:Enabled` is `true`; it is off by default, and
moving the MCP C# SDK to 2.5.x is a condition for turning it on. The
contract is in [05-assets-portfolio.md](../features/05-assets-portfolio.md#mcp-endpoint-off-by-default).

| Control | Implementation |
|---------|----------------|
| Own authentication policy | Its own issuer, audience, `Assets.Read` scope and client allow-list; signed-in users only. An incomplete configuration stops the host. |
| Identity bound to one directory | The token's `tid` must equal `EntraExternalId:TenantId`, and the discovery document must name the configured issuer; otherwise nothing runs. |
| Object and function authorization (API1, API5) | The two tools are `CallerOwned`; the principal passed to them holds only the caller's `oid`. Tools are exported by name, never by registration. |
| Data minimization (LLM02) | The projection of section 2.2. |
| No excessive agency (LLM06) | Read only. |
| Resource limits (API4, LLM10) | Rate limit per user and client that fails closed, body cap, time limit, one message per request. |
| Browser and host checks (API8) | `Origin` and host allow-lists; no CORS. |
| Token handling | Read by the admission step only and removed from the request before the protocol layer. |
| Audit, no content | Tool, outcome, duration, caller hash, client ID, protocol date. Never arguments, results or tokens; the protocol library's logging is switched off. Written at Information; the production settings keep that one category at Information. Its arrival in Application Insights is not yet checked. |
| Refusals on record (API8, OWASP A09) | Each has a fixed reason code, with one of its own for a token check that stopped on an unexpected failure. One Warning per refusal once the token's signature is verified; before that (a time-out before the call is admitted included), counted in `mcp.refusals.anonymous.count` and at most one Warning per reason, per minute and instance (those requests are not rate limited). Caller hash and client ID only after the signature is verified; no request text. Rate-limit counters under `McpToolCalling`. |
| Errors that leak nothing (OWASP A10) | A message that cannot be read is an empty 400, and only the exception's type is logged. A failure inside a tool stays the tool's error. |

Evidence: `src/Api/Services/Mcp/`; `tests/Api.Tests/Services/Mcp/McpEndpointTests.cs`;
`tests/Architecture.Tests/McpInvariantsTests.cs`.

## 3. NIST AI RMF + GenAI Profile — control matrix

The full RMF spans Govern / Map / Measure / Manage; this table covers the GenAI
Profile (NIST AI 600-1) risk categories most relevant to our system.

| GenAI Risk | Implementation | Evidence |
|------------|----------------|----------|
| **Confabulation** (hallucinated facts) | Citation validator (LLM05); citation tolerance is bounded, not model-controlled | `src/Api/Services/Ai/Citation/AiCitationValidator.cs` |
| **Information Security** | OWASP LLM02/06 controls plus rate limiter; no tool can read or mutate data outside the caller's tenant | `src/Api/Services/Ai/Safety/SafetyAIFunction.cs` |
| **Information Integrity** | Citation validator; structured output schema enforced | PR-A3 |
| **Value Chain & Component Integration** | Provider capability matrix (PR-A2) — explicit declaration of which model versions support structured output, tool calling, etc. | `src/Api/Services/Ai/Safety/AiProviderCapabilities.cs` |
| **Harmful Bias / Homogenization** | Out-of-scope for v1 — financial calculations are deterministic and citation-grounded; we do not generate free-form judgment text |
| **Data Privacy** | Citation values are passed as `decimal` not free text; PII never appears in metric tags (closed-set tag allowlist — partial GAP per §10) | `src/Shared/Contracts/Ai/AiCitation.cs` |
| **Environmental** | Out-of-scope (provider-side concern) |
| **Human-AI Configuration** | Advisor reviews every AI-produced answer before client delivery; UI surfaces citations alongside numbers; preview/confirm before any write action (PR-B) | UI scope; backend evidence: `AiAnsweredQuestion` DTO carries citations not just answer text |

**Govern function evidence:** this document, [`AGENTS.md`](../../AGENTS.md),
ADO work item hierarchy (#393 → epics → features → tasks).

**Measure function evidence:** OpenTelemetry counters/histograms scoped to
the single AI domain meter `RajFinancial.Api.Ai` (declared in
`ObservabilityDomains.Ai` and exposed via `AiToolTelemetry.Meter`; safety
primitives in `AiSafetyTelemetry` reuse this meter rather than declaring a
new one). LoggerMessage EventIds 8000–8999 are reserved for the AI domain
overall, with 8100–8199 reserved as the safety sub-range. EventId
uniqueness is enforced by architecture test.

---

## 4. Microsoft Responsible AI Standard — principle map

| Principle | How we implement it | Evidence |
|-----------|---------------------|----------|
| **Accountability** | Every tool call carries `caller.subject_hash`, `tool.name`, `outcome` on activity tags; LoggerMessage source-gen guarantees structured logs | `src/Api/Services/Ai/Safety/AiSafetyTelemetry.cs`; `src/Api/Services/Ai/Safety/CallerSubjectHasher.cs` |
| **Reliability & Safety** | Capability gating, citation validation, fail-closed streaming | PR-A2 / PR-A3 |
| **Privacy & Security** | Per-tenant isolation; rate limiter; no PII in metric tags (allowlist enforcement is partial GAP) | `src/Api/Services/Ai/Safety/SafetyAIFunction.cs`; PR-B1 rate-limit |
| **Inclusiveness** | Web tier WCAG 2.1 AA (separate concern, see AGENTS.md §Accessibility) | Out of scope here |
| **Transparency** | Citations returned with every answered question; `AiAnsweredQuestion` DTO is JSON-only and human-readable | `src/Shared/Contracts/Ai/AiAnsweredQuestion.cs` |
| **Fairness** | Out-of-scope for v1; we do not produce credit decisions or demographic analyses |

---

## 5. ISO/IEC 42001:2023 — selected controls

ISO 42001 defines an *AI Management System*; full conformance requires
documented policy, internal audits, and management review. We map the
engineering-controllable subset here.

| ISO 42001 Annex A control | Implementation | Evidence |
|---------------------------|----------------|----------|
| **A.6.1.2 AI risk assessment** | Risk register lives in this document (§9), in PR discussion threads, and in ADO work-item descriptions / acceptance criteria | This file; PR #111 / #112 / #113 review threads; ADO #649, #654, #661 |
| **A.6.2.6 Resource documentation** | Provider/model identity is enum + capability matrix; pinned NuGet versions | `src/Api/Services/Ai/Safety/AiProviderCapabilities.cs`; `Directory.Packages.props` |
| **A.6.2.8 Data quality for AI systems** | Citations carry typed `decimal value`, `unit`, `scale`, `tolerance` — not free-text numbers | `src/Shared/Contracts/Ai/AiCitation.cs` |
| **A.7.4 Human oversight** | Read-only today (advisor reviews answers); preview/confirm protocol planned for write tools (PR-B) | PR-B (GAP) |
| **A.8.4 Reporting concerns** | Internal: ADO. External: TBD — **GAP**, will need an externally documented contact path before any production deploy that serves end-clients | ADO; external TBD |
| **A.10.4 Use of system & data** | Rate limiter caps per-user tool calls; tool registry is immutable post-DI-build (architecture test enforces) | `src/Api/Services/Ai/Tools/AiToolRegistry.cs` |

---

## 6. Federal Reserve SR 11-7 — model risk management

SR 11-7 is principles-based. Banks/FIs treat it as the de-facto bar for any
"model used in business decision-making." LLMs producing advisor-facing
answers qualify.

| SR 11-7 element | Implementation | Evidence |
|-----------------|----------------|----------|
| **Model documentation** | Provider matrix, this document, plan files in `docs/plans/` | This file; `docs/plans/` |
| **Independent validation** | Architecture tests run independently of feature code; AI BDD coverage is a planned GAP (no `tests/IntegrationTests/Features/Ai/` scenarios exist yet — current AI coverage is xUnit + architecture tests) | `tests/Architecture.Tests/AiSafetyArchitectureTests.cs`; AI BDD scenarios planned (see §10) |
| **Ongoing monitoring** | LoggerMessage EventIds for citation-validation rejection (`8101`), provider-capability rejection (`8102`), entity-scope violation (`8103`), streaming-rejected fail-closed (`8108`); over-quota rate-limit rejection (`5100`) and store-unavailable fail-closed rejection (`5101`); OTEL → Application Insights | `src/Api/Services/Ai/Citation/CitationValidatingChatClient.Logging.cs`; `src/Api/Services/Ai/Safety/AiSafetyTelemetry.cs`; `src/Api/Services/Ai/Safety/CapabilityEnforcingChatClient.Logging.cs`; `src/Api/Middleware/RateLimit/RateLimitMiddleware.Logging.cs` |
| **Outcomes analysis** | Citation rejection counter is the canary; failure-rate alert — **GAP**, alert rule not yet authored | Planned post-PR-D |
| **Challenger testing** | Synthetic AC7 attacker-style suite — **GAP, scheduled for PR-D** | Planned PR-D |
| **Model inventory** | `AiProviderId` enum + capability matrix is the canonical inventory | `src/Shared/Contracts/Ai/AiProviderId.cs` |

---

## 7. EU AI Act — high-risk AI obligations

If this product is sold into the EU and used for credit-scoring or financial
eligibility, it is **high-risk AI** under Annex III §5(b) and the obligations
in Articles 9–15 attach. This is the controllable engineering subset.

| Article | Obligation | Implementation | Evidence |
|---------|------------|----------------|----------|
| **Art. 9** Risk management system | This document plus per-PR rubber-duck reviews | This file |
| **Art. 10** Data governance | We do not train on user data; provider data-handling per Anthropic terms (link from this doc — **GAP**) | Anthropic DPA — link TBD |
| **Art. 12** Logging | Structured EventId-tagged logs with retention via Application Insights; AI-safety EventId range 8000–8999 reserved | `src/Api/Configuration/ObservabilityDomains.cs` |
| **Art. 13** Transparency | Citations returned with every answer; UI surfaces them — **frontend GAP**, evidence depends on UI work | `AiAnsweredQuestion` DTO; UI TBD |
| **Art. 14** Human oversight | Advisor-in-the-loop today; preview/confirm for writes (PR-B) | PR-B (GAP) |
| **Art. 15** Accuracy, robustness, cybersecurity | Citation validator; rate limiter; provider capability matrix | PR-A2 / PR-A3 / B1 rate-limit |

---

## 8. NIST SP 800-53 Rev 5 — selected controls

| Control | Title | Implementation | Evidence |
|---------|-------|----------------|----------|
| **AC-3** | Access Enforcement | `[RequireRole(Advisor, Administrator)]` on every AI endpoint; entity-scope guard on every tool | `src/Api/Functions/Ai/AiAskFunction.cs:45`; `src/Api/Services/Ai/Safety/SafetyAIFunction.cs` |
| **AC-6** | Least Privilege | Tool registry is immutable; tools are scoped to read or write (write blocked until PR-B); per-user entity scope | `src/Api/Services/Ai/Tools/AiToolRegistry.cs` |
| **AU-2** | Event Logging | LoggerMessage source-gen with reserved EventId ranges; OpenTelemetry tracing for every external boundary | `src/Api/Services/Ai/Safety/CapabilityEnforcingChatClient.cs`; `src/Api/Services/Ai/Citation/CitationValidatingChatClient.cs` |
| **SI-10** | Information Input Validation | FluentValidation on every request DTO; citation validator on every response | `src/Api/Validators/AiAskRequestValidator.cs`; PR-A3 |
| **SI-11** | Error Handling | Structured `ApiError` responses; no stack traces on 4xx/5xx; logger never receives raw answer text | `src/Api/Middleware/Exceptions/ExceptionMiddleware.cs` |
| **SC-12** | Cryptographic Key Establishment | Provider API keys via Key Vault; never in source; secret-scanning hook prevents accidental commit | `.claude/hooks/block-secrets.js`; Key Vault refs in `local.settings.example.json` |

---

## 9. Risk register

Active risks for the AI subsystem. Each row links to its mitigation or open PR.

| # | Risk | Likelihood | Impact | Mitigation | Status |
|---|------|------------|--------|------------|--------|
| R1 | Tool returns another tenant's data (IDOR) | Low | Critical | `SafetyAIFunction` entity-scope guard + architecture test that every tool be `Kind = AiToolCalling` | Mitigated (PR-A1) |
| R2 | Provider silently swapped to a model lacking structured output → hallucinated JSON | Medium | High | `CapabilityEnforcingChatClient` capability matrix; closed-set provider enum | Mitigated (PR-A2) |
| R3 | Numeric hallucination in answer | High | High | Citation validator (PR-A3) covers digit-form / decimal / currency / percent numerics; PR-A4 adds the digit-form prompt directive nudging models toward `12000` over `twelve thousand` so the validator's existing canonicalization actually catches output | Mitigated for digit-form numerics (PR-A3 + PR-A4); spelled-out numerics still open (future) |
| R4 | Streaming response bypasses citation validator | Medium | High | Streaming fail-closed; `GetStreamingResponseAsync` throws `AI_STREAMING_NOT_SUPPORTED` | Mitigated (PR-A3) |
| R5 | Bypass-citation sentinel flag leaks into request from React client | Low | Critical | Architecture test `BypassCitationValidationKey_is_only_referenced_from_Services_Ai_namespace` confirms only `RajFinancial.Api.Services.Ai.*` references the constant | Mitigated (PR-A4) |
| R6 | LLM tool call abuse / runaway cost | High | Medium | Per-user rate limiter (B1); `[RateLimitPolicy(AiToolCalling)]` arch-test enforced | Mitigated (B1 + PR-A3.5) |
| R7 | LLM proposes a destructive action without explicit user confirmation | High (when write tools land) | Critical | Preview/confirm token protocol — **GAP, scheduled for PR-B** | Open |
| R8 | Synthetic adversarial scenarios not exercised in CI | Medium | Medium | Synthetic AC7 suite — **GAP, scheduled for PR-D** | Open |
| R9 | Logger placeholder accidentally interpolates raw answer text or PII | Medium | High | Architecture test `Ai_domain_LoggerMessage_placeholders_must_be_in_allowlist` scans `[LoggerMessage]` `Message` templates in the AI domain against an explicit placeholder allowlist | Mitigated (PR-A4) |
| R10 | Metric tag accidentally carries unbounded cardinality (`user.id`, model name) | Medium | Medium | Architecture test `Ai_safety_metric_tag_names_must_not_be_string_literals` enforces the closed-set tag allowlist on AI safety metrics | Mitigated (PR-A4) |

---

## 10. Known gaps (and where they close)

| Gap | Source control(s) it weakens | Closes in |
|-----|-------------------------------|-----------|
| AI BDD scenarios under `tests/IntegrationTests/Features/Ai/` (no AI scenarios exist today; SR 11-7 independent validation currently rests on architecture + xUnit tests only) | SR 11-7 independent validation, NIST RMF Measure | PR-D / future |
| Spelled-out numerics (R3) — `twelve thousand`, `2.5 billion` written as words | LLM05/09 | Future (out of train scope) |
| BDD rate-limit scenario on `/api/ai/ask` | LLM10, AGENTS.md test gate | PR-D / future |
| Write-tool preview/confirm protocol (R7) | LLM06, ISO 42001 A.7.4, EU AI Act Art.14 | PR-B |
| `IConfirmationTokenStore` (Table Storage) | LLM06 | PR-B |
| Synthetic AC7 adversarial suite (R8) | NIST RMF "Measure", SR 11-7 challenger testing | PR-D |
| AC8 bypass-counter cross-cuts | NIST RMF "Measure" | PR-D |
| External "report a concern" contact path | ISO 42001 A.8.4, EU AI Act Art.16 | Pre-prod onboarding (separate work) |
| Anthropic DPA / data-handling link | EU AI Act Art.10 | Pre-prod onboarding |
| Application Insights alert on citation-rejection rate | SR 11-7 outcomes analysis | Post-PR-D ops work |

---

## 11. PR → control reverse index

| PR / Slice | Status | Closes (control IDs) |
|------------|--------|----------------------|
| **B1 rate-limit** (PR #108) | merged to train | LLM10, NIST AC-6, R6 |
| **PR-A1** (#111) entity-scope on tools | merged to train | LLM02, NIST AC-3, R1 |
| **PR-A2** (#112) provider capability matrix | merged to train | LLM03, NIST RMF Value-Chain, R2 |
| **PR-A3** (#113) citation validator | merged to train | LLM05, LLM09, NIST SI-10, R3, R4 |
| **PR-A3.5** (#114) `POST /api/ai/ask` endpoint | merged to train | EU AI Act Art.13 surface, AGENTS.md endpoint contract |
| **PR-A4** (this PR) JsonMode retry + numerics directive + arch tests (placeholder allowlist, metric-tag closed-set, bypass-flag namespace) | in flight | R5, R9, R10, plus R3 (extended) |
| **PR-B** preview/confirm token protocol | not started | LLM06, ISO 42001 A.7.4, EU AI Act Art.14, R7 |
| **PR-D** synthetic AC7 + AC8 cross-cuts | not started | NIST RMF Measure, SR 11-7 challenger, R8 |

---

## 12. Maintenance

- **When opening any AI-feature PR:** add a row (or update existing rows) in
  the relevant control table linking to the new file paths / tests.
- **When updating a source standard's version:** bump the row in §1 and review
  every table for control-ID renumbering.
- **When closing a gap from §10:** move the line into the corresponding
  control row in §2–§8 and check the row's evidence link.
- **When discovering a new risk:** add a row to §9 and a corresponding entry
  in §10 if not yet mitigated.

This document is intentionally a single file (no split-by-source) so a reader
can `Ctrl-F` a control ID and see the implementation in one place.
