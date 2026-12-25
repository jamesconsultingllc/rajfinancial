@assets
Feature: Mark an asset as sold or disposed, and restore it
    As a client
    I want to record that I no longer hold an asset
    So that it leaves my totals without being forgotten

    Every asset a scenario adds has a name of its own and is deleted when the scenario ends.

    Background:
        Given I am logged in as a "Client"
        And I am on the Assets page

    @requires-auth @smoke
    Scenario: A client marks an asset as sold from the list
        Given I have added an asset of my own worth "1000"
        And I note my totals
        When I mark my asset as sold from the list on "03/14/2025"
        Then my asset is not among the active assets
        And my totals are lower by my asset worth "1000"
        And my asset is listed as sold or disposed

    @requires-auth
    Scenario: A client marks an asset as sold from its page and restores it
        Given I have added an asset of my own worth "1000"
        And I note my totals
        When I open my asset
        And I mark my asset as sold on "03/14/2025"
        Then its page shows that it was sold on "03/14/2025"
        When I return to the Assets page
        Then my asset is not among the active assets
        And my totals are lower by my asset worth "1000"
        And my asset is listed as sold or disposed
        When I open my asset
        And I choose to restore it
        Then I am warned that the sale details are removed
        When I confirm the restore
        Then its page no longer shows that it was sold
        When I return to the Assets page
        Then my asset is among the active assets
        And my totals are as I noted them

    @requires-auth
    Scenario: A date before the purchase date is refused
        Given I have added an asset of my own bought on "05/10/2024"
        When I open my asset
        And I mark my asset as sold on "05/09/2024"
        Then the date is refused as before the purchase date
        When I cancel marking it
        Then its page no longer shows that it was sold
        When I return to the Assets page
        Then my asset is among the active assets

    @requires-auth
    Scenario: An asset that changed elsewhere is not marked as sold
        Given I have added an asset of my own
        When I open my asset
        And my copy of the asset is out of date when I mark it
        And I mark my asset as sold on "03/14/2025"
        Then I am told that the asset changed after I opened it
        When I load the latest from the dialog
        Then its page no longer shows that it was sold
        When I return to the Assets page
        Then my asset is among the active assets
