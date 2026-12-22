using System.Reflection;
using Azure.Core;
using RajFinancial.Api.Services.Storage;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>Observes the deferred inner credential without creating it.</summary>
internal static class TableStorageCredentialProbe
{
    /// <summary>Whether the deferred inner credential has been created yet (does not create it).</summary>
    public static bool IsInnerCreated(TableStorageCredential credential) => InnerField(credential).IsValueCreated;

    private static Lazy<TokenCredential> InnerField(TableStorageCredential credential)
    {
        var field = typeof(TableStorageCredential).GetField("inner", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TableStorageCredential.inner field not found.");
        return (Lazy<TokenCredential>)field.GetValue(credential)!;
    }
}
