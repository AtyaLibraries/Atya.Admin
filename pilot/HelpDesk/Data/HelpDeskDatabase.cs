using Atya.Admin;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Data;

/// <summary>Lets the platform migrate the schema at startup and watch it in <c>/health/ready</c>.</summary>
internal sealed class HelpDeskDatabase(IServiceScopeFactory scopes) : IAdminModuleDatabase
{
    public string Schema => HelpDeskDbContext.Schema;

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>().Database.MigrateAsync(cancellationToken);
    }

    public async Task<bool> HasPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        HelpDeskDbContext db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any();
    }
}
