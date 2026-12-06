using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

public sealed class ModuleSystemTests
{
    [Fact]
    public void Modules_are_ordered_dependencies_first()
    {
        IReadOnlyList<IAdminModule> ordered = AdminModuleGraph.Order(
        [
            new TestModule("orders", "customers"),
            new TestModule("customers", "core-data"),
            new TestModule("core-data"),
        ]);

        ordered.Select(m => m.Descriptor.Id).Should().Equal("core-data", "customers", "orders");
    }

    [Theory]
    [InlineData("Users")]
    [InlineData("order_history")]
    [InlineData("-users")]
    [InlineData("")]
    [InlineData("admin")]
    public void ADM0001_rejects_ids_that_are_not_kebab_case(string id)
    {
        Action order = () => AdminModuleGraph.Order([new TestModule(id)]);

        order.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidModuleId);
    }

    [Fact]
    public void ADM0002_rejects_duplicate_module_ids()
    {
        Action order = () => AdminModuleGraph.Order([new TestModule("users"), new TestModule("users")]);

        order.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.DuplicateModuleId && e.Message.Contains("'users'"));
    }

    [Fact]
    public void ADM0003_rejects_missing_dependencies()
    {
        Action order = () => AdminModuleGraph.Order([new TestModule("orders", "customers")]);

        order.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.MissingDependency && e.Message.Contains("'orders' requires module 'customers'"));
    }

    [Fact]
    public void ADM0004_rejects_dependency_cycles_and_names_the_cycle()
    {
        Action order = () => AdminModuleGraph.Order(
        [
            new TestModule("a", "b"),
            new TestModule("b", "c"),
            new TestModule("c", "a"),
        ]);

        order.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.DependencyCycle && e.Message.Contains("a -> b -> c -> a"));
    }

    [Fact]
    public void ADM0005_rejects_duplicate_navigation_ids()
    {
        var builder = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("one") { Nav = new NavigationItem("shared.page", "One", "/one") })
            .AddModule(new TestModule("two") { Nav = new NavigationItem("shared.page", "Two", "/two") });

        Action build = () => builder.Build();

        build.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.DuplicateNavigationId);
    }

    [Fact]
    public void Manifest_sorts_navigation_by_group_order_and_label_and_reports_versions()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("zeta") { Nav = new NavigationItem("zeta.page", "Zeta", "/zeta", Group: "B") })
            .AddModule(new TestModule("beta") { Nav = new NavigationItem("beta.page", "Beta", "/beta", Group: "A", Order: 2) })
            .AddModule(new TestModule("alpha") { Nav = new NavigationItem("alpha.page", "Alpha", "/alpha", Group: "A", Order: 1) })
            .Build();

        manifest.Navigation.Select(n => n.Id).Should().Equal("alpha.page", "beta.page", "zeta.page");
        manifest.Modules.Should().OnlyContain(m => !string.IsNullOrEmpty(m.Version));
        manifest.PlatformVersion.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void ADM0006_rejects_two_admin_endpoints_with_the_same_method_and_route()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders/{id}", "GET", admin: true),
            Endpoint("/api/admin/orders/{orderId}", "GET", admin: true));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin");

        validate.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.RouteConflict);
    }

    [Fact]
    public void ADM0006_rejects_host_endpoints_under_the_admin_prefix()
    {
        var endpoints = new DefaultEndpointDataSource(Endpoint("/api/admin/report", "GET", admin: false));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin");

        validate.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.RouteConflict && e.Message.Contains("reserved"));
    }

    [Fact]
    public void Different_methods_on_the_same_route_and_routes_outside_the_prefix_are_allowed()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders/{id}", "GET", admin: true),
            Endpoint("/api/admin/orders/{id}", "DELETE", admin: true),
            Endpoint("/api/orders", "GET", admin: false));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin");

        validate.Should().NotThrow();
    }

    [Theory]
    [InlineData("orders.refund", true)]
    [InlineData("orders.items.read", true)]
    [InlineData("Orders.Refund", false)]
    [InlineData("orders", false)]
    [InlineData("customers.read", false)]
    public void ADM0008_requires_lowercase_dotted_names_prefixed_with_the_module_id(string name, bool valid)
    {
        var builder = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Perm = new PermissionDefinition(name, "Test") });

        Action build = () => builder.Build();

        if (valid)
        {
            build.Should().NotThrow();
        }
        else
        {
            build.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidPermissionName);
        }
    }

    [Fact]
    public void ADM0007_rejects_a_permission_declared_twice()
    {
        var builder = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Perm = new PermissionDefinition("orders.read", "A"), Perm2 = new PermissionDefinition("orders.read", "B") });

        Action build = () => builder.Build();

        build.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.DuplicatePermission);
    }

    [Fact]
    public void ADM0010_rejects_navigation_that_requires_an_undeclared_permission()
    {
        var builder = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Nav = new NavigationItem("orders.list", "Orders", "/orders", Permission: "orders.read") });

        Action build = () => builder.Build();

        build.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.UndeclaredNavigationPermission);
    }

    [Fact]
    public void Manifest_includes_the_platform_admin_access_permission()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection()).Build();

        manifest.Permissions.Should().ContainSingle(p => p.Name == AdminPermissions.AdminAccess);
    }

    [Fact]
    public void ADM0009_rejects_module_endpoints_without_a_permission_of_their_own()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders", "GET", admin: true, module: "orders", AdminPermissions.AdminAccess));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess]);

        validate.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.UnprotectedEndpoint);
    }

    [Fact]
    public void ADM0009_rejects_module_endpoints_that_require_an_undeclared_permission()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders", "GET", admin: true, module: "orders", AdminPermissions.AdminAccess, "orders.read"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess]);

        validate.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.UnprotectedEndpoint && e.Message.Contains("'orders.read'"));
    }

    [Fact]
    public void Module_endpoints_with_a_declared_permission_pass()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders", "GET", admin: true, module: "orders", AdminPermissions.AdminAccess, "orders.read"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, "orders.read"]);

        validate.Should().NotThrow();
    }

    private static RouteEndpoint Endpoint(string pattern, string method, bool admin, string? module = null, params string[] permissions)
    {
        var metadata = new List<object> { new HttpMethodMetadata([method]) };
        if (admin)
        {
            metadata.Add(AdminEndpointMetadata.Instance);
        }

        if (module is not null)
        {
            metadata.Add(new AdminModuleEndpointMetadata(module));
        }

        metadata.AddRange(permissions.Select(p => new AdminPermissionMetadata(p)));

        return new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), 0, new EndpointMetadataCollection(metadata), $"{method} {pattern}");
    }

    private sealed class TestModule(string id, params string[] dependencies) : IAdminModule
    {
        public NavigationItem? Nav { get; init; }

        public PermissionDefinition? Perm { get; init; }

        public PermissionDefinition? Perm2 { get; init; }

        public AdminModuleDescriptor Descriptor { get; } =
            new(id, id, dependencies.Select(d => new AdminModuleDependency(d)).ToList());

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions)
        {
            if (Nav is not null)
            {
                contributions.Navigation(Nav);
            }

            foreach (PermissionDefinition? permission in new[] { Perm, Perm2 })
            {
                if (permission is not null)
                {
                    contributions.Permission(permission);
                }
            }
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }
}
