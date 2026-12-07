using Atya.Admin.Audit;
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

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public void ADM0014_rejects_state_changing_admin_endpoints_without_an_audit_action(string method)
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders/{id}", method, admin: true, audited: false, module: "orders", AdminPermissions.AdminAccess, "orders.write"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, "orders.write"]);

        validate.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.UnauditedEndpoint).And.Be("ADM0014");
    }

    [Fact]
    public void ADM0014_also_covers_platform_endpoints_that_are_not_in_a_module()
    {
        var endpoints = new DefaultEndpointDataSource(Endpoint("/api/admin/auth/login", "POST", admin: true, audited: false));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin");

        validate.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be("ADM0014");
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    public void Read_only_admin_endpoints_need_no_audit_action(string method)
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders", method, admin: true, audited: false, module: "orders", AdminPermissions.AdminAccess, "orders.read"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, "orders.read"]);

        validate.Should().NotThrow();
    }

    [Fact]
    public void Audited_state_changing_admin_endpoints_pass()
    {
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("/api/admin/orders/{id}", "DELETE", admin: true, audited: true, module: "orders", AdminPermissions.AdminAccess, "orders.write"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, "orders.write"]);

        validate.Should().NotThrow();
    }

    private static SettingDefinition IntSetting(string key = "orders.list.page-size", object? defaultValue = null, long? min = null, long? max = null, string? permission = null) =>
        new(key, "Page size", SettingType.Integer, defaultValue ?? 20L, Min: min, Max: max, Permission: permission);

    private static Action BuildWith(params SettingDefinition[] settings) =>
        () => new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Perm = new PermissionDefinition("orders.read", "Read"), Settings = settings })
            .Build();

    [Fact]
    public void Manifest_lists_declared_settings_with_their_module()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Settings = [IntSetting()] })
            .Build();

        manifest.Settings.Should().ContainSingle().Which.Should().BeEquivalentTo(new AdminSettingInfo("orders", IntSetting()));
    }

    [Theory]
    [InlineData("orders.list.page-size")]
    [InlineData("orders.page-size")]
    [InlineData("orders.a.b.c1")]
    public void Valid_setting_keys_pass(string key) => BuildWith(IntSetting(key)).Should().NotThrow();

    [Theory]
    [InlineData("Orders.list.page-size")]
    [InlineData("orders")]
    [InlineData("orders.")]
    [InlineData("orders.list.Page")]
    [InlineData("orders.list.page_size")]
    [InlineData("orders..size")]
    [InlineData("customers.list.page-size")]
    [InlineData("ordersx.list.page-size")]
    [InlineData("")]
    public void ADM0011_rejects_malformed_keys_and_keys_of_another_module(string key) =>
        BuildWith(IntSetting(key)).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingKey);

    [Theory]
    [InlineData("orders.mail.password")]
    [InlineData("orders.mail.smtp-password-hint")]
    [InlineData("orders.secret.value")]
    [InlineData("orders.api.client-secret")]
    [InlineData("orders.auth.token")]
    [InlineData("orders.auth.refresh-token-ttl")]
    [InlineData("orders.payments.apikey")]
    [InlineData("orders.payments.api-key")]
    [InlineData("orders.db.connectionstring")]
    [InlineData("orders.db.connection-string")]
    [InlineData("orders.signing.private-key")]
    public void ADM0011_rejects_keys_that_look_like_secrets(string key) =>
        BuildWith(IntSetting(key)).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.InvalidSettingKey && e.Message.Contains("looks like a secret", StringComparison.Ordinal));

    [Fact]
    public void ADM0012_rejects_duplicate_setting_keys() =>
        BuildWith(IntSetting(), IntSetting()).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.DuplicateSetting && e.Message.Contains("'orders.list.page-size'", StringComparison.Ordinal));

    [Fact]
    public void Modules_may_use_the_same_group_and_name_under_their_own_prefix()
    {
        Action build = () => new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Settings = [IntSetting()] })
            .AddModule(new TestModule("orders-copy") { Settings = [IntSetting("orders-copy.list.page-size")] })
            .Build();

        build.Should().NotThrow();
    }

    [Fact]
    public void ADM0013_rejects_a_default_that_fails_the_settings_own_validation() =>
        BuildWith(IntSetting(defaultValue: 500L, min: 5, max: 100)).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.InvalidSettingDefinition && e.Message.Contains("Must be at most 100.", StringComparison.Ordinal));

    [Fact]
    public void ADM0013_rejects_a_default_of_the_wrong_type()
    {
        BuildWith(IntSetting(defaultValue: 20)).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(IntSetting(defaultValue: "20")).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.flag", "Flag", SettingType.Boolean, "yes")).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.name", "Name", SettingType.String, 5L)).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
    }

    [Fact]
    public void ADM0013_rejects_a_missing_default_only_when_the_setting_is_required()
    {
        BuildWith(new SettingDefinition("orders.list.name", "Name", SettingType.String, null)).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.name", "Name", SettingType.String, null, Required: false)).Should().NotThrow();
    }

    [Fact]
    public void ADM0013_rejects_a_choice_without_options_or_with_a_default_outside_them()
    {
        BuildWith(new SettingDefinition("orders.list.mode", "Mode", SettingType.Choice, "a")).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.mode", "Mode", SettingType.Choice, "a", Options: [])).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.mode", "Mode", SettingType.Choice, "c", Options: ["a", "b"])).Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);
        BuildWith(new SettingDefinition("orders.list.mode", "Mode", SettingType.Choice, "b", Options: ["a", "b"])).Should().NotThrow();
    }

    [Fact]
    public void ADM0013_rejects_min_above_max() =>
        BuildWith(IntSetting(defaultValue: 10L, min: 20, max: 5)).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.InvalidSettingDefinition && e.Message.Contains("Min (20)", StringComparison.Ordinal));

    [Fact]
    public void ADM0013_rejects_a_default_text_longer_than_its_max_length() =>
        BuildWith(new SettingDefinition("orders.list.name", "Name", SettingType.String, new string('a', 11), MaxLength: 10))
            .Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidSettingDefinition);

    [Fact]
    public void ADM0013_rejects_a_permission_that_no_module_declares()
    {
        BuildWith(IntSetting(permission: "orders.ghost")).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.InvalidSettingDefinition && e.Message.Contains("'orders.ghost'", StringComparison.Ordinal));
        BuildWith(IntSetting(permission: "orders.read")).Should().NotThrow();
    }

    [Fact]
    public async Task Default_settings_return_declared_defaults_and_refuse_unknown_keys()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection())
            .AddModule(new TestModule("orders") { Settings = [IntSetting(), new SettingDefinition("orders.list.flag", "Flag", SettingType.Boolean, true)] })
            .Build();
        var settings = new DefaultAdminSettings(manifest);
        CancellationToken ct = TestContext.Current.CancellationToken;

        (await settings.GetAsync<long>("orders.list.page-size", ct)).Should().Be(20);
        (await settings.GetAsync<int>("orders.list.page-size", ct)).Should().Be(20);
        (await settings.GetAsync<bool>("orders.list.flag", ct)).Should().BeTrue();
        Func<Task> unknown = async () => await settings.GetAsync<long>("orders.nope.x", ct);
        await unknown.Should().ThrowAsync<KeyNotFoundException>();
    }

    private static RouteEndpoint Endpoint(string pattern, string method, bool admin, string? module = null, params string[] permissions) =>
        Endpoint(pattern, method, admin, audited: true, module, permissions);

    private static RouteEndpoint Endpoint(string pattern, string method, bool admin, bool audited, string? module = null, params string[] permissions)
    {
        var metadata = new List<object> { new HttpMethodMetadata([method]) };
        if (admin)
        {
            metadata.Add(AdminEndpointMetadata.Instance);
        }

        if (audited)
        {
            metadata.Add(new AdminAuditAction("test.write"));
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

        public IReadOnlyList<SettingDefinition> Settings { get; init; } = [];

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

            foreach (SettingDefinition setting in Settings)
            {
                contributions.Setting(setting);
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
