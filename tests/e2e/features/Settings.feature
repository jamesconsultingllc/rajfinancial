@settings @requires-auth @accessibility
Feature: Identifying preference controls in Settings
  Background:
    Given I am logged in as a "Client"

  @ab1427-open-colors
  Scenario: Profile labels identify preferences even after a change
    When I navigate to "/settings/profile"
    Then each profile preference label activates its own named combobox
    And changing each preference by keyboard and pointer preserves its name
    And the automated accessibility scan should report no serious or critical violations

  @ab1427-open-colors
  Scenario: Keyboard focus follows the theme option separately from selection
    When I navigate to "/settings/appearance"
    And I select the light theme by pointer
    And I tab into the theme options
    Then only the focused theme card shows a focus outline
    When I move to the dark theme with the keyboard
    Then the dark theme notice is visible
    And only the focused theme card shows a focus outline
    When I move focus to System without selecting it
    Then only the focused theme card shows a focus outline
    And leaving the group removes the outline without changing the selection
    And the automated accessibility scan should report no serious or critical violations

  Scenario Outline: Settings pages fit a screen 320 pixels wide
    Given the viewport is 320 pixels wide
    When I navigate to "/settings/<tab>"
    Then the <tab> settings are shown
    And the page does not scroll sideways

    Examples:
      | tab           |
      | profile       |
      | subscription  |
      | sharing       |
      | notifications |
      | appearance    |
      | export        |
      | delete        |

  Scenario Outline: Every Settings tab passes the accessibility scan in the dark theme
    Given my system uses the dark theme
    When I navigate to "/settings/<tab>"
    Then the <tab> settings are shown
    And the page is in the dark theme
    And the automated accessibility scan should report no serious or critical violations

    Examples:
      | tab           |
      | profile       |
      | subscription  |
      | sharing       |
      | notifications |
      | appearance    |
      | export        |
      | delete        |

  @ab1427-open-colors
  Scenario Outline: Every Settings tab has only the listed color findings in the light theme
    Given my system uses the light theme
    When I navigate to "/settings/<tab>"
    Then the <tab> settings are shown
    And the page is in the light theme
    And the automated accessibility scan should report no serious or critical violations

    Examples:
      | tab           |
      | profile       |
      | subscription  |
      | sharing       |
      | notifications |
      | appearance    |
      | export        |
      | delete        |
