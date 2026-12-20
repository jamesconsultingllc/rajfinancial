using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Storage;
using RajFinancial.Shared.Contracts.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageClientFactoryTests
{
    private const string SettingKey = "Section:TableServiceUri";

    [Fact]
    public void CreateKeyless_rejects_an_invalid_endpoint_without_echoing_it_or_resolving_the_credential()
    {
        var credentialResolutions = 0;
        using var provider = new ServiceCollection()
            .AddSingleton(_ =>
            {
                credentialResolutions++;
                return new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker());
            })
            .BuildServiceProvider();
        var endpoint = "https://examplefake01.table.core.windows.net/?sig=" + SyntheticTokenCredential.InertMarker;

        var act = () => TableStorageClientFactory.CreateKeyless(provider, endpoint, SettingKey);

        var thrown = act.Should().Throw<InvalidOperationException>().Which;
        thrown.Message.Should().StartWith(SettingKey);
        thrown.Message.Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain("sig=");
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void CreateKeyless_targets_the_normalized_endpoint_with_the_registered_credential()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker()))
            .BuildServiceProvider();

        var client = TableStorageClientFactory.CreateKeyless(
            provider, "https://EXAMPLEFAKE01.table.core.windows.net", SettingKey);

        client.AccountName.Should().Be("examplefake01");
        client.Uri.Should().Be(new Uri("https://examplefake01.table.core.windows.net/"));
    }

    [Theory]
    [InlineData(TableStorageAuthentication.ConnectionString, true)]
    [InlineData(TableStorageAuthentication.SystemAssignedManagedIdentity, false)]
    [InlineData((TableStorageAuthentication)42, false)]
    [InlineData(TableStorageAuthenticationConverter.Unrecognized, false)]
    public void ProvisioningFor_only_creates_tables_on_the_connection_string_path(
        TableStorageAuthentication authentication,
        bool createsTable)
    {
        TableStorageClientFactory.ProvisioningFor(authentication).Should().Be(
            createsTable ? TableProvisioning.CreateIfMissing : TableProvisioning.RequireExisting);
    }
}
