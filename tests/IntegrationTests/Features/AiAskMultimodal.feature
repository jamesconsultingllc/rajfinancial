@api @ai @safety
Feature: Multimodal AI Ask Endpoint
    As an advisor
    I want to ask the AI assistant questions with attached images or PDFs
    So that the assistant can reason over visual context I provide

    Security and validation coverage:
    - OWASP A01:2025 — Broken Access Control (auth + role gate)
    - OWASP A04:2025 — Insecure Design (size and count limits)
    - OWASP A05:2025 — Security Misconfiguration / Input Validation (MIME allow-list)

    Note: Happy-path routing (chat vs. vision deployment) and citation contract
    are covered by unit tests under `tests/Api.Tests/Services/Ai/Ask/`. This
    feature deliberately covers only the request-boundary failure modes that do
    not depend on a live LLM, so it stays deterministic and provider-agnostic.

    Background:
        Given the API is running

    # =========================================================================
    # Authentication Guard (A01)
    # =========================================================================

    @security @A01
    Scenario: Unauthenticated request to multimodal Ask returns 401
        Given I am not authenticated
        When I send a multimodal Ask request with question "Summarize my portfolio" and no attachments
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Authenticated Client role is forbidden from multimodal Ask
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a multimodal Ask request with question "Summarize my portfolio" and no attachments
        Then the response status should be 403
        And the error code should be "AUTH_FORBIDDEN"

    # =========================================================================
    # MIME Allow-List (A05)
    # =========================================================================

    @security @A05
    Scenario: Disallowed media type returns 415
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with question "What is in this file?" and an attachment of type "application/zip" with 1024 bytes
        Then the response status should be 415
        And the error code should be "AI_ASK_ATTACHMENT_UNSUPPORTED_MEDIA_TYPE"

    # =========================================================================
    # Size & Count Limits (A04)
    # =========================================================================

    @security @A04
    Scenario: Single oversize attachment returns 413
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with question "Read the chart" and an attachment of type "image/png" with 12582912 bytes
        Then the response status should be 413
        And the error code should be "AI_ASK_ATTACHMENT_TOO_LARGE"

    @security @A04
    Scenario: Too many attachments returns 413
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with question "Compare these" and 6 small "image/png" attachments
        Then the response status should be 413
        And the error code should be "AI_ASK_ATTACHMENT_LIMIT_EXCEEDED"

    # =========================================================================
    # Malformed Multipart (validation)
    # =========================================================================

    Scenario: Multimodal Ask with non-multipart body returns 400
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a JSON POST to "/api/ai/ask/multimodal" with body "{}"
        Then the response status should be 400
        And the error code should be "AI_ASK_MULTIMODAL_MALFORMED_REQUEST"
    # Note: the "missing question form part" case is covered by the
    # MultimodalRequestParserTests unit suite (ParseAsync_without_question_returns_400_required).
    # We deliberately do NOT exercise it here because .NET's HttpClient emits an
    # invalid/empty body stream for a parts-less MultipartFormDataContent, which
    # trips a pre-existing IOException in ContentNegotiationMiddleware before
    # the parser ever runs (orthogonal to AB#688).

