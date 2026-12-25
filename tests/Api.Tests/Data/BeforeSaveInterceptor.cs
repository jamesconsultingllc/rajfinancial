using Microsoft.EntityFrameworkCore.Diagnostics;

namespace RajFinancial.Api.Tests.Data;

/// <summary>Runs an action between the read and the save of the context under test.</summary>
internal sealed class BeforeSaveInterceptor(Func<Task> action) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await action();
        return result;
    }
}
