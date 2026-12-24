@api @entities @trust-update @localJwtOnly
Feature: Trust update validation
    Background:
        Given the API is running

    @security @A01
    Scenario Outline: Invalid metadata cannot reveal another owner's Trust
        Given the update target is a Trust
        When an unrelated advisor submits invalid Trust metadata via <format> for the target and a missing entity
        Then both Trust updates return the same not-found code without validation details
        And the stored update target is unchanged

        Examples:
            | format     |
            | JSON       |
            | MemoryPack |

    @security @A05
    Scenario Outline: Invalid Trust metadata rejects the entire update
        Given the update target is a Trust
        When the owner submits <metadata> via <format>
        Then the Trust update is rejected without changing stored data
        And the Trust update reports the same validation errors as creation

        Examples:
            | metadata               | format     |
            | revocable testamentary | JSON       |
            | undescribed other      | JSON       |
            | grantor income         | JSON       |
            | revocable testamentary | MemoryPack |
            | undescribed other      | MemoryPack |
            | grantor income         | MemoryPack |

    @smoke
    Scenario Outline: Only supplied, applicable metadata is replaced
        Given the update target is a <type>
        When the owner submits <metadata> via <format>
        Then the stored target has the new name and <result> metadata

        Examples:
            | type     | metadata               | format     | result   |
            | Trust    | valid testamentary     | JSON       | updated  |
            | Trust    | valid testamentary     | MemoryPack | updated  |
            | Trust    | described grantor      | MemoryPack | updated  |
            | Trust    | non-grantor income     | JSON       | updated  |
            | Trust    | omitted                | JSON       | original |
            | Trust    | null                   | JSON       | original |
            | Trust    | null                   | MemoryPack | original |
            | Business | revocable testamentary | JSON       | original |
            | Business | grantor income         | MemoryPack | original |
