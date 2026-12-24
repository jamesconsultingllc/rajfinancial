@assets
Feature: Add and edit an asset on a full page
    As a client
    I want to add and change my assets on a page of their own
    So that I have room for the details and do not lose what I typed

    @requires-auth @smoke
    Scenario: A client adds a property
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I choose to add an asset of type "Real estate"
        And I fill in the property's required details
        And I save the asset
        Then the Assets page shows "Harbor test duplex" with focus on it

    @requires-auth
    Scenario: A client changes a bank account
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I open the asset "High-Yield Savings"
        And I change the current value to "26100"
        And I save the asset
        Then the Assets page shows "High-Yield Savings" with focus on it
        And the card for "High-Yield Savings" shows "$26,100"
        When I open the asset "High-Yield Savings"
        Then the current value field holds "26,100.00"

    @requires-auth
    Scenario: Missing details are listed and linked
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I choose to add an asset of type "Real estate"
        And I save the asset
        Then an error summary with focus lists the fields to fix
        And following its first link moves focus to that field

    @requires-auth
    Scenario: A client is asked before losing changes
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I choose to add an asset of type "Other"
        And I type "Spare cash" as the asset's name
        And I go back with the browser
        Then I am asked whether to leave without saving
        When I keep editing
        Then the asset's name is still "Spare cash"

    @unauthenticated
    Scenario: A signed-out visitor cannot open the add page
        Given I am not logged in
        When I open the address "/assets/new"
        Then I should be redirected to the Entra External ID login page

    @requires-auth @accessibility
    Scenario: The add pages can be used by keyboard and have no serious violations
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I follow the Add Asset button with the keyboard
        Then the automated accessibility scan should report no serious or critical violations
        When I choose the type "Real estate" with the keyboard
        Then the automated accessibility scan should report no serious or critical violations
        When I save the asset
        Then an error summary with focus lists the fields to fix
        And the automated accessibility scan should report no serious or critical violations

    @requires-auth @accessibility
    Scenario: The add form does not scroll sideways on a narrow screen
        Given I am logged in as a "Client"
        And I am on the Assets page
        When I choose to add an asset of type "Real estate"
        And the window is 320 pixels wide
        Then the page does not scroll sideways
