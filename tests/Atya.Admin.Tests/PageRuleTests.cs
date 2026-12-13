using System.Text.Json.Serialization;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>ADM0020–ADM0022, key naming and the defaults of declared pages.</summary>
public sealed class PageRuleTests
{
    private const string Read = "orders.read";
    private const string Write = "orders.write";

    public enum Kind
    {
        First,
        Second,
    }

    private static ListPageBuilder<Row> List(string id = "orders.list", string route = "/orders", string title = "Orders", string permission = Read) =>
        AdminPage.List<Row>(id, route, title, permission).From("/").Column(r => r.Name, "Name");

    private static DetailPageBuilder<Row> Detail(string route = "/orders/{id}", string title = "Order {name}") =>
        AdminPage.Detail<Row>("orders.detail", route, title, Read).From("/{id}").Field(r => r.Name, "Name");

    private static FormPageBuilder<Input> Form(string route = "/orders/new") =>
        AdminPage.Form<Input>("orders.create", route, "New order", Write).Submit(HttpMethod.Post, "/").Field(i => i.Name, "Name");

    private static AdminManifest Build(params IAdminPageBuilder[] pages) =>
        new AdminBuilder(new ServiceCollection()).AddModule(new PagesModule(pages)).Build();

    private static void Fails(string errorId, string message, params IAdminPageBuilder[] pages)
    {
        Action build = () => Build(pages);

        build.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == errorId && e.Message.Contains(message, StringComparison.Ordinal));
    }

    private static void Invalid(string message, IAdminPageBuilder page) => Fails(AdminErrorIds.InvalidPageDefinition, message, page);

    [Fact]
    public void Valid_pages_are_listed_in_declaration_order()
    {
        AdminManifest manifest = Build(List(), Detail(), Form());

        manifest.Pages.Select(p => (p.ModuleId, p.Definition.Id, p.Definition.Type)).Should().Equal(
            ("orders", "orders.list", "list"),
            ("orders", "orders.detail", "detail"),
            ("orders", "orders.create", "form"));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("orders.")]
    [InlineData("orders.List")]
    [InlineData("orders.my_list")]
    [InlineData("customers.list")]
    [InlineData("ordersx.list")]
    [InlineData("")]
    public void ADM0020_rejects_malformed_page_ids(string id) =>
        Fails(AdminErrorIds.InvalidPageId, "lowercase kebab-case", List(id: id));

    [Fact]
    public void ADM0020_rejects_a_duplicate_id() =>
        Fails(AdminErrorIds.InvalidPageId, "declared twice", List(), List(route: "/other"));

    [Fact]
    public void ADM0020_rejects_a_duplicate_route_even_with_another_parameter_name() =>
        Fails(AdminErrorIds.InvalidPageId, "both use the route", Detail(), List(route: "/Orders/{key}"));

    [Theory]
    [InlineData("orders")]
    [InlineData("/orders/")]
    [InlineData("//orders")]
    [InlineData("/orders/{}")]
    [InlineData("/orders/x-{id}")]
    [InlineData("/orders?x=1")]
    [InlineData("/")]
    public void ADM0021_rejects_bad_routes(string route) => Invalid("route", List(route: route));

    [Theory]
    [InlineData("/account")]
    [InlineData("/login")]
    [InlineData("/forgot-password")]
    [InlineData("/reset-password")]
    [InlineData("/accept-invite")]
    [InlineData("/confirm-email")]
    [InlineData("/users/{id}/orders")]
    [InlineData("/Roles")]
    [InlineData("/settings")]
    [InlineData("/audit")]
    [InlineData("/email")]
    [InlineData("/system")]
    [InlineData("/security-report")]
    public void ADM0021_rejects_routes_of_built_in_pages(string route) => Invalid("reserved", List(route: route));

    [Fact]
    public void ADM0021_rejects_a_route_with_a_repeated_parameter() => Invalid("twice", Detail(route: "/orders/{id}/{id}"));

    [Fact]
    public void ADM0021_rejects_undeclared_permissions()
    {
        Invalid("'orders.ghost'", List(permission: "orders.ghost"));
        Invalid("'orders.ghost'", List().Create("New", "/orders/new", "orders.ghost"));
        Invalid("'orders.ghost'", Detail().Edit("/orders/{id}/edit", "orders.ghost"));
        Invalid("'orders.ghost'", Detail().Action("Go", HttpMethod.Post, "/{id}/go", "orders.ghost"));
    }

    [Fact]
    public void ADM0021_rejects_empty_titles_and_labels()
    {
        Invalid("title", List(title: " "));
        Invalid("empty label", List().Column(r => r.Total, ""));
        Invalid("empty label", List().Filter(r => r.Paid, " "));
        Invalid("empty label", Detail().Field(r => r.Total, ""));
        Invalid("empty label", Form().Field(i => i.Note, ""));
        Invalid("no label", Detail().Action("", HttpMethod.Post, "/{id}/go", Write));
        Invalid("no label", List().Create("", "/orders/new", Write));
        Invalid("no title", Detail().Section("", ListSection.Of<Line>().From("/{id}/lines").Column(l => l.Product, "Product")));
    }

    [Fact]
    public void ADM0021_rejects_a_list_without_columns_and_a_form_without_fields()
    {
        Invalid("at least one column", AdminPage.List<Row>("orders.list", "/orders", "Orders", Read).From("/"));
        Invalid("at least one column", Detail().Section("Lines", ListSection.Of<Line>().From("/{id}/lines")));
        Invalid("at least one field", AdminPage.Form<Input>("orders.create", "/orders/new", "New", Write).Submit(HttpMethod.Post, "/"));
    }

    [Fact]
    public void ADM0021_rejects_missing_endpoints_and_other_submit_methods()
    {
        Invalid("no From", AdminPage.List<Row>("orders.list", "/orders", "Orders", Read).Column(r => r.Name, "Name"));
        Invalid("no From", AdminPage.Detail<Row>("orders.detail", "/orders/{id}", "Order", Read));
        Invalid("no Submit", AdminPage.Form<Input>("orders.create", "/orders/new", "New", Write).Field(i => i.Name, "Name"));
        Invalid("POST or PUT", Form().Submit(HttpMethod.Delete, "/"));
    }

    [Fact]
    public void ADM0021_rejects_formats_that_do_not_fit_the_property_type()
    {
        Invalid("does not fit", List().Column(r => r.Total, "T", ValueFormat.Date()));
        Invalid("does not fit", List().Column(r => r.Paid, "T", ValueFormat.Money("EUR")));
        Invalid("does not fit", List().Column(r => r.CreatedOn, "T", ValueFormat.DateTime()));
        Invalid("does not fit", List().Column(r => r.Stock, "T", ValueFormat.YesNo()));
        Invalid("does not fit", List().Column(r => r.Stock, "T", ValueFormat.Badge(("1", Tone.Info))));
        Invalid("does not fit", List().Column(r => r.Total, "T", ValueFormat.User()));
        Invalid("does not fit", List().Column(r => r.Tags, "T"));
        Invalid("does not fit", Detail().Field(r => r.Sku, "T", ValueFormat.Number()));
        Invalid("decimals", List().Column(r => r.Total, "T", ValueFormat.Number(-1)));
        Invalid("distinct", List().Column(r => r.Sku, "T", ValueFormat.Badge()));
        Invalid("distinct", List().Column(r => r.Sku, "T", ValueFormat.Badge(("a", Tone.Info), ("a", Tone.Danger))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("E1R")]
    public void ADM0021_rejects_money_without_a_three_letter_currency(string currency)
    {
        Invalid("three-letter currency", List().Column(r => r.Total, "T", ValueFormat.Money(currency)));
        Invalid("three-letter currency", Form().Field(i => i.Price, "Price", currency: currency));
    }

    [Fact]
    public void ADM0021_rejects_a_choice_without_options()
    {
        Invalid("without options", List().Filter(r => r.Sku, "Sku"));
        Invalid("without options", List().Filter(r => r.Sku, "Sku", []));
        Invalid("without options", Form().Field(i => i.Note, "Note", options: []));
        Invalid("distinct", Form().Field(i => i.Note, "Note", options: ["a", "a"]));
    }

    [Fact]
    public void ADM0021_rejects_filters_and_inputs_that_do_not_fit()
    {
        Invalid("filters work on", List().Filter(r => r.Stock, "Stock"));
        Invalid("takes no options", List().Filter(r => r.Paid, "Paid", ["yes"]));
        Invalid("has no input", Form().Field(i => i.DeliveredAt, "Delivered"));
        Invalid("multiline", Form().Field(i => i.Price, "Price", multiline: true));
        Invalid("maxLength", Form().Field(i => i.Price, "Price", maxLength: 3));
        Invalid("maxLength", Form().Field(i => i.Note, "Note", maxLength: 0));
        Invalid("min or max", Form().Field(i => i.Note, "Note", min: 1));
        Invalid("greater than", Form().Field(i => i.Price, "Price", min: 2, max: 1));
        Invalid("currency", Form().Field(i => i.Note, "Note", currency: "EUR"));
        Invalid("declared twice", Form().Field(i => i.Name, "Again"));
        Invalid("declared twice", List().Column(r => r.Name, "Again"));
    }

    [Fact]
    public void ADM0021_rejects_nested_and_ignored_properties()
    {
        Invalid("nested", List().Column(r => r.Name.Length, "Length"));
        Invalid("[JsonIgnore]", List().Column(r => r.Hidden, "Hidden"));
        Action label = () => ValueFormat.User((Row r) => r.Name.ToUpperInvariant());
        label.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.InvalidPageDefinition);
    }

    [Fact]
    public void ADM0021_rejects_placeholders_that_cannot_be_resolved()
    {
        Invalid("'{id}'", List().From("/{id}"));
        Invalid("'{nope}'", List().RowLink("/orders/{nope}"));
        Invalid("'{nope}'", List().Column(r => r.Sku, "Sku", ValueFormat.Link("/x/{nope}")));
        Invalid("'{id}'", List().Create("New", "/orders/{id}/new", Write));
        Invalid("'{nope}'", Detail(title: "Order {nope}"));
        Invalid("'{name}'", Detail().From("/{name}"));
        Invalid("'{name}'", Detail().Action("Go", HttpMethod.Post, "/{name}/go", Write));
        Invalid("'{nope}'", Detail().Action("Go", HttpMethod.Post, "/{id}/go", Write, after: AfterAction.GoTo("/x/{nope}")));
        Invalid("'{nope}'", Detail().Edit("/orders/{nope}/edit", Write));
        Invalid("'{nope}'", Detail().Section("Lines", ListSection.Of<Line>().From("/{nope}/lines").Column(l => l.Product, "Product")));
        Invalid("'{id}'", Form().Load("/{id}"));
        Invalid("malformed", Form().AfterSave("/orders/{id"));
        Invalid("start with", List().RowLink("https://example.test/{id}"));
        Invalid("start with", List().RowLink("//example.test/{id}"));
        Invalid("query string", List().From("/?a=1"));
        Invalid("user label", Detail().Field(r => r.Sku, "Owner", ValueFormat.User((Line l) => l.Product)));
    }

    [Fact]
    public void Placeholders_may_use_row_parent_and_response_fields_where_allowed()
    {
        Action build = () => Build(
            List().RowLink("/orders/{id}").Column(r => r.Sku, "Sku", ValueFormat.Link("/products/{stock-code}")),
            Detail()
                .Section("Lines", ListSection.Of<Line>()
                    .From("/{name}/lines")
                    .Column(l => l.Product, "Product")
                    .RowLink("/x/{product}/{name}/{id}"))
                .Action("Copy", HttpMethod.Post, "/{id}/copy", Write, after: AfterAction.GoTo("/orders/{stock-code}")),
            Form().AfterSave("/orders/{whateverTheResponseHas}"));

        build.Should().NotThrow();
    }

    [Theory]
    [InlineData("GET", "/api/admin/orders", null)]
    [InlineData("GET", "/api/admin/orders/{id:guid}", "orders.detail")]
    [InlineData("POST", "/api/admin/orders/{key}/cancel", "orders.detail")]
    public void ADM0022_requires_every_endpoint_a_page_uses(string method, string pattern, string? missingPage)
    {
        AdminManifest manifest = Build(List(), Detail().Action("Cancel", HttpMethod.Post, "/{id}/cancel", Write));
        var all = new (string Method, string Pattern)[]
        {
            ("GET", "/api/admin/orders"),
            ("GET", "/api/admin/orders/{id:guid}"),
            ("POST", "/api/admin/orders/{key}/cancel"),
        };
        var endpoints = new DefaultEndpointDataSource(all
            .Where(e => missingPage is null || e != (method, pattern))
            .Select(e => Endpoint(e.Method, e.Pattern, "orders"))
            .ToArray<Endpoint>());

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, Read, Write], manifest.Pages);

        if (missingPage is null)
        {
            validate.Should().NotThrow();
        }
        else
        {
            validate.Should().Throw<AdminConfigurationException>()
                .Where(e => e.ErrorId == AdminErrorIds.UnknownPageEndpoint && e.Message.Contains($"'{missingPage}'", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void ADM0022_ignores_endpoints_of_other_modules_and_other_methods()
    {
        AdminManifest manifest = Build(Form());
        var endpoints = new DefaultEndpointDataSource(
            Endpoint("PUT", "/api/admin/orders", "orders"),
            Endpoint("POST", "/api/admin/orders", "customers"));

        Action validate = () => AdminEndpointValidator.Validate(endpoints, "/api/admin", [AdminPermissions.AdminAccess, Read, Write], manifest.Pages);

        validate.Should().Throw<AdminConfigurationException>().Which.ErrorId.Should().Be(AdminErrorIds.UnknownPageEndpoint).And.Be("ADM0022");
    }

    [Theory]
    [InlineData(typeof(PageWithoutEndpointModule), AdminErrorIds.UnknownPageEndpoint)]
    [InlineData(typeof(UnauditedModule), AdminErrorIds.UnauditedEndpoint)]
    public async Task A_web_app_does_not_start_when_an_endpoint_check_fails(Type module, string errorId)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Admin"] = "Host=127.0.0.1;Port=1;Database=unused;Username=x;Password=x;Timeout=1" });
        builder.Services.AddAtyaAdmin(admin => admin.AddModule((IAdminModule)Activator.CreateInstance(module)!));
        await using WebApplication app = builder.Build();
        app.MapAtyaAdmin();

        Func<Task> start = () => app.StartAsync(TestContext.Current.CancellationToken);

        (await start.Should().ThrowAsync<AdminConfigurationException>()).Which.ErrorId.Should().Be(errorId);
    }

    [Fact]
    public void Keys_are_the_camel_case_property_name_or_JsonPropertyName()
    {
        AdminPageList list = Build(List().Column(r => r.CreatedOn, "Created").Column(r => r.Sku, "Sku").DefaultSort(r => r.Sku, descending: true))
            .Pages[0].Definition.List!;

        list.Columns.Select(c => c.Key).Should().Equal("name", "createdOn", "stock-code");
        list.DefaultSort.Should().Be(new AdminPageSort("stock-code", "desc"));
    }

    [Fact]
    public void Default_formats_follow_the_property_type()
    {
        AdminPageList list = Build(AdminPage.List<Row>("orders.list", "/orders", "Orders", Read).From("/")
            .Column(r => r.Id, "a")
            .Column(r => r.Name, "b")
            .Column(r => r.Stock, "c")
            .Column(r => r.Big, "d")
            .Column(r => r.Total, "e")
            .Column(r => r.CreatedOn, "f")
            .Column(r => r.CreatedAt, "g")
            .Column(r => r.LocalAt, "h")
            .Column(r => r.Paid, "i")
            .Column(r => r.Kind, "j")
            .Column(r => r.ShippedOn, "k")).Pages[0].Definition.List!;

        list.Columns.Select(c => c.Format.Kind).Should().Equal("text", "text", "number", "number", "number", "date", "dateTime", "dateTime", "yesNo", "text", "date");
        list.Columns.Should().OnlyContain(c => c.Sortable);
    }

    [Fact]
    public void Form_field_kinds_and_required_follow_the_property_type()
    {
        AdminPageForm form = Build(AdminPage.Form<Input>("orders.create", "/orders/new", "New", Write)
            .Submit(HttpMethod.Post, "/")
            .Field(i => i.Name, "a")
            .Field(i => i.Note, "b", multiline: true)
            .Field(i => i.Count, "c")
            .Field(i => i.Big, "d")
            .Field(i => i.Price, "e", currency: "EUR")
            .Field(i => i.Weight, "f")
            .Field(i => i.DueOn, "g")
            .Field(i => i.Gift, "h")
            .Field(i => i.State, "i", options: ["First"])
            .Field(i => i.Optional, "j", required: true)).Pages[0].Definition.Form!;

        form.Fields.Select(f => (f.Kind, f.Required)).Should().Equal(
            ("text", true),
            ("textarea", false),
            ("number", true),
            ("number", false),
            ("money", true),
            ("number", false),
            ("date", false),
            ("boolean", false),
            ("choice", true),
            ("number", true));
    }

    private static RouteEndpoint Endpoint(string method, string pattern, string module) =>
        new(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse(pattern),
            0,
            new EndpointMetadataCollection(
                new HttpMethodMetadata([method]),
                AdminEndpointMetadata.Instance,
                new AdminAuditAction("test.write"),
                new AdminModuleEndpointMetadata(module),
                new AdminPermissionMetadata(Read)),
            $"{method} {pattern}");

    public sealed record Row(
        Guid Id,
        string Name,
        [property: JsonPropertyName("stock-code")] string Sku,
        int Stock,
        long Big,
        decimal Total,
        DateOnly CreatedOn,
        DateTimeOffset CreatedAt,
        DateTime LocalAt,
        bool Paid,
        Kind Kind,
        DateOnly? ShippedOn,
        string[] Tags,
        [property: JsonIgnore] string Hidden);

    public sealed record Line(string Product);

    public sealed record Input(
        string Name,
        string? Note,
        int Count,
        long? Big,
        decimal Price,
        decimal? Weight,
        DateOnly? DueOn,
        bool Gift,
        Kind State,
        int? Optional,
        DateTimeOffset? DeliveredAt);

    private sealed class PageWithoutEndpointModule : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions)
        {
            contributions.Permission(new PermissionDefinition(Read, "View orders"));
            contributions.Page(List());
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }

    private sealed class UnauditedModule : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions) =>
            contributions.Permission(new PermissionDefinition(Read, "View orders"));

        public void MapEndpoints(RouteGroupBuilder group) => group.MapPost("/", () => Results.Ok()).RequirePermission(Read);
    }

    private sealed class PagesModule(IReadOnlyList<IAdminPageBuilder> pages) : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions)
        {
            contributions.Permission(new PermissionDefinition(Read, "View orders"));
            contributions.Permission(new PermissionDefinition(Write, "Manage orders"));
            foreach (IAdminPageBuilder page in pages)
            {
                contributions.Page(page);
            }
        }

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
    }
}
