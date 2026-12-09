using Atya.Admin.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

public sealed class ProfileFieldRuleTests
{
    private static ProfileFieldDefinition Text(string key = "orders.department", string label = "Department") =>
        new(key, label, ProfileFieldType.Text);

    private static Action BuildWith(params ProfileFieldDefinition[] fields) =>
        () => new AdminBuilder(new ServiceCollection())
            .AddModule(new FieldModule("users"))
            .AddModule(new FieldModule("orders", fields))
            .Build();

    private static void Rejects(Action build, string errorId) =>
        build.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(errorId);

    [Fact]
    public void Valid_fields_are_listed_in_module_order_then_by_Order()
    {
        AdminManifest manifest = new AdminBuilder(new ServiceCollection())
            .AddModule(new FieldModule("users", new ProfileFieldDefinition("users.nickname", "Nick", ProfileFieldType.Text, Order: 5)))
            .AddModule(new FieldModule("orders", Text("orders.b") with { Order = 2 }, Text("orders.a") with { Order = 1 }))
            .Build();

        manifest.ProfileFields.Select(f => f.Definition.Key).Should().Equal("users.nickname", "orders.a", "orders.b");
        manifest.ProfileFields[1].ModuleId.Should().Be("orders");
    }

    [Theory]
    [InlineData("Orders.department")]
    [InlineData("orders")]
    [InlineData("orders.")]
    [InlineData("orders.Dept")]
    [InlineData("orders.dept_x")]
    [InlineData("customers.department")]
    [InlineData("ordersx.department")]
    [InlineData("")]
    public void ADM0016_rejects_malformed_keys_and_keys_of_another_module(string key) =>
        Rejects(BuildWith(Text(key)), AdminErrorIds.InvalidProfileFieldKey);

    [Theory]
    [InlineData("orders.password")]
    [InlineData("orders.client-secret")]
    [InlineData("orders.auth-token")]
    [InlineData("orders.apikey")]
    [InlineData("orders.api-key")]
    [InlineData("orders.connection-string")]
    [InlineData("orders.private-key")]
    public void ADM0016_rejects_keys_that_look_like_secrets(string key) =>
        BuildWith(Text(key)).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.InvalidProfileFieldKey && e.Message.Contains("looks like a secret", StringComparison.Ordinal));

    [Fact]
    public void ADM0017_rejects_duplicate_keys() =>
        BuildWith(Text(), Text()).Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.DuplicateProfileField && e.Message.Contains("'orders.department'", StringComparison.Ordinal));

    [Fact]
    public void ADM0017_rejects_the_same_key_from_two_modules()
    {
        Action build = () => new AdminBuilder(new ServiceCollection())
            .AddModule(new FieldModule("users", Text("users.x")))
            .AddModule(new FieldModule("orders", Text("users.x")))
            .Build();

        Rejects(build, AdminErrorIds.InvalidProfileFieldKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void ADM0018_rejects_an_empty_label(string label) =>
        Rejects(BuildWith(Text(label: label)), AdminErrorIds.InvalidProfileFieldDefinition);

    [Fact]
    public void ADM0018_rejects_min_or_max_on_a_non_number_field()
    {
        Rejects(BuildWith(Text() with { Min = 1 }), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Text() with { Max = 1 }), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(new ProfileFieldDefinition("orders.d", "D", ProfileFieldType.Date, Min: 1)), AdminErrorIds.InvalidProfileFieldDefinition);
    }

    [Fact]
    public void ADM0018_rejects_min_above_max()
    {
        Rejects(BuildWith(new ProfileFieldDefinition("orders.n", "N", ProfileFieldType.Number, Min: 10, Max: 5)), AdminErrorIds.InvalidProfileFieldDefinition);
        BuildWith(new ProfileFieldDefinition("orders.n", "N", ProfileFieldType.Number, Min: 5, Max: 5)).Should().NotThrow();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2001)]
    public void ADM0018_rejects_a_max_length_out_of_range(int maxLength) =>
        Rejects(BuildWith(Text() with { MaxLength = maxLength }), AdminErrorIds.InvalidProfileFieldDefinition);

    [Fact]
    public void ADM0018_accepts_the_max_length_bounds_and_rejects_it_on_other_types()
    {
        BuildWith(Text() with { MaxLength = 1 }).Should().NotThrow();
        BuildWith(Text() with { MaxLength = 2000 }).Should().NotThrow();
        Rejects(BuildWith(new ProfileFieldDefinition("orders.n", "N", ProfileFieldType.Number, MaxLength: 10)), AdminErrorIds.InvalidProfileFieldDefinition);
    }

    [Fact]
    public void ADM0018_rejects_options_on_a_non_choice_field() =>
        Rejects(BuildWith(Text() with { Options = ["a"] }), AdminErrorIds.InvalidProfileFieldDefinition);

    [Fact]
    public void ADM0018_rejects_bad_choice_options()
    {
        ProfileFieldDefinition Choice(IReadOnlyList<string>? options) => new("orders.c", "C", ProfileFieldType.Choice, Options: options);

        Rejects(BuildWith(Choice(null)), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice([])), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice(["a", ""])), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice(["a", " "])), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice(["a", "a"])), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice([new string('x', 101)])), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Choice(Enumerable.Range(0, 101).Select(i => $"o{i}").ToList())), AdminErrorIds.InvalidProfileFieldDefinition);
        BuildWith(Choice([new string('x', 100)])).Should().NotThrow();
        BuildWith(Choice(Enumerable.Range(0, 100).Select(i => $"o{i}").ToList())).Should().NotThrow();
    }

    [Fact]
    public void ADM0018_rejects_an_undefined_EditableBy()
    {
        Rejects(BuildWith(Text() with { EditableBy = (ProfileFieldEditors)0 }), AdminErrorIds.InvalidProfileFieldDefinition);
        Rejects(BuildWith(Text() with { EditableBy = (ProfileFieldEditors)8 }), AdminErrorIds.InvalidProfileFieldDefinition);
        BuildWith(Text() with { EditableBy = ProfileFieldEditors.User }).Should().NotThrow();
        BuildWith(Text() with { EditableBy = ProfileFieldEditors.AdminAndUser }).Should().NotThrow();
    }

    [Fact]
    public void ADM0019_requires_the_users_module()
    {
        Action build = () => new AdminBuilder(new ServiceCollection()).AddModule(new FieldModule("orders", Text())).Build();

        build.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.ProfileFieldsWithoutUsersModule && e.Message.Contains("Users module", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_fields_the_users_module_is_not_required() =>
        ((Action)(() => new AdminBuilder(new ServiceCollection()).AddModule(new FieldModule("orders")).Build())).Should().NotThrow();

    private sealed class FieldModule(string id, params ProfileFieldDefinition[] fields) : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new(id, id, []);

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions)
        {
            foreach (ProfileFieldDefinition field in fields)
            {
                contributions.ProfileField(field);
            }
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }
}
