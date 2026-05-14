using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using RajFinancial.Api.Services.Ai.Safety;

namespace RajFinancial.Api.Services.Ai.Tools;

/// <summary>
/// Internal registration entry point for AI tools. Tool registration is intentionally
/// internal-only: all registrations happen inside the <c>RajFinancial.Api</c> assembly
/// and are exposed to <c>RajFinancial.Api.Tests</c> / architecture tests via
/// <c>InternalsVisibleTo</c>. Cross-assembly registration is not supported.
/// </summary>
internal static class AiToolServiceCollectionExtensions
{
    /// <summary>
    /// Registers an <see cref="AIFunction"/> tool with the AI tool registry under
    /// <paramref name="scope"/> and <paramref name="name"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The <paramref name="factory"/> is invoked exactly once at registry construction time
    /// (i.e., the first time <see cref="IAiToolRegistry"/> is resolved) with the
    /// <i>root</i> <see cref="IServiceProvider"/>. The factory must return an
    /// <see cref="AIFunction"/> whose <see cref="AIFunction.Name"/> exactly matches
    /// <paramref name="name"/>; otherwise registry construction will throw.
    /// </para>
    /// <para>
    /// If the returned <see cref="AIFunction"/> needs request-scoped services, the function
    /// implementation itself must call <see cref="ServiceProviderServiceExtensions.CreateScope"/>
    /// per invocation — capturing scoped services in the factory closure leaks across
    /// invocations.
    /// </para>
    /// <para>
    /// All overloads require explicit <c>kind</c> + <c>entityScope</c> metadata. The
    /// registry rejects descriptors with default (<c>Unknown</c>) values at startup; there
    /// is no permissive default. <c>WritePreview</c> tools must additionally provide a
    /// <c>confirmToolName</c> + <c>previewPayloadType</c>.
    /// </para>
    /// </remarks>
    internal static IServiceCollection AddAiTool(
        this IServiceCollection services,
        string scope,
        string name,
        AiToolKind kind,
        EntityScopeRequirement entityScope,
        Func<IServiceProvider, AIFunction> factory,
        string? confirmToolName = null,
        Type? previewPayloadType = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);

        services.Add(
            ServiceDescriptor.Singleton(new AiToolDescriptor(
                scope,
                name,
                factory,
                kind,
                entityScope,
                confirmToolName,
                previewPayloadType)));
        return services;
    }
}
