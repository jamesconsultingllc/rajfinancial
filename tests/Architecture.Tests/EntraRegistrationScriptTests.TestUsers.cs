using System.Text.Json.Nodes;
using FluentAssertions;

namespace RajFinancial.Architecture.Tests;

/// <summary><c>scripts/infra/create-test-users.ps1</c>: accounts that are exempt from MFA.</summary>
public sealed partial class EntraRegistrationScriptTests
{
    private const string VAULT_ARGUMENTS = "-AzureSubscriptionId sub";

    [Fact]
    public async Task Production_test_users_are_only_listed_without_the_apply_switch()
    {
        var run = await TestUsers(PROD, "");

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
        run.Output.Should().Contain("test-client@");
    }

    [Theory]
    [InlineData(PROD, "-Apply", new[] { "test-client", "test-advisor" })]
    [InlineData(DEV, "", new[] { "test-client", "test-admin", "test-advisor" })]
    public async Task Test_users_are_created_without_showing_their_passwords(
        string environment, string arguments, string[] users)
    {
        var run = await TestUsers(environment, $"{arguments} {VAULT_ARGUMENTS}");

        run.ExitCode.Should().Be(0, run.Output);
        var tenant = ReadState();
        var created = tenant["users"]!.AsArray();
        created.Select(u => (string)u!["mailNickname"]!).Should().Equal(users);
        Strings(tenant["members"]!).Should().Equal(users.Select(u => "user-" + u));
        var passwords = created.Select(u => (string)u!["passwordProfile"]!["password"]!).ToArray();
        tenant["secrets"]!.AsObject().Select(s => (string)s.Value!).Should().BeEquivalentTo(passwords);
        foreach (var password in passwords)
        {
            run.Output.Should().NotContain(password);
            run.Calls.Should().NotContain(c => c.Contains(password));
        }

        run.Calls.Where(c => c.StartsWith("keyvault")).Should().OnlyContain(c => c.Contains("--subscription sub"));
        AssertFilesProtectedAndRemoved();
    }

    [Theory]
    [InlineData(PROD, "-Apply " + VAULT_ARGUMENTS + " -AdminPassword (ConvertTo-SecureString x -AsPlainText -Force)")]
    [InlineData(PROD, "-Apply")]
    [InlineData(DEV, "")]
    [InlineData(DEV, "-SkipKeyVault")]
    public async Task Unsafe_or_incomplete_request_stops_before_any_write(string environment, string arguments)
    {
        var run = await TestUsers(environment, arguments);

        run.ExitCode.Should().NotBe(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Fact]
    public async Task Existing_users_keep_their_stored_passwords()
    {
        await TestUsers(DEV, VAULT_ARGUMENTS);

        var run = await TestUsers(DEV, VAULT_ARGUMENTS, tenant: ReadState());

        run.ExitCode.Should().Be(0, run.Output);
        run.Writes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("^GET .*servicePrincipals\\?")]
    [InlineData("^GET .*/groups\\?")]
    [InlineData("^POST .*/groups$")]
    [InlineData("^GET .*/users\\?")]
    [InlineData("^keyvault secret set")]
    [InlineData("^POST .*/users$")]
    [InlineData("^GET .*/members$")]
    [InlineData("^POST .*/members/")]
    [InlineData("^GET .*appRoleAssignedTo")]
    [InlineData("^POST .*appRoleAssignedTo")]
    [InlineData("^GET .*conditionalAccess")]
    [InlineData("^POST .*conditionalAccess")]
    public async Task Failing_test_user_call_ends_with_an_error(string failing)
    {
        var run = await TestUsers(DEV, VAULT_ARGUMENTS, failing);

        run.Calls[^1].Should().MatchRegex(failing);
        run.ExitCode.Should().NotBe(0, run.Output);
        run.Output.Should().NotContain("Done!");
        AssertFilesProtectedAndRemoved();
    }

    private Task<Result> TestUsers(string environment, string arguments, string? failing = null, JsonNode? tenant = null)
    {
        if (tenant is null)
        {
            tenant = EmptyTenant(environment);
            tenant["servicePrincipals"]!.AsArray().Add(new JsonObject
            {
                ["id"] = "api-sp", ["appId"] = SourceValue(environment, "entraExternalIdClientId")
            });
            foreach (var collection in new[] { "users", "groups", "members", "policies" })
                tenant[collection] = new JsonArray();
            tenant["secrets"] = new JsonObject();
        }

        return Run(tenant,
            $"& '{Path.Combine(work, "scripts", "infra", "create-test-users.ps1")}' -Environment {environment} {arguments}",
            failing);
    }

    private void AssertFilesProtectedAndRemoved()
    {
        var record = LogFile + ".files";
        if (!File.Exists(record))
            return;

        foreach (var line in File.ReadAllLines(record))
        {
            var parts = line.Split('|');
            parts[0].Should().Be("UserWrite, UserRead", line);
            File.Exists(parts[1]).Should().BeFalse(line);
        }
    }
}
