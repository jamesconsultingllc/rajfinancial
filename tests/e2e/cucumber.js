module.exports = {
  default: {
    requireModule: ["ts-node/register"],
    require: ["support/**/*.ts", "step-definitions/**/*.ts"],
    // No `paths` on purpose (AB#1205): Cucumber appends command-line paths to
    // profile paths, so a glob here would add every feature to a focused run.
    // With none, Cucumber discovers features/**/*.{feature,feature.md} itself.
    // Read unit/README.md before running a focused feature.
    format: [
      "progress-bar",
      "html:reports/cucumber-report.html",
      "json:reports/cucumber-report.json",
    ],
    formatOptions: { snippetInterface: "async-await" },
    worldParameters: {},
  },
};
