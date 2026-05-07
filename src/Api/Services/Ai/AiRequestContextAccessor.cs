namespace RajFinancial.Api.Services.Ai;

/// <summary>
/// Default <see cref="IAiRequestContextAccessor"/> backed by an
/// <see cref="AsyncLocal{T}"/> with a holder indirection (mirrors the
/// <c>HttpContextAccessor</c> implementation in ASP.NET Core).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why the holder indirection?</b> When a child <see cref="System.Threading.ExecutionContext"/>
/// sets the AsyncLocal value to <see langword="null"/>, that null does NOT propagate
/// back to the parent — but mutating the holder reference does. Storing the
/// context in a mutable holder lets the middleware's <c>try/finally</c> clear
/// guarantee that no leaked context survives past a request even when a tool
/// invocation has forked the EC (e.g., <see cref="System.Threading.Tasks.Task.Run(Action)"/>
/// inside a tool body).
/// </para>
/// <para>
/// <b>Concurrency guarantee.</b> Two concurrent requests will each see their
/// own holder instance written by the per-request middleware invocation; AsyncLocal
/// captures the holder reference at the point of the write, so <see cref="Current"/>
/// reads in deeply nested awaits resolve to the correct request's snapshot.
/// </para>
/// </remarks>
internal sealed class AiRequestContextAccessor : IAiRequestContextAccessor
{
    // Instance-scoped (not static) AsyncLocal so test code constructing
    // multiple `AiRequestContextAccessor()` instances (with xUnit running
    // tests in parallel) cannot bleed state across instances. Production
    // wires this as a singleton, so a single AsyncLocal still backs every
    // resolve — we just don't share it across unrelated instances.
    private readonly AsyncLocal<ContextHolder?> _current = new();

    public AiRequestContext? Current
    {
        get => _current.Value?.Context;
        set
        {
            var holder = _current.Value;
            if (holder is not null)
            {
                // Clear the field on the existing holder so the parent EC observes the
                // unset (zeroing the holder ref via a child-EC null assignment alone
                // would not propagate up).
                holder.Context = null;
            }

            if (value is not null)
            {
                // Always allocate a fresh holder on set so concurrent writers do not
                // race over a single shared field.
                _current.Value = new ContextHolder { Context = value };
            }
            else
            {
                // Explicitly release the holder reference on clear (mirrors the
                // HttpContextAccessor pattern). The holder.Context = null above
                // already protects parent ECs that captured the holder reference,
                // but leaving _current.Value pointing at a now-empty holder is
                // confusing for diagnostics — set it to null for clean semantics.
                _current.Value = null;
            }
        }
    }

    private sealed class ContextHolder
    {
        public AiRequestContext? Context;
    }
}
