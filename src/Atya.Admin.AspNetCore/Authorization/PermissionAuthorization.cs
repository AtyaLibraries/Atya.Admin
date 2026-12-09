using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;

namespace Atya.Admin.Authorization;

/// <summary>Endpoint metadata naming the permission the endpoint requires.</summary>
/// <param name="Name">The permission name.</param>
public sealed record AdminPermissionMetadata(string Name);

/// <summary>Authorization requirement: the user must hold <see cref="Permission"/>.</summary>
/// <param name="Permission">The permission name.</param>
public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>
/// Endpoint extensions for permission checks.
/// </summary>
public static class PermissionEndpointExtensions
{
    /// <summary>
    /// Marks a module endpoint that acts only on the signed-in user's own data (for example <c>GET /me/profile</c>), so every signed-in administrator may call it
    /// and startup does not demand a permission of its own (ADM0009). Never use it for an endpoint that takes another user's id.
    /// </summary>
    /// <typeparam name="TBuilder">The endpoint builder.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <param name="reason">Why no permission is needed.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder AllowSelfService<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        builder.WithMetadata(new AdminSelfServiceMetadata(reason));
        return builder;
    }

    /// <summary>
    /// Requires a signed-in user who holds <paramref name="permission"/>. Users without it get 403.
    /// </summary>
    /// <typeparam name="TBuilder">The endpoint or group builder.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <param name="permission">The permission name, declared by a module with <c>contributions.Permission(...)</c>.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        builder.RequireAuthorization(AdminPermissions.PolicyPrefix + permission);
        builder.WithMetadata(new AdminPermissionMetadata(permission));
        return builder;
    }
}

/// <summary>Endpoint metadata for a module endpoint that every signed-in administrator may call on their own data, so it needs no permission of its own (ADM0009 accepts it).</summary>
/// <param name="Reason">Why no permission is needed.</param>
public sealed record AdminSelfServiceMetadata(string Reason);

/// <summary>Creates a policy for every <c>Permission:{name}</c> on demand; other policies are left to the default provider.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(AdminPermissions.PolicyPrefix, StringComparison.Ordinal))
        {
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(policyName[AdminPermissions.PolicyPrefix.Length..]))
                .Build();
        }

        return await base.GetPolicyAsync(policyName).ConfigureAwait(false);
    }
}

internal sealed class PermissionAuthorizationHandler(IAdminPermissionService permissions) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (await permissions.HasAsync(context.User, requirement.Permission).ConfigureAwait(false))
        {
            context.Succeed(requirement);
        }
    }
}
