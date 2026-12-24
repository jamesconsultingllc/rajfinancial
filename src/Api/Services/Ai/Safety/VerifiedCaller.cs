using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// The signed-in caller of an <see cref="EntityScopeRequirement.CallerOwned"/>
/// tool call, after <see cref="CallerObjectIdVerifier"/> accepted it. A
/// caller-owned tool takes the owner of the records it works on from
/// <see cref="ObjectId"/> and from nowhere else.
/// </summary>
/// <remarks>
/// <para>
/// <c>SafetyAIFunction</c> and <c>AiConfirmFunction</c> publish it on
/// <see cref="AIFunctionArguments.Context"/> for the one call they verified. The
/// model cannot write to that dictionary. A tool built with
/// <see cref="CallerOwnedTool"/> receives it as a delegate parameter.
/// </para>
/// <para>
/// The per-call dictionary is used instead of <c>IAiRequestContextAccessor</c> so
/// the value exists only when the caller-owned check ran for this call. A tool
/// registered under another scope finds nothing and fails.
/// </para>
/// </remarks>
internal sealed class VerifiedCaller
{
    // Private key object: no other code can read or replace the entry.
    private static readonly object ContextKey = new();

    /// <summary>Only <see cref="CallerObjectIdVerifier"/> creates this in production code.</summary>
    internal VerifiedCaller(Guid objectId)
    {
        if (objectId == Guid.Empty)
        {
            throw new ArgumentException("The caller's object id must not be empty.", nameof(objectId));
        }

        ObjectId = objectId;
    }

    /// <summary>The caller's Entra object id.</summary>
    public Guid ObjectId { get; }

    /// <summary>Makes this caller available to the tool invoked with <paramref name="arguments"/>.</summary>
    internal void PublishTo(AIFunctionArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        arguments.Context ??= new Dictionary<object, object?>();
        arguments.Context[ContextKey] = this;
    }

    /// <summary>
    /// Returns the verified caller for this call. Throws
    /// <see cref="InvalidOperationException"/> when none was published.
    /// </summary>
    internal static VerifiedCaller Require(AIFunctionArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Context is { } context
            && context.TryGetValue(ContextKey, out var value)
            && value is VerifiedCaller caller)
        {
            return caller;
        }

        throw new InvalidOperationException(
            "No verified caller was published for this tool call. Register the tool with the " +
            "caller-owned entity scope and invoke it through the AI tool registry.");
    }
}
