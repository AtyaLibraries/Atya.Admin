using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Access;

/// <summary>
/// The "Access" page and API: roles, the permission matrix and assigning roles to users.
/// Register with <c>admin.AddModule&lt;AccessModule&gt;()</c>.
/// </summary>
public sealed class AccessModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "access";

    /// <summary>View roles and which roles a user holds.</summary>
    public const string RolesReadPermission = "access.roles.read";

    /// <summary>Create, edit and delete roles and their permissions.</summary>
    public const string RolesWritePermission = "access.roles.write";

    /// <summary>Assign roles to users.</summary>
    public const string RolesAssignPermission = "access.roles.assign";

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Access");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAdminRoleAssignmentPolicy, AccessRoleAssignmentPolicy>();
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(RolesReadPermission, "View roles"));
        contributions.Permission(new PermissionDefinition(RolesWritePermission, "Manage roles", IsDangerous: true));
        contributions.Permission(new PermissionDefinition(RolesAssignPermission, "Assign roles to users", IsDangerous: true));
        contributions.Navigation(new NavigationItem("access.roles", "Roles", "/roles", Icon: "shield", Group: "Access", Order: 20, Permission: RolesReadPermission));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/roles", RoleEndpoints.ListAsync).RequirePermission(RolesReadPermission);
        group.MapGet("/roles/{id:guid}", RoleEndpoints.GetAsync).RequirePermission(RolesReadPermission);
        group.MapPost("/roles", RoleEndpoints.CreateAsync).RequirePermission(RolesWritePermission).Audited("access.roles.create");
        group.MapPut("/roles/{id:guid}", RoleEndpoints.UpdateAsync).RequirePermission(RolesWritePermission).Audited("access.roles.update");
        group.MapPost("/roles/{id:guid}/duplicate", RoleEndpoints.DuplicateAsync).RequirePermission(RolesWritePermission).Audited("access.roles.duplicate");
        group.MapDelete("/roles/{id:guid}", RoleEndpoints.DeleteAsync).RequirePermission(RolesWritePermission).Audited("access.roles.delete");
        group.MapGet("/users/{userId:guid}/roles", UserRoleEndpoints.GetAsync).RequirePermission(RolesReadPermission);
        group.MapGet("/users/{userId:guid}/effective-permissions", UserRoleEndpoints.EffectivePermissionsAsync).RequirePermission(RolesReadPermission);
        group.MapPut("/users/{userId:guid}/roles", UserRoleEndpoints.SetAsync).RequirePermission(RolesAssignPermission).Audited("access.users.roles.update");
    }
}
