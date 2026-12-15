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
        Invalid("distinct", List().Column(r => r.Sku, "T", ValueFormat.Badge(Array.Empty<(string, Tone)>())));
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

    [Fact]
    public void Filter_field_and_badge_options_carry_labels_and_plain_values_label_themselves()
    {
        IReadOnlyList<string> states = ["a", "b"];
        AdminManifest manifest = Build(
            List()
                .Column(r => r.Sku, "Sku", ValueFormat.Badge(("open", "Open", Tone.Info), ("in-progress", "In progress", Tone.Warning)))
                .Column(r => r.Kind, "Kind", ValueFormat.Badge(("First", Tone.Info)))
                .Filter(r => r.Sku, "Sku", [("open", "Open"), ("in-progress", "In progress")])
                .Filter(r => r.Kind, "Kind", Choices.Of(states)),
            Form().Field(i => i.Note, "Note", options: Choices.Of(("low", "Low"))).Field(i => i.State, "State", options: ["First"]));

        AdminPageList list = manifest.Pages[0].Definition.List!;
        list.Columns[1].Format.Options.Should().Equal(new AdminPageOption("open", "Open"), new AdminPageOption("in-progress", "In progress"));
        list.Columns[1].Format.Tones.Should().Contain("in-progress", "warning");
        list.Columns[2].Format.Options.Should().Equal(new AdminPageOption("First", "First"));
        list.Filters[0].Options.Should().Equal(new AdminPageOption("open", "Open"), new AdminPageOption("in-progress", "In progress"));
        list.Filters[1].Options.Should().Equal(new AdminPageOption("a", "a"), new AdminPageOption("b", "b"));
        manifest.Pages[1].Definition.Form!.Fields[1].Options.Should().Equal(new AdminPageOption("low", "Low"));
        manifest.Pages[1].Definition.Form!.Fields[2].Options.Should().Equal(new AdminPageOption("First", "First"));
    }

    [Fact]
    public void ADM0021_rejects_choices_without_labels_or_with_repeated_values()
    {
        Invalid("needs a label", List().Filter(r => r.Sku, "Sku", [("a", " ")]));
        Invalid("needs a label", Form().Field(i => i.Note, "Note", options: [("a", "")]));
        Invalid("distinct", Form().Field(i => i.Note, "Note", options: [("a", "A"), ("a", "B")]));
        Invalid("needs a label", List().Column(r => r.Sku, "Sku", ValueFormat.Badge(("a", "", Tone.Info))));
    }

    [Fact]
    public void A_template_column_keeps_its_own_key_for_sorting()
    {
        AdminPageColumn column = Build(List().Column(r => r.Stock, "Number", ValueFormat.Template("HD-{stock}-{name}")))
            .Pages[0].Definition.List!.Columns[1];

        column.Should().Match<AdminPageColumn>(c => c.Key == "stock" && c.Sortable);
        column.Format.Kind.Should().Be("template");
        column.Format.Template.Should().Be("HD-{stock}-{name}");

        Action section = () => Build(Detail().Section("Lines", ListSection.Of<Line>()
            .From("/{id}/lines")
            .Column(l => l.Number, "Line", ValueFormat.Template("{name}-{number}"))));
        section.Should().NotThrow();
    }

    [Fact]
    public void ADM0021_rejects_bad_text_templates()
    {
        Invalid("the template of column 'stock'", List().Column(r => r.Stock, "N", ValueFormat.Template("HD-{nope}")));
        Invalid("the template of field 'stock'", Detail().Field(r => r.Stock, "N", ValueFormat.Template("HD-{nope}")));
        Invalid("malformed", List().Column(r => r.Stock, "N", ValueFormat.Template("HD-{stock")));
        Invalid("is empty", List().Column(r => r.Stock, "N", ValueFormat.Template(" ")));
        Invalid("does not fit", List().Column(r => r.Tags, "N", ValueFormat.Template("x")));
    }

    [Fact]
    public void Links_section_create_and_visibility_are_in_the_manifest()
    {
        AdminPageDetail detail = Build(Detail()
            .Action("Reopen", HttpMethod.Post, "/{id}/reopen", Write, visibleWhen: r => r.CanReopen)
            .Action("Close", HttpMethod.Post, "/{id}/close", Write)
            .Link("Add comment", "/orders/{id}/comments/new", Write, visibleWhen: r => r.Paid)
            .Section("Lines", ListSection.Of<Line>()
                .From("/{id}/lines")
                .Column(l => l.Product, "Product")
                .Create("New line", "/orders/{id}/{stock-code}/new", Write)))
            .Pages[0].Definition.Detail!;

        detail.Actions.Select(a => a.VisibleWhen).Should().Equal("can-reopen", null);
        detail.Links.Should().Equal(new AdminPageLink("Add comment", "/orders/{id}/comments/new", Write, "paid"));
        detail.Sections[0].List.Create.Should().Be(new AdminPageCreate("New line", "/orders/{id}/{stock-code}/new", Write));
    }

    [Fact]
    public void ADM0021_rejects_bad_links_section_create_buttons_and_visibility()
    {
        static ListSectionBuilder<Line> Lines() => ListSection.Of<Line>().From("/{id}/lines").Column(l => l.Product, "Product");

        Invalid("'orders.ghost'", Detail().Link("Go", "/orders/{id}/go", "orders.ghost"));
        Invalid("'orders.ghost'", Detail().Section("Lines", Lines().Create("New", "/x", "orders.ghost")));
        Invalid("no label", Detail().Link(" ", "/x", Write));
        Invalid("no label", Detail().Section("Lines", Lines().Create("", "/x", Write)));
        Invalid("'{nope}'", Detail().Link("Go", "/orders/{nope}", Write));
        Invalid("start with", Detail().Link("Go", "https://example.test", Write));
        // A section's create route resolves from the parent object, not from the section's rows.
        Invalid("'{product}'", Detail().Section("Lines", Lines().Create("New", "/x/{product}", Write)));
        Invalid("nested", Detail().Action("Go", HttpMethod.Post, "/{id}/go", Write, visibleWhen: r => r.Name.Length > 0));
        Invalid("nested", Detail().Link("Go", "/x", Write, visibleWhen: r => !r.Paid));
        Invalid("[JsonIgnore]", Detail().Link("Go", "/x", Write, visibleWhen: r => r.Secret));
    }

    [Fact]
    public void A_user_input_is_in_the_manifest_with_its_permission()
    {
        AdminPageForm form = Build(Form()
            .Field(i => i.Owner, "Owner", input: FormInput.User(permission: Read))
            .Field(i => i.Reviewer, "Reviewer", input: FormInput.User()))
            .Pages[0].Definition.Form!;

        form.Fields.Skip(1).Select(f => (f.Kind, f.Required, f.UserPermission)).Should().Equal(
            ("user", true, Read),
            ("user", false, null));
    }

    [Fact]
    public void ADM0021_rejects_misused_user_inputs()
    {
        Invalid("needs a Guid", Form().Field(i => i.Note, "Note", input: FormInput.User()));
        Invalid("takes no options", Form().Field(i => i.Owner, "Owner", options: ["a"], input: FormInput.User()));
        Invalid("'orders.ghost'", Form().Field(i => i.Owner, "Owner", input: FormInput.User("orders.ghost")));
        Invalid("takes no default", Form().Field(i => i.Owner, "Owner", input: FormInput.User(), defaultValue: Guid.NewGuid()));
        Invalid("maxLength", Form().Field(i => i.Owner, "Owner", maxLength: 3, input: FormInput.User()));
        Invalid("FormInput.User()", Form().Field(i => i.Owner, "Owner"));
    }

    [Fact]
    public void Default_values_start_a_new_form_only()
    {
        static FormPageBuilder<Input> Fields(FormPageBuilder<Input> form) => form
            .Field(i => i.Note, "Note", defaultValue: "hello")
            .Field(i => i.Count, "Count", min: 0, defaultValue: 3)
            .Field(i => i.Price, "Price", defaultValue: 2.5)
            .Field(i => i.DueOn, "Due", defaultValue: new DateOnly(2026, 3, 1))
            .Field(i => i.Gift, "Gift", defaultValue: true)
            .Field(i => i.State, "State", options: ["First", "Second"], defaultValue: "Second")
            .Field(i => i.Optional, "Priority", options: ["1", "2"], defaultValue: 2);

        object?[] values = [.. Build(Fields(Form())).Pages[0].Definition.Form!.Fields.Select(f => f.DefaultValue)];
        object?[] expected = [null, "hello", 3m, 2.5m, "2026-03-01", true, "Second", "2"];
        values.Should().Equal(expected);

        Build(Fields(Form().Load("/"))).Pages[0].Definition.Form!.Fields.Should().OnlyContain(f => f.DefaultValue == null);
    }

    [Fact]
    public void ADM0021_rejects_default_values_that_do_not_fit()
    {
        Invalid("does not fit", Form().Field(i => i.Note, "Note", defaultValue: 1));
        Invalid("does not fit", Form().Field(i => i.Count, "Count", defaultValue: "1"));
        Invalid("does not fit", Form().Field(i => i.Count, "Count", defaultValue: 1.5));
        Invalid("does not fit", Form().Field(i => i.Count, "Count", defaultValue: long.MaxValue));
        Invalid("does not fit", Form().Field(i => i.Price, "Price", defaultValue: double.NaN));
        Invalid("does not fit", Form().Field(i => i.DueOn, "Due", defaultValue: "2026-01-01"));
        Invalid("does not fit", Form().Field(i => i.Gift, "Gift", defaultValue: "yes"));
        Invalid("not one of its options", Form().Field(i => i.Note, "Note", options: ["a"], defaultValue: "b"));
        Invalid("outside its min and max", Form().Field(i => i.Count, "Count", min: 1, defaultValue: 0));
        Invalid("longer than its maxLength", Form().Field(i => i.Note, "Note", maxLength: 2, defaultValue: "abc"));
    }

    [Theory]
    [InlineData("tickets")]
    [InlineData("Ticket")]
    [InlineData("")]
    public void ADM0025_rejects_an_unknown_navigation_icon(string icon)
    {
        Action build = () => new AdminBuilder(new ServiceCollection()).AddModule(new IconModule(icon)).Build();

        build.Should().Throw<AdminConfigurationException>()
            .Where(e => e.ErrorId == AdminErrorIds.UnknownNavigationIcon && e.Message.Contains($"'{icon}'", StringComparison.Ordinal) && e.Message.Contains("ticket", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ticket")]
    [InlineData(null)]
    public void A_known_navigation_icon_or_none_is_accepted(string? icon)
    {
        Action build = () => new AdminBuilder(new ServiceCollection()).AddModule(new IconModule(icon)).Build();

        build.Should().NotThrow();
    }

    [Fact]
    public void The_server_and_the_admin_UI_have_the_same_icon_names()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Atya.Admin.slnx")))
        {
            root = root.Parent;
        }

        string source = File.ReadAllText(Path.Combine(root!.FullName, "frontend", "admin", "src", "shell", "icons.ts"));
        string set = source[source.IndexOf("const icons", StringComparison.Ordinal)..];
        set = set[..set.IndexOf("};", StringComparison.Ordinal)];
        IEnumerable<string> names = set.Split('\n')
            .Skip(1)
            .Select(line => line.Split(':')[0].Trim().Trim('"'))
            .Where(name => name.Length > 0);

        names.Should().BeEquivalentTo(AdminModuleGraph.NavigationIcons);
    }

    private sealed class IconModule(string? icon) : IAdminModule
    {
        public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void Contribute(IAdminContributions contributions) =>
            contributions.Navigation(new NavigationItem("orders.list", "Orders", "/orders", Icon: icon));

        public void MapEndpoints(RouteGroupBuilder group)
        {
        }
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
        [property: JsonIgnore] string Hidden,
        [property: JsonPropertyName("can-reopen")] bool CanReopen,
        [property: JsonIgnore] bool Secret);

    public sealed record Line(string Product, int Number);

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
        DateTimeOffset? DeliveredAt,
        Guid Owner,
        Guid? Reviewer);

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
