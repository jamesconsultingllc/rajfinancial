namespace RajFinancial.IntegrationTests.Support;

/// <summary>xUnit trait names and values that test filters select on.</summary>
internal static class TestCategories
{
    /// <summary>The trait name that <c>dotnet test --filter "Category!=..."</c> matches.</summary>
    internal const string Key = "Category";

    /// <summary>
    ///     Tests that need the local host with the unsigned JWT validator. The deployed-dev workflow
    ///     excludes them by this category, which Reqnroll also derives from the matching Gherkin tag.
    /// </summary>
    internal const string LocalJwtOnly = "localJwtOnly";
}
