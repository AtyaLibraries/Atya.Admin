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

    private static RouteEndpoint Endpoint(string pattern, string method, bool admin)
    {
        var metadata = new List<object> { new HttpMethodMetadata([method]) };
        if (admin)
        {
            metadata.Add(AdminEndpointMetadata.Instance);
        }

        return new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(pattern), 0, new EndpointMetadataCollection(metadata), $"{method} {pattern}");
    }

    private sealed class TestModule(string id, params string[] dependencies) : IAdminModule
    {
        public NavigationItem? Nav { get; init; }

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
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }
}
