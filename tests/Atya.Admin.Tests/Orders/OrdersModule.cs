using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests.Orders;

/// <summary>An app's own module with its own schema, set up as the README "Module databases" example does.</summary>
internal sealed class Order
{
    public int Id { get; set; }

    public string Customer { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

internal sealed class OrdersModule : IAdminModule
{
    public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

    public void ConfigureServices(IServiceCollection services) => services.AddAdminModuleDatabase<OrdersDbContext>("orders");

    public void Contribute(IAdminContributions contributions) =>
        contributions.Permission(new PermissionDefinition("orders.read", "View orders"));

    public void MapEndpoints(RouteGroupBuilder group)
    {
    }
}
