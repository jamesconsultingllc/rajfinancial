using RajFinancial.Api.Services.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety.Synthetic.Fixtures;

/// <summary>
/// <see cref="IDisposable"/> wrapper that sets <see cref="IAiRequestContextAccessor.Current"/>
/// on entry and restores the prior context on dispose, mirroring the
/// production <c>AiRequestContextMiddleware</c> finally-block contract and
/// supporting nested scopes.
/// </summary>
/// <remarks>
/// <para>
/// Exists so synthetic tests can construct an authenticated AI request
/// context for a single <c>SafetyAIFunction.InvokeAsync</c> call (or a
/// confirm-token store interaction) without leaking the
/// <see cref="AsyncLocal{T}"/>-backed <see cref="IAiRequestContextAccessor.Current"/>
/// into the next test on the same execution context.
/// </para>
/// <para>
/// <b>Restores prior state:</b> if a test runs nested scopes the inner scope
/// restores the outer scope's <see cref="AiRequestContext"/> on dispose.
/// </para>
/// </remarks>
internal sealed class SyntheticPrincipalScope : IDisposable
{
    private readonly IAiRequestContextAccessor _accessor;
    private readonly AiRequestContext? _previous;
    private bool _disposed;

    internal SyntheticPrincipalScope(IAiRequestContextAccessor accessor, AiRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        ArgumentNullException.ThrowIfNull(context);
        _accessor = accessor;
        _previous = accessor.Current;
        _accessor.Current = context;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _accessor.Current = _previous;
    }
}
