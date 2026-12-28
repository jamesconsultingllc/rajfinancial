using Azure;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Structural shape of the confirm-token store's fail-closed error: an <see cref="InvalidOperationException"/>
/// with the fixed store-unavailable message, wrapping the storage failure and carrying no identity text.
/// </summary>
internal static class ConfirmStoreUnavailable
{
    /// <summary>Asserts the outer shape and returns the wrapped storage failure for the caller to check.</summary>
    public static RequestFailedException InnerFailureOf(Exception? thrown)
    {
        var outer = thrown.Should().BeOfType<InvalidOperationException>().Which;
        outer.Message.Should().Be(TableStoreFailures.ConfirmStoreUnavailableMessage);
        outer.ToString().Should().NotContain(SyntheticTokenCredential.InertMarker);
        return outer.InnerException.Should().BeOfType<RequestFailedException>().Which;
    }
}
