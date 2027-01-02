using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

public sealed class TableStorageClientFactoryTests
{
    private const string SETTING_KEY = "Section:TableServiceUri";

    // The example account in capitals and with no trailing slash, so the client must get the normalized endpoint.
    private const string CAPITALIZED_WITHOUT_SLASH =
        SyntheticTableEndpoints.Scheme + SyntheticTableEndpoints.ExampleAccountInCapitals + SyntheticTableEndpoints.PublicTableHostSuffix;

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
        var endpoint = SyntheticTableEndpoints.Example + SyntheticTableEndpoints.SasMarkerQuery;

        var act = provider.Invoking(p => TableStorageClientFactory.CreateKeyless(p, endpoint, SETTING_KEY));

        var thrown = act.Should().Throw<InvalidOperationException>().Which;
        thrown.Message.Should().StartWith(SETTING_KEY);
        thrown.Message.Should().NotContain(SyntheticTokenCredential.InertMarker).And.NotContain(SyntheticTableEndpoints.SasSignatureParameter);
        credentialResolutions.Should().Be(0);
    }

    [Fact]
    public void CreateKeyless_targets_the_normalized_endpoint_with_the_registered_credential()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(new TableStorageCredential(() => SyntheticTokenCredential.FailingWithMarker()))
            .BuildServiceProvider();

        var client = TableStorageClientFactory.CreateKeyless(provider, CAPITALIZED_WITHOUT_SLASH, SETTING_KEY);

        client.AccountName.Should().Be(SyntheticTableEndpoints.ExampleAccount);
        client.Uri.Should().Be(new Uri(SyntheticTableEndpoints.Example));
    }
}
