@api @entity-required-types @security @A05 @localJwtOnly
Feature: Entity and role creation require an explicit type
  Background:
    Given the API is running

  Scenario Outline: An entity cannot be created without a type
    Given I am authenticated as an entity owner
    When I submit an entity with <input>
    Then I receive a 400 VALIDATION_FAILED error for "Type"
    And the entity list is unchanged

    Examples:
      | input                |
      | omitted JSON type    |
      | null JSON type       |
      | null MemoryPack type |

  Scenario Outline: A role cannot be created without a role type
    Given I am authenticated as an entity owner
    And I own a business and a contact for role validation
    When I submit a role with <input>
    Then I receive a 400 VALIDATION_FAILED error for "RoleType"
    And the business and its roles are unchanged

    Examples:
      | input                |
      | omitted JSON type    |
      | null JSON type       |
      | null MemoryPack type |
