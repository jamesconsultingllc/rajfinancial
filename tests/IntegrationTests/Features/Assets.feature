@api @assets @security
Feature: Asset CRUD Operations
    As an authenticated user
    I want to create, read, update, and delete my financial assets
    So that I can manage my asset portfolio

    Security coverage:
    - OWASP A01:2025 - Broken Access Control (IDOR prevention)
    - OWASP A07:2025 - Authentication Failures

    The three-tier authorization check evaluates in order:
    1. Resource Owner — is the requesting user the asset owner?
    2. Data Access Grant — does the user hold a valid grant for the asset category?
    3. Administrator — does the user have the Administrator role?

    Background:
        Given the API is running

    # =========================================================================
    # Authentication Guard
    # =========================================================================

    @security @A01
    Scenario: Unauthenticated request to list assets returns 401
        Given I am not authenticated
        When I send a GET request to "/api/assets"
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Unauthenticated request to create asset returns 401
        Given I am not authenticated
        When I send a POST request to "/api/assets" with an empty body
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Unauthenticated request to get asset by ID returns 401
        Given I am not authenticated
        When I send a GET request to "/api/assets/00000000-0000-0000-0000-000000000001"
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Unauthenticated request to update asset returns 401
        Given I am not authenticated
        When I send a PUT request to "/api/assets/00000000-0000-0000-0000-000000000001" with an empty body
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01
    Scenario: Unauthenticated request to delete asset returns 401
        Given I am not authenticated
        When I send a DELETE request to "/api/assets/00000000-0000-0000-0000-000000000001"
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    # =========================================================================
    # POST /api/assets — Create Asset
    # =========================================================================

    @smoke
    Scenario: Create a new asset with required fields only
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create an asset with the following details:
            | Name         | Type       | CurrentValue |
            | Family Home  | RealEstate | 450000       |
        Then the response status should be 201
        And the response should contain the asset name "Family Home"
        And the response should contain the asset type "RealEstate"

    Scenario: Create a new asset with all optional fields
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create an asset with the following details:
            | Name           | Type       | CurrentValue | PurchasePrice | Description             | Location           | InstitutionName |
            | Rental Property| RealEstate | 325000       | 280000        | 3BR rental in downtown  | 123 Main St, NY    | Test Bank       |
        Then the response status should be 201
        And the response should contain the asset name "Rental Property"

    Scenario: Create asset with invalid data returns 400
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create an asset with the following details:
            | Name | Type       | CurrentValue |
            |      | RealEstate | 450000       |
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"

    Scenario: Create asset with negative current value returns 400
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create an asset with the following details:
            | Name       | Type       | CurrentValue |
            | Bad Asset  | RealEstate | -1000        |
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"

    # =========================================================================
    # GET /api/assets — List Assets
    # =========================================================================

    @smoke
    Scenario: Owner retrieves their own assets
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created the following assets:
            | Name        | Type       | CurrentValue |
            | Family Home | RealEstate | 450000       |
            | Tesla Model | Vehicle    | 65000        |
        When I send a GET request to "/api/assets"
        Then the response status should be 200
        And the response should contain 2 assets

    Scenario: Filter assets by type
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created the following assets:
            | Name        | Type       | CurrentValue |
            | Family Home | RealEstate | 450000       |
            | Tesla Model | Vehicle    | 65000        |
        When I send a GET request to "/api/assets?type=RealEstate"
        Then the response status should be 200
        And all returned assets should have type "RealEstate"

    Scenario: Disposed assets are excluded by default
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have an asset "Old Car" that has been disposed
        When I read every page of "/api/assets"
        Then the response should not contain asset "Old Car"

    Scenario: Include disposed assets with query parameter
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have an asset "Old Car" that has been disposed
        When I read every page of "/api/assets?disposed=all"
        Then the response should contain asset "Old Car"

    @localJwtOnly
    Scenario Outline: The list is read page by page: <Query>
        Given I am authenticated as a new user
        And I have created the following assets:
            | Name  | Type       | CurrentValue |
            | Same  | Vehicle    | 1            |
            | Zulu  | Vehicle    | 2            |
            | Same  | RealEstate | 3            |
            | Alpha | Vehicle    | 4            |
            | Gone  | Vehicle    | 5            |
        And I have disposed of asset "Gone"
        When I read every page of "/api/assets<Query>"
        Then the assets should be "<Names>" in this order

        Examples:
            | Query                               | Names                          |
            | ?limit=1                            | Alpha, Same, Same, Zulu        |
            | ?limit=2&sort=-name                 | Zulu, Same, Same, Alpha        |
            | ?limit=1&sort=value                 | Same, Zulu, Same, Alpha        |
            | ?limit=3&sort=-value                | Alpha, Same, Zulu, Same        |
            | ?limit=2&disposed=all               | Alpha, Gone, Same, Same, Zulu  |
            | ?limit=2&disposed=true              | Gone                           |
            | ?limit=2&disposed=false&type=Vehicle | Alpha, Same, Zulu             |
            | ?limit=2&type=RealEstate,Vehicle     | Alpha, Same, Same, Zulu       |
            | ?limit=2&type=RealEstate,RealEstate  | Same                          |

    @localJwtOnly
    Scenario: A cursor cannot be used after its asset has changed
        Given I am authenticated as a new user
        And I have created an asset "Bravo" of type "Vehicle" worth 1
        And I have created an asset "Alpha" of type "Vehicle" worth 1
        When I send a GET request to "/api/assets?limit=1"
        Then the assets should be "Alpha" in this order
        And there should be a next page
        When I request the next page of "/api/assets?limit=1"
        Then the assets should be "Bravo" in this order
        And there should be no next page
        When I send a GET request to "/api/assets?limit=1"
        And I change the last asset and request the next page of "/api/assets?limit=1"
        Then the response status should be 400
        And the error code should be "ASSET_CURSOR_INVALID"

    @localJwtOnly
    Scenario: A cursor cannot be used with another sort
        Given I am authenticated as a new user
        And I have created an asset "Bravo" of type "Vehicle" worth 1
        And I have created an asset "Alpha" of type "Vehicle" worth 2
        When I send a GET request to "/api/assets?limit=1&sort=value"
        And I request the next page of "/api/assets?limit=1&sort=-value"
        Then the response status should be 400
        And the error code should be "ASSET_CURSOR_INVALID"

    Scenario Outline: The list refuses a query it does not support: <Query>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a GET request to "/api/assets<Query>"
        Then the response status should be 400
        And the error code should be "<Code>"

        Examples:
            | Query                 | Code                          |
            | ?includeDisposed=true | ASSET_QUERY_PARAMETER_UNKNOWN |
            | ?disposed=maybe       | ASSET_QUERY_VALUE_INVALID     |
            | ?type=Spaceship       | ASSET_QUERY_VALUE_INVALID     |
            | ?type=Vehicle,        | ASSET_QUERY_VALUE_INVALID     |
            | ?sort=currentValue    | ASSET_QUERY_VALUE_INVALID     |
            | ?limit=0              | ASSET_QUERY_VALUE_INVALID     |
            | ?limit=201            | ASSET_QUERY_VALUE_INVALID     |
            | ?limit=1&limit=2      | ASSET_QUERY_VALUE_INVALID     |
            | ?ownerUserId=me       | ASSET_QUERY_VALUE_INVALID     |
            | ?cursor=              | ASSET_QUERY_VALUE_INVALID     |
            | ?cursor=made-up       | ASSET_CURSOR_INVALID          |

    # =========================================================================
    # GET /api/assets/summary — Counts and Totals
    # =========================================================================

    @localJwtOnly
    Scenario: The summary adds up active assets and counts disposed assets separately
        Given I am authenticated as a new user
        And I have created the following assets:
            | Name | Type       | CurrentValue |
            | A    | Vehicle    | 0.1          |
            | B    | Vehicle    | 0.2          |
            | C    | RealEstate | 450000       |
            | Gone | Vehicle    | 5000         |
        And I have disposed of asset "Gone"
        When I send a GET request to "/api/assets/summary"
        Then the response status should be 200
        And the response should be this JSON:
            """
            {"totalValue":450000.3,"totalAssets":3,"disposedAssets":1,"byType":[{"type":"RealEstate","count":1,"totalValue":450000},{"type":"Vehicle","count":2,"totalValue":0.3}]}
            """

    @security @A01
    Scenario: The summary needs a signed-in user
        Given I am not authenticated
        When I send a GET request to "/api/assets/summary"
        Then the response status should be 401

    Scenario: The summary refuses a query it does not support
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a GET request to "/api/assets/summary?type=Vehicle"
        Then the response status should be 400
        And the error code should be "ASSET_QUERY_PARAMETER_UNKNOWN"

    @security @A01 @idor @localJwtOnly
    Scenario Outline: <Caller> gets <Status> for the list and the summary of another user
        Given user "owner@rajfinancial.com" has assets
        And I am authenticated as user "<Email>" with role "<Role>"
        And I have <Access> to the assets of "owner@rajfinancial.com"
        When I send a GET request to "/api/assets?limit=1&ownerUserId={ownerUserId}"
        Then the response status should be <Status>
        When I send a GET request to "/api/assets/summary?ownerUserId={ownerUserId}"
        Then the response status should be <Status>

        Examples:
            | Caller              | Email                  | Role          | Access            | Status |
            | Another user        | other@rajfinancial.com | Client        | no access         | 404    |
            | A read-only grantee | other@rajfinancial.com | Client        | a read-only grant | 200    |
            | A full grantee      | other@rajfinancial.com | Client        | a full grant      | 200    |
            | An administrator    | admin@rajfinancial.com | Administrator | the role's access | 200    |

    # =========================================================================
    # GET /api/assets/{id} — Get Asset By ID
    # =========================================================================

    @smoke
    Scenario: Owner retrieves asset detail by ID
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Family Home" of type "RealEstate" worth 450000
        When I request the asset by its ID
        Then the response status should be 200
        And the response should contain the asset name "Family Home"
        And the response should include depreciation details
        And the response should include beneficiary information

    Scenario: Request asset with invalid GUID returns 400
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a GET request to "/api/assets/not-a-guid"
        Then the response status should be 400

    Scenario: Request non-existent asset returns 404
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a GET request to "/api/assets/00000000-0000-0000-0000-000000000099"
        Then the response status should be 404

    # =========================================================================
    # PUT /api/assets/{id} — Update Asset
    # =========================================================================

    @smoke
    Scenario: Owner updates their asset
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Family Home" of type "RealEstate" worth 450000
        When I update the asset with the following details:
            | Name                | Type       | CurrentValue |
            | Family Home Updated | RealEstate | 475000       |
        Then the response status should be 200
        And the response should contain the asset name "Family Home Updated"
        And the response should contain current value 475000

    Scenario: Update asset with invalid data returns 400
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Family Home" of type "RealEstate" worth 450000
        When I update the asset with the following details:
            | Name | Type       | CurrentValue |
            |      | RealEstate | 475000       |
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"

    Scenario: Update non-existent asset returns 404
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a PUT request to "/api/assets/00000000-0000-0000-0000-000000000099" with:
            | Name       | Type       | CurrentValue |
            | Not Found  | RealEstate | 100000       |
        Then the response status should be 404

    # =========================================================================
    # DELETE /api/assets/{id} — Delete Asset
    # =========================================================================

    @smoke
    Scenario: Owner deletes their asset
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Temp Asset" of type "Vehicle" worth 15000
        When I delete the asset by its ID
        Then the response status should be 204

    Scenario: Delete non-existent asset returns 404
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I send a DELETE request to "/api/assets/00000000-0000-0000-0000-000000000099"
        Then the response status should be 404

    # =========================================================================
    # IDOR Prevention — Cross-User Access
    # =========================================================================

    @security @A01 @idor @localJwtOnly
    Scenario: User cannot list another user's assets without a grant
        Given I am authenticated as user "other@rajfinancial.com" with role "Client"
        And user "owner@rajfinancial.com" has assets
        When I send a GET request to "/api/assets?ownerUserId={ownerUserId}"
        Then access should be denied by the service tier

    @security @A01 @idor @localJwtOnly
    Scenario: User cannot access another user's asset by ID without a grant
        Given I am authenticated as user "other@rajfinancial.com" with role "Client"
        And user "owner@rajfinancial.com" has an asset with a known ID
        When I request that asset by ID
        Then access should be denied by the service tier

    @security @A01 @localJwtOnly
    Scenario: Administrator can access any user's assets
        Given I am authenticated as user "admin@rajfinancial.com" with role "Administrator"
        And user "owner@rajfinancial.com" has assets
        When I send a GET request to "/api/assets?ownerUserId={ownerUserId}"
        Then the response status should be 200

    # =========================================================================
    # Type details (metadata)
    # =========================================================================

    Scenario Outline: Type details of a <Type> asset are stored and returned
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "<Type>" asset with metadata <Metadata>
        Then the response status should be 201
        And the response should contain the metadata <Metadata>
        And the asset detail should contain the metadata <Metadata>
        And the asset list should contain the metadata <Metadata>

        Examples:
            | Type                 | Metadata                                                                                                                                                                   |
            | Vehicle              | {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024,"licensePlate":"TEST-1"}                                                                               |
            | RealEstate           | {"type":"RealEstate","address":"1 Test Street","city":"Sampleville","state":"TX","zipCode":"00000","country":"US","propertyType":"SingleFamily","lotSizeAcres":0.25}       |
            | Investment           | {"type":"Investment","accountType":"Individual","holdings":[{"ticker":"TEST","holdingType":"Stocks","shares":1.5}]}                                                        |
            | Retirement           | {"type":"Retirement","accountType":"RothIra","employerMatchTiers":[{"matchPercent":100,"onFirst":3}],"vestingPercent":60}                                                  |
            | BankAccount          | {"type":"BankAccount","bankAccountType":"Savings","apy":4.5,"isJointAccount":false}                                                                                        |
            | Insurance            | {"type":"Insurance","policyType":"WholeLife","deathBenefit":250000,"premiumFrequency":"SemiAnnually","riders":[{"riderType":"Other","name":"Test rider"}]}                 |
            | Business             | {"type":"Business","entityType":"Partnership","ownershipPercent":33.3,"registrations":[{"state":"DE","isFormationState":true}]}                                            |
            | PersonalProperty     | {"type":"PersonalProperty","category":"Jewelry","condition":"Good","serialNumber":"TEST-1"}                                                                                |
            | Collectible          | {"type":"Collectible","category":"Coins","grade":"MS-70","certificationNumber":"TEST-2"}                                                                                   |
            | Cryptocurrency       | {"type":"Cryptocurrency","walletType":"HardwareWallet","holdings":[{"coinSymbol":"TST","quantity":0.5}]}                                                                   |
            | IntellectualProperty | {"type":"IntellectualProperty","ipType":"Patent","filingDate":"2025-03-14T00:00:00Z","status":"Pending"}                                                                   |
            | Other                | {"type":"Other","category":"Sample","customFields":[{"key":"Shelf","value":"B4"}]}                                                                                         |

    Scenario: Changing the asset type replaces the type details
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "Vehicle" worth 1000
        When I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":1000,"metadata":{"type":"BankAccount","bankAccountType":"Checking"}}
            """
        Then the response status should be 200
        And the asset detail should contain the metadata {"type":"BankAccount","bankAccountType":"Checking"}

    Scenario: Type details stay when an update leaves them out
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "Vehicle" asset with metadata {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024,"licensePlate":"TEST-1"}
        And I update the asset with this body:
            """
            {"name":"Renamed","type":"Vehicle","currentValue":2000}
            """
        Then the response status should be 200
        And the asset detail should contain the metadata {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024,"licensePlate":"TEST-1"}
        When I update the asset with this body:
            """
            {"name":"Renamed","type":"Vehicle","currentValue":2000,"depreciationMethod":"StraightLine","usefulLifeMonths":60}
            """
        Then the response status should be 200
        And the asset detail should contain the metadata {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024,"licensePlate":"TEST-1"}
        When I update the asset with this body:
            """
            {"name":"Renamed","type":"Vehicle","currentValue":2000}
            """
        Then the response status should be 200
        And the asset detail should contain the metadata {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024,"licensePlate":"TEST-1"}
        When I update the asset with this body:
            """
            {"name":"Renamed","type":"Vehicle","currentValue":2000,"metadata":{"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024}}
            """
        Then the response status should be 200
        And the asset detail should contain the metadata {"type":"Vehicle","make":"Test Motors","model":"Sample","year":2024}

    Scenario Outline: Type details that do not fit are refused: <Case>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "Vehicle" asset with metadata <Metadata>
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"
        And the response should not contain the text "TESTV1N0000123456"

        Examples:
            | Case                  | Metadata                                                                                     |
            | another type          | {"type":"BankAccount","bankAccountType":"Savings"}                                           |
            | unknown type          | {"type":"Spaceship","make":"Test"}                                                           |
            | missing type          | {"make":"Test","model":"Sample","year":2024}                                                 |
            | missing required part | {"type":"Vehicle","make":"Test"}                                                             |
            | VIN in the metadata   | {"type":"Vehicle","make":"Test","model":"Sample","year":2024,"vin":"TESTV1N0000123456"}      |
            | year out of range     | {"type":"Vehicle","make":"Test","model":"Sample","year":24}                                  |

    # =========================================================================
    # Protected values
    # =========================================================================

    @security @A01
    Scenario Outline: The owner sees only the masked <Field>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "<Type>" asset with the <Field> "<Value>"
        Then the response status should be 201
        And the <Field> should be shown as "<Masked>"
        And the response should not contain the text "<Value>"
        When I request the asset by its ID
        Then the <Field> should be shown as "<Masked>"
        And the response should not contain the text "<Value>"
        When I send a GET request to "/api/assets"
        Then the <Field> should be shown as "<Masked>"
        And the response should not contain the text "<Value>"

        Examples:
            | Type        | Field         | Value             | Masked            |
            | BankAccount | accountNumber | TEST-0000-1234    | ••••1234          |
            | Insurance   | accountNumber | TQZX              | ••••              |
            | BankAccount | routingNumber | 123456780         | ••••6780          |
            | Business    | ein           | 00-0001234        | ••••1234          |
            | Vehicle     | vin           | TESTV1N0000123456 | •••••••••••123456 |

    # A local host answers in MemoryPack only with Serialization__PreferMemoryPackInDevelopment=true.
    @security @A01
    Scenario: The binary response format carries only the masked value
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "Vehicle" asset with the vin "TESTV1N0000123456"
        And I request the asset by its ID in the binary format
        Then the response status should be 200
        And the response should contain the text "•••••••••••123456"
        And the response should not contain the text "TESTV1N0000123456"

    @security @A01 @localJwtOnly
    Scenario Outline: <Caller> sees only the masked account number of another user
        Given user "owner@rajfinancial.com" has a bank account with the account number "TEST-0000-1234"
        And I am authenticated as user "<Email>" with role "<Role>"
        And I have <Access> to the assets of "owner@rajfinancial.com"
        When I request that asset by ID
        Then the response status should be 200
        And the accountNumber should be shown as "••••1234"
        And the response should not contain the text "TEST-0000-1234"
        When I send a GET request to "/api/assets?ownerUserId={ownerUserId}"
        Then the response status should be 200
        And the accountNumber should be shown as "••••1234"
        And the response should not contain the text "TEST-0000-1234"

        Examples:
            | Caller           | Email                  | Role          | Access            |
            | A grantee        | other@rajfinancial.com | Client        | a full grant      |
            | An administrator | admin@rajfinancial.com | Administrator | the role's access |

    @security
    Scenario: A protected value is kept, replaced and cleared
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "BankAccount" asset with the accountNumber "TEST-0000-1234"
        And I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":2000}
            """
        Then the response status should be 200
        And the accountNumber should be shown as "••••1234"
        When I send the asset detail back as an update
        Then the response status should be 200
        And the accountNumber should be shown as "••••1234"
        And the stored accountNumber should be "TEST-0000-1234"
        When I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":2000,"sensitive":{"accountNumber":{"op":"replace","value":"TEST-0000-5678"},"routingNumber":{"op":"keep"}}}
            """
        Then the response status should be 200
        And the accountNumber should be shown as "••••5678"
        And the stored accountNumber should be "TEST-0000-5678"
        When I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":2000,"sensitive":{"accountNumber":{"op":"clear"}}}
            """
        Then the response status should be 200
        And the accountNumber should have no value

    @security
    Scenario Outline: A protected value outside the sensitive block is refused: <Member>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "BankAccount" asset with the accountNumber "TEST-0000-1234"
        And I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":2000,"<Member>":"TEST-0000-9999"}
            """
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"
        And the response should contain the text "<Field>"
        And the response should not contain the text "TEST-0000-9999"
        And the stored accountNumber should be "TEST-0000-1234"

        Examples:
            | Member        | Field                   |
            | accountNumber | sensitive.accountNumber |
            | policyNumber  | sensitive.accountNumber |
            | routingNumber | sensitive.routingNumber |
            | ein           | sensitive.ein           |
            | vin           | sensitive.vin           |

    @security
    Scenario Outline: A protected value that cannot be stored is refused: <Case>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "BankAccount" asset with the accountNumber "TEST-0000-1234"
        And I update the asset with this body:
            """
            {"name":"Sample","type":"BankAccount","currentValue":2000,"sensitive":<Sensitive>}
            """
        Then the response status should be 400
        And the error code should be "VALIDATION_FAILED"
        And the stored accountNumber should be "TEST-0000-1234"

        Examples:
            | Case                     | Sensitive                                                     |
            | masked value             | {"accountNumber":{"op":"replace","value":"••••1234"}}         |
            | value masked with X      | {"accountNumber":{"op":"replace","value":"XXXX1234"}}         |
            | unknown field            | {"policyNumber":{"op":"replace","value":"TEST-0000-9999"}}    |
            | replace without a value  | {"accountNumber":{"op":"replace"}}                            |
            | value without replace    | {"accountNumber":{"value":"TEST-0000-9999"}}                  |
            | unknown operation        | {"accountNumber":{"op":"erase"}}                              |
            | invalid routing number   | {"routingNumber":{"op":"replace","value":"123456789"}}        |
            | value of another type    | {"vin":{"op":"replace","value":"TESTV1N0000123456"}}          |

    # =========================================================================
    # Versions (ETag and If-Match)
    # =========================================================================

    Scenario: Every single-asset response carries the version
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "BankAccount" asset with the accountNumber "TEST-0000-1234"
        Then the response should carry the version as its entity tag
        When I request the asset by its ID
        Then the response should carry the version as its entity tag
        When I update the asset
        Then the response status should be 200
        And the response should carry the version as its entity tag

    Scenario Outline: A change without a usable version is refused: <Change>, <Case>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "BankAccount" worth 1000
        When I <Change> the asset <Version>
        Then the response status should be <Status>
        And the error code should be "<Code>"
        When I request the asset by its ID
        Then the response should contain current value 1000

        Examples:
            | Change | Case          | Version                                                               | Status | Code                   |
            | update | missing       | without a version                                                     | 428    | ASSET_VERSION_REQUIRED |
            | delete | missing       | without a version                                                     | 428    | ASSET_VERSION_REQUIRED |
            | update | any version   | with the If-Match value *                                             | 400    | ASSET_VERSION_INVALID  |
            | delete | any version   | with the If-Match value *                                             | 400    | ASSET_VERSION_INVALID  |
            | update | not quoted    | with the If-Match value 0000000000000001                              | 400    | ASSET_VERSION_INVALID  |
            | update | weak          | with the If-Match value W/"0000000000000001"                          | 400    | ASSET_VERSION_INVALID  |
            | update | two versions  | with the If-Match value "0000000000000001", "0000000000000002"        | 400    | ASSET_VERSION_INVALID  |
            | update | never current | with the If-Match value "0000000000000001"                            | 412    | ASSET_VERSION_STALE    |
            | delete | never current | with the If-Match value "0000000000000001"                            | 412    | ASSET_VERSION_STALE    |
            | dispose | missing       | without a version                                                    | 428    | ASSET_VERSION_REQUIRED |
            | restore | missing       | without a version                                                    | 428    | ASSET_VERSION_REQUIRED |
            | dispose | any version   | with the If-Match value *                                            | 400    | ASSET_VERSION_INVALID  |
            | restore | any version   | with the If-Match value *                                            | 400    | ASSET_VERSION_INVALID  |
            | dispose | never current | with the If-Match value "0000000000000001"                           | 412    | ASSET_VERSION_STALE    |
            | restore | never current | with the If-Match value "0000000000000001"                           | 412    | ASSET_VERSION_STALE    |

    Scenario Outline: A change based on an old version is refused: <Change>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "BankAccount" worth 1000
        And the asset has changed since I read it
        When I <Change> the asset
        Then the response status should be 412
        And the error code should be "ASSET_VERSION_STALE"

        Examples:
            | Change  |
            | update  |
            | delete  |
            | dispose |
            | restore |

    Scenario: Changes sent at the same time cannot overwrite each other
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "BankAccount" worth 1000
        Then only one of 9 changes sent at once with the same version should succeed

    Scenario: Changing between depreciable and other assets keeps the stored row
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        When I create a "BankAccount" asset with the accountNumber "TEST-0000-1234"
        And I make the asset depreciable
        Then the response status should be 200
        And the stored asset should be the same row of the kind "DepreciableAsset"
        And the stored accountNumber should be "TEST-0000-1234"
        When I make the asset not depreciable
        Then the response status should be 200
        And the stored asset should be the same row of the kind "Asset"
        And the stored accountNumber should be "TEST-0000-1234"

    @security @A01 @localJwtOnly
    Scenario Outline: <Caller> gets <Status> for changes to the assets of another user
        Given user "owner@rajfinancial.com" has an asset with a known ID
        And I am authenticated as user "<Email>" with role "<Role>"
        And I have <Access> to the assets of "owner@rajfinancial.com"
        When I update the asset with the If-Match value "0000000000000001"
        Then the response status should be <Stale>
        When I update the asset
        Then the response status should be <Status>
        When I delete the asset
        Then the response status should be <Deleted>

        Examples:
            | Caller              | Email                  | Role          | Access            | Stale | Status | Deleted |
            | Another user        | other@rajfinancial.com | Client        | no access         | 404   | 404    | 404     |
            | A read-only grantee | other@rajfinancial.com | Client        | a read-only grant | 404   | 404    | 404     |
            | A full grantee      | other@rajfinancial.com | Client        | a full grant      | 412   | 200    | 204     |
            | An administrator    | admin@rajfinancial.com | Administrator | the role's access | 412   | 200    | 204     |

    # =========================================================================
    # POST /api/assets/{id}/dispose and /restore
    # =========================================================================

    @security @A01
    Scenario Outline: <Change> needs a signed-in user
        Given I am not authenticated
        When I send a POST request to "/api/assets/00000000-0000-0000-0000-000000000001/<Change>" with an empty body
        Then the response status should be 401

        Examples:
            | Change  |
            | dispose |
            | restore |

    @smoke
    Scenario: An asset is disposed of and restored
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset that was purchased on "2026-01-10"
        When I dispose the asset
        Then the response status should be 200
        And the response should carry the version as its entity tag
        And the asset should be disposed on "2026-02-01" for 2500 with the note "Sample note"
        When I request the asset by its ID
        Then the asset should be disposed on "2026-02-01" for 2500 with the note "Sample note"
        When I dispose the asset
        Then the response status should be 409
        And the error code should be "ASSET_ALREADY_DISPOSED"
        When I request the asset by its ID
        And I restore the asset
        Then the response status should be 200
        And the response should carry the version as its entity tag
        And the asset should be active without details of a disposal
        When I restore the asset
        Then the response status should be 409
        And the error code should be "ASSET_NOT_DISPOSED"

    # A local host answers in MemoryPack only with Serialization__PreferMemoryPackInDevelopment=true.
    # The test configuration must carry the same value; a deployed host ignores it.
    Scenario: A disposal requested in the binary format is answered in the host's format
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "Vehicle" worth 1000
        When I dispose of the asset and ask for the binary format
        Then the response status should be 200
        And the response should be in the binary format, or in JSON from a local host that has not opted in

    Scenario Outline: A disposal that is not valid is refused: <Case>
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset that was purchased on "2026-01-10"
        When I dispose of the asset with this body: <Body>
        Then the response status should be 400
        And the error code should be "<Code>"
        And the response should contain the text "<Field>"
        When I request the asset by its ID
        Then the asset should be active without details of a disposal

        Examples:
            | Case                | Body                                                | Code                           | Field         |
            | no date             | {"disposalPrice":1}                                 | VALIDATION_FAILED              | DisposalDate  |
            | date in the future  | {"disposalDate":"2999-01-01"}                       | VALIDATION_FAILED              | DisposalDate  |
            | before the purchase | {"disposalDate":"2026-01-09"}                       | ASSET_DISPOSAL_BEFORE_PURCHASE | DisposalDate  |
            | negative price      | {"disposalDate":"2026-02-01","disposalPrice":-1}    | VALIDATION_FAILED              | DisposalPrice |
            | price too large     | {"disposalDate":"2026-02-01","disposalPrice":1e300} | VALIDATION_FAILED              | DisposalPrice |

    Scenario: An update cannot move the purchase after the disposal
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "Vehicle" worth 1000
        When I dispose the asset
        And I update the asset with this body:
            """
            {"name":"Sample","type":"Vehicle","currentValue":1000,"purchaseDate":"2026-02-03T00:00:00Z"}
            """
        Then the response status should be 400
        And the error code should be "ASSET_DISPOSAL_BEFORE_PURCHASE"

    @security @A01 @idor @localJwtOnly
    Scenario Outline: <Caller> gets <Status> for the disposal of an asset of another user
        Given user "owner@rajfinancial.com" has an asset with a known ID
        And I am authenticated as user "<Email>" with role "<Role>"
        And I have <Access> to the assets of "owner@rajfinancial.com"
        When I dispose the asset with the If-Match value "0000000000000001"
        Then the response status should be <Stale>
        When I restore the asset with the If-Match value "0000000000000001"
        Then the response status should be <Stale>
        When I dispose the asset
        Then the response status should be <Status>
        When I restore the asset
        Then the response status should be <Status>

        Examples:
            | Caller              | Email                  | Role          | Access            | Stale | Status |
            | Another user        | other@rajfinancial.com | Client        | no access         | 404   | 404    |
            | A read-only grantee | other@rajfinancial.com | Client        | a read-only grant | 404   | 404    |
            | A full grantee      | other@rajfinancial.com | Client        | a full grant      | 412   | 200    |
            | An administrator    | admin@rajfinancial.com | Administrator | the role's access | 412   | 200    |

    # =========================================================================
    # Depreciation schedule
    # =========================================================================

    Scenario: The depreciation schedule has a row for each year and ends at the salvage value
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created a "StraightLine" vehicle bought for 2600 on "2020-03-10" with a salvage value of 200 over 24 months
        When I request the depreciation schedule of the asset
        Then the response status should be 200
        And the depreciation schedule should be:
            | year | months | depreciation | closing book value |
            | 2020 | 10     | 1000         | 1600               |
            | 2021 | 12     | 1200         | 400                |
            | 2022 | 2      | 200          | 200                |

    Scenario: An asset that does not depreciate has no schedule
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created an asset "Sample" of type "BankAccount" worth 1000
        When I request the depreciation schedule of the asset
        Then the response status should be 422
        And the error code should be "ASSET_NOT_DEPRECIABLE"

    Scenario: A MACRS schedule is not available
        Given I am authenticated as user "owner@rajfinancial.com" with role "Client"
        And I have created a "Macrs" vehicle bought for 2600 on "2020-03-10" with a salvage value of 0 over 60 months
        When I request the depreciation schedule of the asset
        Then the response status should be 422
        And the error code should be "ASSET_DEPRECIATION_METHOD_UNSUPPORTED"

    @security @A01
    Scenario: Unauthenticated request for a depreciation schedule returns 401
        Given I am not authenticated
        When I send a GET request to "/api/assets/00000000-0000-0000-0000-000000000001/depreciation"
        Then the response status should be 401
        And the error code should be "AUTH_REQUIRED"

    @security @A01 @localJwtOnly
    Scenario: Another user's depreciation schedule is not found
        Given user "owner@rajfinancial.com" has an asset with a known ID
        And I am authenticated as user "stranger@rajfinancial.com" with role "Client"
        When I request the depreciation schedule of the asset
        Then the response status should be 404
        And the error code should be "ASSET_NOT_FOUND"
