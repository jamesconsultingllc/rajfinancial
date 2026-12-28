@api @integration @mcp @security
Feature: MCP endpoint on a running host
    As the API backend
    I want the MCP routes to stay closed unless the host switches the endpoint on
    So that an MCP client reaches nothing by default

    The endpoint is off unless the host runs with Mcp:Enabled=true. The tests learn which host they
    run against from the same setting (Mcp__Enabled in the test shell), and the scenarios of the
    other state are reported as skipped. See README.md.

    Background:
        Given the Functions host is running

    @security @A05
    Scenario Outline: Switched off, an MCP route is not found
        Given the MCP endpoint is switched off
        When I send a "<method>" request to the MCP route "<path>" with <credentials>
        Then the MCP response status should be 404
        And the MCP response body should be empty
        And the MCP response should carry no challenge

        Examples:
            | method | path                                           | credentials  |
            | POST   | /api/mcp                                       | no token     |
            | POST   | /api/mcp                                       | a user token |
            | GET    | /api/mcp                                       | no token     |
            | GET    | /api/mcp                                       | a user token |
            | DELETE | /api/mcp                                       | no token     |
            | DELETE | /api/mcp                                       | a user token |
            | GET    | /api/mcp/.well-known/oauth-protected-resource  | no token     |
            | GET    | /api/mcp/.well-known/oauth-protected-resource  | a user token |

    @security @A07 @localJwtOnly
    Scenario: Switched on, a call without a token is refused with a challenge
        Given the MCP endpoint is switched on
        When I send a "POST" request to the MCP route "/api/mcp" with no token
        Then the MCP response status should be 401
        And the MCP response body should be empty
        And the MCP response challenge should name the resource metadata

    @security @A05 @localJwtOnly
    Scenario: Switched on, the resource metadata is public
        Given the MCP endpoint is switched on
        When I send a "GET" request to the MCP route "/api/mcp/.well-known/oauth-protected-resource" with no token
        Then the MCP response status should be 200
