using System.Collections;
using System.Diagnostics;
using System.Globalization;
using AwesomeAssertions;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Checks the activity a store records an identity failure on: the inert marker of
/// <see cref="SyntheticTokenCredential"/>, the name of the exception type the failing credential threw and
/// the keyless store's account must appear in none of the text an <see cref="Activity"/> exposes:
/// operation and display names, status description, trace state, tag keys and values, event names and tags,
/// link tags and link trace state, and baggage. Custom properties cannot be enumerated and are not checked.
/// An activity assertion, not a log assertion.
/// </summary>
internal static class SanitizedActivity
{
    public static void AssertCarriesNoIdentityText(Activity activity, SyntheticTokenCredential credential, string keylessAccount)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentException.ThrowIfNullOrWhiteSpace(keylessAccount);
        var failureType = credential.FailureType
            ?? throw new ArgumentException("Pass a credential from a failing factory.", nameof(credential));
        string[] forbidden = [SyntheticTokenCredential.InertMarker, failureType.Name, keylessAccount];

        activity.TagObjects.Should().NotBeEmpty("the store tags the activity it records the failure on");
        Texts(activity).Should().NotContain(
            text => forbidden.Any(item => text.Contains(item, StringComparison.Ordinal)),
            "no identity exception text, original exception type or account may reach the activity");
    }

    private static IEnumerable<string> Texts(Activity activity) =>
        Flatten(activity.OperationName)
            .Concat(Flatten(activity.DisplayName))
            .Concat(Flatten(activity.StatusDescription))
            .Concat(Flatten(activity.TraceStateString))
            .Concat(Pairs(activity.TagObjects))
            .Concat(activity.Events.SelectMany(activityEvent => Flatten(activityEvent.Name).Concat(Pairs(activityEvent.Tags))))
            .Concat(activity.Links.SelectMany(link => Flatten(link.Context.TraceState).Concat(Pairs(link.Tags ?? []))))
            .Concat(activity.Baggage.SelectMany(item => Flatten(item.Key).Concat(Flatten(item.Value))));

    private static IEnumerable<string> Pairs(IEnumerable<KeyValuePair<string, object?>> tags) =>
        tags.SelectMany(tag => Flatten(tag.Key).Concat(Flatten(tag.Value)));

    // Tag values may be arrays; every element counts.
    private static IEnumerable<string> Flatten(object? value) => value switch
    {
        null => [],
        string text => [text],
        IEnumerable items => items.Cast<object?>().SelectMany(Flatten),
        _ => [Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty],
    };
}
