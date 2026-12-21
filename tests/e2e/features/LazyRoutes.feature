@lazy-routes @unauthenticated
Feature: Load the requested page on demand
  @smoke @accessibility
  Scenario: A visitor gets feedback until the home page is ready
    When I open the home page with its page module held back
    Then a localized status announces that the page is loading
    When I skip to the loading content using the keyboard
    And the home page module finishes downloading
    Then the landing page replaces the loading status
    And focus stays on the loaded main content

  @security @accessibility
  Scenario: A failed cold download offers a safe way home
    When I open the home page with its page module held back
    And the home page module fails to load
    Then a localized page load error hides technical details
    When I use the keyboard to follow the recovery link
    Then the landing page replaces the loading status
    And recovery made a fresh home request without submitting data
