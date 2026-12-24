using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary>
///     The Bicep parameter files are the source of truth for each environment's Entra tenant,
///     API client and app role identifiers. Every copy in the repository must agree with them.
/// </summary>
public partial class EntraIdentifierInvariantsTests
{
    private const string DEV = "dev";
    private const string PROD = "prod";
    private const string GUID = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
    private static readonly string[] Roles = ["Client", "Administrator", "Advisor"];
    private static readonly string Root = FindRoot();

    private sealed record Identifiers(string TenantId, string ApiClientId, IReadOnlyDictionary<string, string> AppRoles);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "infra", "main.bicep")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }

    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    private static Identifiers Source(string environment)
    {
        var text = Read($"infra/parameters/{environment}.bicepparam");
        string Value(string name) =>
            Regex.Match(text, $@"(?m)^param {name} = '({GUID})'") is { Success: true } match
                ? match.Groups[1].Value
                : throw new InvalidOperationException($"{environment}.bicepparam has no {name}.");

        return new Identifiers(
            Value("entraExternalIdTenantId"),
            Value("entraExternalIdClientId"),
            Roles.ToDictionary(role => role, role => Value($"appRole{role}")));
    }

    [Theory]
    [InlineData(DEV)]
    [InlineData(PROD)]
    public void Entra_config_file_matches(string environment)
    {
        var expected = Source(environment);
        using var config = JsonDocument.Parse(Read($"scripts/infra/entra-config-{environment}.json"));
        var api = config.RootElement.GetProperty("api");

        config.RootElement.GetProperty("tenantId").GetString().Should().Be(expected.TenantId);
        api.GetProperty("appId").GetString().Should().Be(expected.ApiClientId);
        api.GetProperty("roles").EnumerateObject().ToDictionary(r => r.Name, r => r.Value.GetString()!)
            .Should().BeEquivalentTo(expected.AppRoles);
    }

    [Fact]
    public void Local_development_settings_match_dev()
    {
        var expected = Source(DEV);
        using var settings = JsonDocument.Parse(Read("src/Api/appsettings.Development.json"));
        var entra = settings.RootElement.GetProperty("EntraExternalId");

        entra.GetProperty("TenantId").GetString().Should().Be(expected.TenantId);
        entra.GetProperty("ClientId").GetString().Should().Be(expected.ApiClientId);
        settings.RootElement.GetProperty("AppRoles").EnumerateObject()
            .ToDictionary(r => r.Name, r => r.Value.GetString()!)
            .Should().BeEquivalentTo(expected.AppRoles);
    }

    [Theory]
    [InlineData(DEV, "Development")]
    [InlineData(PROD, "Production")]
    public void Script_readme_role_table_matches(string environment, string heading)
    {
        var readme = Read("scripts/infra/README.md");
        var section = Regex.Match(
            readme[readme.IndexOf("## App Role GUIDs", StringComparison.Ordinal)..],
            $@"(?s)### {heading}(.*?)(?=\n##)").Groups[1].Value;

        Regex.Matches(section, $@"\|\s*({string.Join('|', Roles)})\s*\|\s*`({GUID})`")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value)
            .Should().BeEquivalentTo(Source(environment).AppRoles);
    }

    /// <summary>Scripts read role identifiers from the parameter files instead of copying them.</summary>
    [Fact]
    public void Scripts_hold_no_role_identifier_copies()
    {
        var copies = Directory.EnumerateFiles(Path.Combine(Root, "scripts"), "*.ps1", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadLines(file)
                .Where(line => RoleAssignment().IsMatch(line))
                .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"));

        copies.Should().BeEmpty();
    }

    /// <summary>
    ///     Catches a wrong tenant identifier in scripts and current docs, including one filed under
    ///     the other environment. Archived docs are history and are not checked.
    /// </summary>
    [Fact]
    public void Tenant_identifiers_in_scripts_and_docs_match_their_environment()
    {
        var tenants = new Dictionary<string, string> { [DEV] = Source(DEV).TenantId, [PROD] = Source(PROD).TenantId };
        var files = new[] { "scripts", "docs", "infra/entra-branding" }
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(Root, dir), "*", SearchOption.AllDirectories))
            .Where(file => Path.GetExtension(file) is ".ps1" or ".json" or ".md")
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}archive{Path.DirectorySeparatorChar}"));

        var wrong = new List<string>();
        var checkedLines = 0;
        foreach (var file in files)
        {
            string? environment = null;
            foreach (var line in File.ReadLines(file))
            {
                if (EnvironmentMarker().Match(line) is { Success: true } marker)
                    environment = EnvironmentNamed(marker.Value);

                // "owner/name@guid" style example values are not tenant assignments.
                if (!TenantLabel().IsMatch(line))
                    continue;

                var found = Regex.Matches(line, GUID).Select(m => m.Value).ToArray();
                if (found.Length == 0 || found.All(value => value.StartsWith("12345678-", StringComparison.Ordinal)))
                    continue;

                checkedLines++;
                IEnumerable<string> allowed = environment != null && found.Length == 1
                    ? [tenants[environment]]
                    : tenants.Values;
                if (found.Except(allowed).Any())
                    wrong.Add($"{Path.GetRelativePath(Root, file)}: {line.Trim()}");
            }
        }

        wrong.Should().BeEmpty();
        checkedLines.Should().BeGreaterThan(5, "the scan must still be finding tenant identifiers");
    }

    /// <summary>The dev SPA client ID has no Bicep parameter; the generated Entra config is its source.</summary>
    [Theory]
    [InlineData("src/Client/src/auth/authConfig.ts", @"VITE_AZURE_AD_CLIENT_ID \?\?\s*""({0})""")]
    [InlineData("scripts/README.md", @"-AppClientId ""({0})""")]
    public void Dev_spa_client_id_copies_match_the_dev_entra_config(string path, string pattern)
    {
        using var config = JsonDocument.Parse(Read("scripts/infra/entra-config-dev.json"));
        var expected = config.RootElement.GetProperty("spa").GetProperty("appId").GetString();

        var copies = Regex.Matches(Read(path), pattern.Replace("{0}", GUID)).Select(m => m.Groups[1].Value);

        copies.Should().NotBeEmpty().And.OnlyContain(value => value == expected);
    }

    /// <summary>
    ///     The registration script replaces the SPA's redirect URIs, so its production list must hold
    ///     the one the web client signs in with: the site origin.
    /// </summary>
    [Fact]
    public void Production_redirect_URIs_include_the_web_client_origin()
    {
        var script = Read("scripts/infra/register-entra-apps.ps1");
        var prod = Regex.Match(script, @"(?s)\bprod = @\{.*?SpaRedirectUris = @\((.*?)\)").Groups[1].Value;

        prod.Should().Contain("\"https://app.rajfinancial.net\"");
    }

    /// <summary>The shared reader that the scripts use returns what the parameter files say.</summary>
    [Theory]
    [InlineData(DEV)]
    [InlineData(PROD)]
    public async Task Script_reader_returns_the_parameter_file_values(string environment)
    {
        var expected = Source(environment);
        var start = new ProcessStartInfo("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(
            $"$ErrorActionPreference = 'Stop'; . '{Path.Combine(Root, "scripts", "infra", "entra-environment.ps1")}'; " +
            $"Get-EntraEnvironment -Environment {environment} | ConvertTo-Json");

        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        process.ExitCode.Should().Be(0, await errors);
        using var result = JsonDocument.Parse(output);
        result.RootElement.GetProperty("TenantId").GetString().Should().Be(expected.TenantId);
        result.RootElement.GetProperty("ApiClientId").GetString().Should().Be(expected.ApiClientId);
        result.RootElement.GetProperty("RoleGuids").EnumerateObject()
            .ToDictionary(r => r.Name, r => r.Value.GetString()!)
            .Should().BeEquivalentTo(expected.AppRoles);
    }

    /// <summary>A heading that names no environment ends the one before it.</summary>
    private static string? EnvironmentNamed(string marker)
    {
        if (marker.Contains("prod", StringComparison.OrdinalIgnoreCase))
            return PROD;

        return marker.Contains("dev", StringComparison.OrdinalIgnoreCase) ? DEV : null;
    }

    [GeneratedRegex($@"\b(Client|Administrator|Advisor)\b[""']?\s*[=:]\s*[""']{GUID}")]
    private static partial Regex RoleAssignment();

    [GeneratedRegex(@"(?i)(?<![a-z])(entra)?tenant[ _-]?id\b")]
    private static partial Regex TenantLabel();

    [GeneratedRegex(@"(?i)^\s*(dev|prod)\s*=\s*@\{|^#{1,4}\s.*")]
    private static partial Regex EnvironmentMarker();
}
