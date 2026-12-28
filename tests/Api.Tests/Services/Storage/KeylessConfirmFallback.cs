using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Startup rejects a connection name on the keyless confirm store, so after validation this gives the
/// validated options the store reads one (AB#674 AC11): a fallback guarded by a configured name would then
/// find the test's loopback-only connection, and a configuration-read spy would show the lookup.
/// </summary>
internal static class KeylessConfirmFallback
{
    /// <summary>Sets the confirm store's connection name on the already-validated options.</summary>
    public static void Name(IServiceProvider provider, string connectionName) =>
        provider.GetRequiredService<IOptionsMonitor<AiOptions>>().CurrentValue.Safety.Confirm.Storage.ConnectionStringName =
            connectionName;
}
