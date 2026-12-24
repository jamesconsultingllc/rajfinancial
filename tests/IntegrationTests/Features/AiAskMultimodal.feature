@api @ai @safety
Feature: Multimodal AI Ask Endpoint
    As an advisor
    I want to ask text questions without forwarding unredacted files to the model

    Security and validation coverage:
    - OWASP A01:2025 — Broken Access Control (auth + role gate)
    - OWASP A04:2025 — Insecure Design (size and count limits)
    - OWASP A05:2025 — Security Misconfiguration / Input Validation (MIME allow-list)
    - OWASP A06:2025 — Insecure Design (attachment gate, AB#1137): with the
      default configuration (Ai:Safety:Multimodal:AllowAttachments unset = off)
      valid attachments are refused with 422 before anything reaches the model provider.

    The parser still enforces MIME, size and count limits before the gate.
    All local Ask scenarios require a paired loopback chat stub (see README).
    Only the text-only scenarios are excluded from deployed runs.

    Background:
        Given the API is running

    # =========================================================================
    # Authentication Guard (A01)
    # =========================================================================

    @security @A01
    Scenario: Unauthenticated request to multimodal Ask returns 401
        Given I am not authenticated
        When I send a multimodal Ask request with a marked "image/png" attachment
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Authenticated Client role is forbidden from multimodal Ask
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a multimodal Ask request with a marked "image/png" attachment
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
    # Attachment Gate (A06, AB#1137) — attachments are refused by default
    # =========================================================================

    @security @A06
    Scenario Outline: Authorized Advisor attachment is refused while the attachment gate is off
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        And the multimodal Ask Accept header is "<accept>"
        When I send a multimodal Ask request with a marked "<mediaType>" attachment
        Then the response status should be 422
        And the error code should be "AI_ASK_ATTACHMENTS_DISABLED"
        And the refusal contains no question, file name or attachment data

        Examples:
            | mediaType       | accept                   |
            | image/png       | application/json         |
            | application/pdf | application/json         |
            | image/png       | omitted                  |
            | application/pdf | application/x-memorypack |

    @security @A06
    Scenario: The attachment gate also applies to Administrators
        Given I am authenticated as user "admin@rajfinancial.com" with role "Administrator"
        When I send a multimodal Ask request with a marked "image/png" attachment
        Then the response status should be 422
        And the error code should be "AI_ASK_ATTACHMENTS_DISABLED"
        And the refusal contains no question, file name or attachment data

    @smoke @localJwtOnly
    Scenario: An authorized Advisor can still ask a text-only question with the attachment gate off
        Given the ready chat stub confirms the configured local HTTPS Ask port
        And I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with question "What is a budget?" and no attachments
        Then the response status should be 200
        And the multimodal answer addresses "What is a budget?"

    @security @A09 @localJwtOnly
    Scenario: A text-only question rejected by the local chat stub gets a generic JSON error
        Given the ready chat stub confirms the configured local HTTPS Ask port
        And I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with question "Describe the sample file." and no attachments
        Then the response status should be 500
        And the local chat stub rejected the text-only fixture
        And the error code should be "INTERNAL_ERROR"
        And the refusal contains no question, file name or attachment data

    # =========================================================================
    # Malformed Multipart (validation)
    # =========================================================================

    @security @A05 @localJwtOnly
    Scenario: A question with invalid UTF-8 is refused as malformed
        Given the ready chat stub confirms the configured local HTTPS Ask port
        And I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask question with invalid UTF-8
        Then the response status should be 400
        And the error code should be "AI_ASK_MULTIMODAL_MALFORMED_REQUEST"
        And the refusal contains no question, file name or attachment data

    @security @A05
    Scenario: Invalid attachment headers receive a sanitized error
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a malformed attachment header
        Then the response status should be 400
        And the error code should be "AI_ASK_MULTIMODAL_MALFORMED_REQUEST"
        And the refusal contains no question, file name or attachment data

    Scenario: An empty multipart body is rejected as malformed
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a multimodal Ask request with no question and no attachments
        Then the response status should be 400
        And the error code should be "AI_ASK_MULTIMODAL_MALFORMED_REQUEST"
        And the refusal contains no question, file name or attachment data

    Scenario: Multimodal Ask with non-multipart body returns 400
        Given I am authenticated as user "advisor@rajfinancial.com" with role "Advisor"
        When I send a JSON POST to "/api/ai/ask/multimodal" with body "{}"
        Then the response status should be 400
        And the error code should be "AI_ASK_MULTIMODAL_MALFORMED_REQUEST"
        And the refusal contains no question, file name or attachment data

