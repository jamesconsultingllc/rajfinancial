@inprocess @table-storage-auth @security @nonparallel
Feature: Keyless Table Storage authentication
  The rate-limit and confirmation-token stores keep their connection strings unless a store is
  explicitly switched to the Function App's system-assigned managed identity (AB#674 S1). Startup
  rejects an unsafe or incomplete switch. A keyless store that cannot get a token never falls back to a
  key: the confirmation-token store fails closed and the rate-limit store applies its configured failure policy.

  These scenarios build the real service registrations in process with a synthetic identity, made-up
  endpoints and loopback-only fallback connections: no Functions host starts, no token is acquired and
  the expected paths send no request. A regression onto a fallback connection would target a closed
  loopback port with a synthetic key; the runner's proxy settings are not controlled. They change a
  process-wide environment variable, so they run alone.

  Background:
    Given the workload-identity token file variable is not set

  Rule: A store uses a connection string unless it is explicitly switched to the managed identity

    Scenario: Both stores keep their connection strings by default
      Given both stores use connection strings
      When startup validation runs
      And the stores are resolved
      Then startup succeeds
      And the rate-limit store uses its connection string
      And the confirmation-token store uses its connection string
      And the managed identity is never created

    Scenario Outline: A keyless <store> store uses only its configured endpoint
      Given the <store> store uses the managed identity with a valid endpoint
      When startup validation runs
      And the stores are resolved
      Then startup succeeds
      And the <store> store uses its configured endpoint without creating its table
      And the <store> store looks up no connection string
      And no token is requested

      Examples:
        | store              |
        | rate-limit         |
        | confirmation-token |

    Scenario Outline: Switching the <keyless> store leaves the <other> store on its connection string
      Given the <keyless> store uses the managed identity with a valid endpoint
      And the <other> store uses its connection string
      When startup validation runs
      And the stores are resolved
      Then startup succeeds
      And the <keyless> store uses its configured endpoint without creating its table
      And the <other> store uses its connection string
      And no token is requested

      Examples:
        | keyless            | other              |
        | rate-limit         | confirmation-token |
        | confirmation-token | rate-limit         |

  Rule: Startup rejects an unsafe or incomplete switch without showing configured values

    Scenario Outline: Startup rejects the <store> store configured <problem>
      Given the <store> store is configured <problem>
      When startup validation runs
      Then startup fails on the <store> store's <setting> setting
      And the failure shows no configured value
      And no token is requested

      Examples:
        | store              | problem                                                                 | setting        |
        | rate-limit         | with the managed identity in Development                                | authentication |
        | rate-limit         | with the managed identity and no endpoint                               | endpoint       |
        | rate-limit         | with the managed identity and a SAS endpoint                            | endpoint       |
        | rate-limit         | with an endpoint on the connection-string path                          | endpoint       |
        | rate-limit         | with an unrecognized authentication value                               | authentication |
        | rate-limit         | with the managed identity while the workload-identity token file is set | authentication |
        | confirmation-token | with the managed identity in Development                                | authentication |
        | confirmation-token | with the managed identity and no endpoint                               | endpoint       |
        | confirmation-token | with the managed identity and a SAS endpoint                            | endpoint       |
        | confirmation-token | with an endpoint on the connection-string path                          | endpoint       |
        | confirmation-token | with an unrecognized authentication value                               | authentication |
        | confirmation-token | with the managed identity while the workload-identity token file is set | authentication |

    Scenario: The workload-identity token file variable does not affect connection strings
      Given both stores use connection strings
      And the workload-identity token file variable is set
      When startup validation runs
      And the stores are resolved
      Then startup succeeds
      And the rate-limit store uses its connection string
      And the confirmation-token store uses its connection string

  Rule: A keyless store that cannot get a token never falls back to a key

    Scenario Outline: The keyless rate-limit store applies its <policy> policy when the managed identity cannot issue a token
      Given the rate-limit store uses the managed identity with a valid endpoint
      And the managed identity cannot issue a token
      When a request consumes rate-limit capacity under a <policy> policy
      Then the rate-limit store reports itself unavailable
      And the request is <outcome>
      And the managed identity was asked for a storage token
      And the rate-limit store looks up no connection string
      And only the sanitized token failure is logged

      Examples:
        | policy      | outcome |
        | fail-closed | denied  |
        | fail-open   | allowed |

    Scenario Outline: The keyless confirmation-token store fails closed when a token is <operation> and the managed identity cannot issue one
      Given the confirmation-token store uses the managed identity with a valid endpoint
      And the managed identity cannot issue a token
      When a confirmation token is <operation>
      Then the operation fails because the confirmation-token store is unavailable
      And the failure carries only the sanitized token failure
      And the managed identity was asked for a storage token
      And the confirmation-token store looks up no connection string
      And only the sanitized token failure is logged

      Examples:
        | operation |
        | issued    |
        | claimed   |

    # The rate-limit rows use the fail-closed policy. Under a fail-open policy the refusal lets the request through:
    # TableStorageTokenExchangeTests.A_keyless_rate_limit_store_applies_its_failure_mode_when_the_variable_appears_after_startup.
    Scenario Outline: A keyless <store> store refuses to request a token once the workload-identity token file variable appears
      Given the <store> store uses the managed identity with a valid endpoint
      And startup validation has passed
      And the stores <resolved> been resolved
      And the workload-identity token file variable is set
      When the <store> store is used
      Then the <store> store fails closed with the workload-identity refusal
      And the <store> store looks up no connection string
      And no token is requested

      Examples:
        | store              | resolved     |
        | rate-limit         | have         |
        | confirmation-token | have         |
        | rate-limit         | have not yet |
        | confirmation-token | have not yet |
