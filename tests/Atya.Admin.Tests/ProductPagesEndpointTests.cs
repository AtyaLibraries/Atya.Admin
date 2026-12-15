using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.DemoHost;
using Atya.Admin.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Atya.Admin.Tests;

/// <summary>The demo <c>products</c> module: its pages in the manifest and the endpoints they use.</summary>
[Collection(PostgresGroup.Name)]
public sealed class ProductPagesEndpointTests(PostgresFixture postgres)
{
    private const string AdminEmail = "admin@example.test";
    private const string Password = "correct-horse-battery";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string ExpectedPages = """
        [
          {
            "id": "products.list", "moduleId": "products", "route": "/products", "title": "Products",
            "permission": "products.read", "type": "list",
            "list": {
              "endpoint": "/products",
              "columns": [
                { "key": "name", "label": "Name", "sortable": true, "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "sku", "label": "SKU", "sortable": true, "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "number", "label": "Number", "sortable": true, "format": { "kind": "template", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": "P-{number}" } },
                { "key": "price", "label": "Price", "sortable": true, "format": { "kind": "money", "decimals": null, "currency": "EUR", "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "stock", "label": "Stock", "sortable": true, "format": { "kind": "number", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "status", "label": "Status", "sortable": false, "format": { "kind": "badge", "decimals": null, "currency": null, "tones": { "draft": "info", "active": "success", "archived": "neutral" }, "route": null, "labelKey": null, "options": [{ "value": "draft", "label": "Draft" }, { "value": "active", "label": "Active" }, { "value": "archived", "label": "Archived" }], "template": null } },
                { "key": "featured", "label": "Featured", "sortable": true, "format": { "kind": "yesNo", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "releasedOn", "label": "Released", "sortable": true, "format": { "kind": "date", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } }
              ],
              "search": { "placeholder": "Search products" },
              "filters": [
                { "key": "status", "label": "Status", "kind": "choice", "options": [{ "value": "draft", "label": "Draft" }, { "value": "active", "label": "Active" }, { "value": "archived", "label": "Archived" }] },
                { "key": "featured", "label": "Featured", "kind": "boolean", "options": null },
                { "key": "releasedOn", "label": "Released", "kind": "dateRange", "options": null }
              ],
              "defaultSort": { "key": "name", "dir": "asc" },
              "rowLink": "/products/{id}",
              "create": { "label": "New product", "route": "/products/new", "permission": "products.write" }
            },
            "detail": null, "form": null
          },
          {
            "id": "products.detail", "moduleId": "products", "route": "/products/{id}", "title": "{name}",
            "permission": "products.read", "type": "detail",
            "list": null,
            "detail": {
              "endpoint": "/products/{id}",
              "fields": [
                { "key": "name", "label": "Name", "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "sku", "label": "SKU", "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "price", "label": "Price", "format": { "kind": "money", "decimals": null, "currency": "EUR", "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "stock", "label": "Stock", "format": { "kind": "number", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "status", "label": "Status", "format": { "kind": "badge", "decimals": null, "currency": null, "tones": { "draft": "info", "active": "success", "archived": "neutral" }, "route": null, "labelKey": null, "options": [{ "value": "draft", "label": "Draft" }, { "value": "active", "label": "Active" }, { "value": "archived", "label": "Archived" }], "template": null } },
                { "key": "featured", "label": "Featured", "format": { "kind": "yesNo", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "releasedOn", "label": "Released", "format": { "kind": "date", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "createdAt", "label": "Created", "format": { "kind": "dateTime", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                { "key": "number", "label": "Number", "format": { "kind": "template", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": "P-{number}" } },
                { "key": "ownerId", "label": "Owner", "format": { "kind": "user", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": "ownerName", "options": null, "template": null } },
                { "key": "description", "label": "Description", "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } }
              ],
              "actions": [
                { "label": "Archive", "method": "POST", "endpoint": "/products/{id}/archive", "permission": "products.write",
                  "confirm": "Archive this product? It stays in the list with the status archived.", "dangerous": true, "after": { "kind": "reload" }, "visibleWhen": "canArchive" }
              ],
              "edit": { "route": "/products/{id}/edit", "permission": "products.write" },
              "sections": [
                { "title": "Stock movements", "list": {
                  "endpoint": "/products/{id}/movements",
                  "columns": [
                    { "key": "at", "label": "When", "sortable": true, "format": { "kind": "dateTime", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                    { "key": "change", "label": "Change", "sortable": true, "format": { "kind": "number", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } },
                    { "key": "note", "label": "Note", "sortable": true, "format": { "kind": "text", "decimals": null, "currency": null, "tones": null, "route": null, "labelKey": null, "options": null, "template": null } }
                  ],
                  "search": null, "filters": [], "defaultSort": { "key": "at", "dir": "desc" }, "rowLink": null,
                  "create": { "label": "New movement", "route": "/products/{id}/movements/new", "permission": "products.write" }
                } }
              ],
              "links": [
                { "label": "Restock", "route": "/products/{id}/movements/new", "permission": "products.write", "visibleWhen": "canArchive" }
              ]
            },
            "form": null
          },
          {
            "id": "products.create", "moduleId": "products", "route": "/products/new", "title": "New product",
            "permission": "products.write", "type": "form",
            "list": null, "detail": null,
            "form": { "load": null, "submit": { "method": "POST", "endpoint": "/products" }, "fields": NEW_FIELDS, "afterSave": "/products/{id}" }
          },
          {
            "id": "products.edit", "moduleId": "products", "route": "/products/{id}/edit", "title": "Edit product",
            "permission": "products.write", "type": "form",
            "list": null, "detail": null,
            "form": { "load": "/products/{id}", "submit": { "method": "PUT", "endpoint": "/products/{id}" }, "fields": FIELDS, "afterSave": "/products/{id}" }
          },
          {
            "id": "products.restock", "moduleId": "products", "route": "/products/{id}/movements/new", "title": "New stock movement",
            "permission": "products.write", "type": "form",
            "list": null, "detail": null,
            "form": { "load": null, "submit": { "method": "POST", "endpoint": "/products/{id}/movements" }, "afterSave": "/products/{id}", "fields": [
              { "key": "change", "label": "Change", "kind": "number", "required": true, "maxLength": null, "min": null, "max": null, "options": null, "description": "Negative to take stock out.", "currency": null, "defaultValue": 1, "userPermission": null },
              { "key": "note", "label": "Note", "kind": "text", "required": true, "maxLength": 200, "min": null, "max": null, "options": null, "description": null, "currency": null, "defaultValue": null, "userPermission": null }
            ] }
          }
        ]
        """;

    private const string ExpectedFields = """
        [
          { "key": "name", "label": "Name", "kind": "text", "required": true, "maxLength": 100, "min": null, "max": null, "options": null, "description": null, "currency": null },
          { "key": "sku", "label": "SKU", "kind": "text", "required": true, "maxLength": 20, "min": null, "max": null, "options": null, "description": null, "currency": null },
          { "key": "price", "label": "Price", "kind": "money", "required": true, "maxLength": null, "min": 0, "max": null, "options": null, "description": null, "currency": "EUR" },
          { "key": "stock", "label": "Stock", "kind": "number", "required": true, "maxLength": null, "min": 0, "max": null, "options": null, "description": null, "currency": null },
          { "key": "status", "label": "Status", "kind": "choice", "required": true, "maxLength": null, "min": null, "max": null, "options": [{ "value": "draft", "label": "Draft" }, { "value": "active", "label": "Active" }, { "value": "archived", "label": "Archived" }], "description": null, "currency": null },
          { "key": "featured", "label": "Featured", "kind": "boolean", "required": false, "maxLength": null, "min": null, "max": null, "options": null, "description": null, "currency": null },
          { "key": "releasedOn", "label": "Released", "kind": "date", "required": false, "maxLength": null, "min": null, "max": null, "options": null, "description": "Leave empty while the product is not released.", "currency": null },
          { "key": "ownerId", "label": "Owner", "kind": "user", "required": false, "maxLength": null, "min": null, "max": null, "options": null, "description": null, "currency": null, "userPermission": "products.read" },
          { "key": "description", "label": "Description", "kind": "textarea", "required": false, "maxLength": 1000, "min": null, "max": null, "options": null, "description": null, "currency": null }
        ]
        """;

    [Fact]
    public async Task Manifest_lists_the_demo_pages_with_the_contracts_shape()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        JsonNode manifest = (await client.GetFromJsonAsync<JsonNode>(Url("/api/admin/manifest"), Ct))!;

        JsonNode expected = Expected();
        JsonNode actual = manifest["pages"]!;
        JsonNode.DeepEquals(actual, expected).Should().BeTrue($"the pages should be {expected.ToJsonString()} but were {actual.ToJsonString()}");
        manifest["navigation"]!.AsArray().Select(n => (string?)n!["id"]).Should().Contain("products.list");
    }

    /// <summary>The pages with the two forms' shared fields filled in: only the new form carries default values.</summary>
    private static JsonNode Expected()
    {
        var edit = JsonNode.Parse(ExpectedFields)!.AsArray();
        var create = JsonNode.Parse(ExpectedFields)!.AsArray();
        foreach ((JsonNode? field, bool isNew) in edit.Select(f => (f, false)).Concat(create.Select(f => (f, true))))
        {
            field!["defaultValue"] = isNew && (string?)field["key"] == "status" ? "draft" : null;
            field["userPermission"] = (string?)field["key"] == "ownerId" ? DemoProductsModule.ReadPermission : null;
        }

        return JsonNode.Parse(ExpectedPages
            .Replace("NEW_FIELDS", create.ToJsonString(), StringComparison.Ordinal)
            .Replace("FIELDS", edit.ToJsonString(), StringComparison.Ordinal))!;
    }

    [Fact]
    public async Task Pages_are_listed_even_without_permission_but_navigation_is_not()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", AdminPermissions.AdminAccess);
        using HttpClient client = await SignInAsync(factory, "viewer@example.test");

        JsonNode manifest = (await client.GetFromJsonAsync<JsonNode>(Url("/api/admin/manifest"), Ct))!;

        manifest["pages"]!.AsArray().Should().HaveCount(5);
        manifest["navigation"]!.AsArray().Select(n => (string?)n!["id"]).Should().NotContain("products.list");
    }

    [Fact]
    public async Task List_pages_searches_sorts_and_filters()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        DemoPage<Product> first = await ListAsync(client, "");
        DemoPage<Product> second = await ListAsync(client, "?page=2&pageSize=20");
        first.TotalCount.Should().Be(30);
        first.TotalPages.Should().Be(2);
        first.PageSize.Should().Be(20);
        second.PageNumber.Should().Be(2);
        second.Items.Should().HaveCount(10);
        first.Items.Concat(second.Items).Select(p => p.Name).Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase).And.OnlyHaveUniqueItems();

        (await ListAsync(client, "?search=lamp")).Items.Should().ContainSingle().Which.Name.Should().Be("Aurora Desk Lamp");
        (await ListAsync(client, "?search=demo-002")).Items.Should().ContainSingle().Which.Sku.Should().Be("DEMO-002");
        (await ListAsync(client, "?sort=price&dir=desc&pageSize=100")).Items.Select(p => p.Price).Should().BeInDescendingOrder();
        (await ListAsync(client, "?sort=releasedOn&pageSize=100")).Items.Should().HaveCount(30);

        DemoPage<Product> archived = await ListAsync(client, "?status=archived&pageSize=100");
        archived.Items.Should().NotBeEmpty().And.OnlyContain(p => p.Status == "archived");

        DemoPage<Product> featured = await ListAsync(client, "?featured=true&pageSize=100");
        featured.Items.Should().NotBeEmpty().And.OnlyContain(p => p.Featured);
        (await ListAsync(client, "?featured=false&pageSize=100")).TotalCount.Should().Be(30 - featured.TotalCount);

        DemoPage<Product> released = await ListAsync(client, "?releasedOnFrom=2026-02-01&releasedOnTo=2026-02-28&pageSize=100");
        released.Items.Should().NotBeEmpty().And.OnlyContain(p => p.ReleasedOn >= new DateOnly(2026, 2, 1) && p.ReleasedOn <= new DateOnly(2026, 2, 28));

        foreach (string bad in new[] { "?page=0", "?pageSize=500", "?sort=nope" })
        {
            (await client.GetAsync(Url("/api/admin/products" + bad), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Detail_and_movements_return_the_product_and_404_otherwise()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        Product product = (await ListAsync(client, "?search=lamp")).Items[0];

        (await client.GetFromJsonAsync<Product>(Url($"/api/admin/products/{product.Id}"), Json, Ct)).Should().Be(product);
        DemoPage<StockMovement> movements = (await client.GetFromJsonAsync<DemoPage<StockMovement>>(Url($"/api/admin/products/{product.Id}/movements?pageSize=2"), Json, Ct))!;
        movements.TotalCount.Should().Be(3);
        movements.Items.Should().HaveCount(2);
        movements.Items.Select(m => m.At).Should().BeInDescendingOrder();

        (await client.GetAsync(Url($"/api/admin/products/{Guid.NewGuid()}"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync(Url($"/api/admin/products/{Guid.NewGuid()}/movements"), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Create_update_and_archive_validate_and_are_audited()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);

        var input = new ProductInput("Test Lamp", "TEST-1", 9.99m, 4, "draft", true, null);

        HttpResponseMessage invalid = await client.PostAsJsonAsync(Url("/api/admin/products"), new ProductInput("", new string('x', 21), -1, null, "gone", false, null), Ct);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorKeysAsync(invalid)).Should().BeEquivalentTo("name", "sku", "price", "stock", "status");

        HttpResponseMessage duplicate = await client.PostAsJsonAsync(Url("/api/admin/products"), input with { Sku = "demo-001" }, Ct);
        duplicate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorKeysAsync(duplicate)).Should().BeEquivalentTo("sku");

        HttpResponseMessage created = await client.PostAsJsonAsync(Url("/api/admin/products"), input, Ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        Product product = (await created.Content.ReadFromJsonAsync<Product>(Json, Ct))!;
        product.Name.Should().Be("Test Lamp");

        HttpResponseMessage updated = await client.PutAsJsonAsync(Url($"/api/admin/products/{product.Id}"), input with { Price = 12m }, Ct);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        (await updated.Content.ReadFromJsonAsync<Product>(Json, Ct))!.Price.Should().Be(12m);
        (await client.PutAsJsonAsync(Url($"/api/admin/products/{product.Id}"), input with { Sku = "DEMO-001" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync(Url($"/api/admin/products/{Guid.NewGuid()}"), input with { Sku = "TEST-2" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        HttpResponseMessage archived = await client.PostAsync(Url($"/api/admin/products/{product.Id}/archive"), null, Ct);
        archived.StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage again = await client.PostAsync(Url($"/api/admin/products/{product.Id}/archive"), null, Ct);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.Content.ReadFromJsonAsync<JsonNode>(Ct))!["detail"]!.GetValue<string>().Should().Be("The product is already archived.");

        AdminPagedResult<AuditEntryResponse> log = (await client.GetFromJsonAsync<AdminPagedResult<AuditEntryResponse>>(Url("/api/admin/audit?targetType=product&pageSize=100"), Json, Ct))!;
        log.Items.Where(e => e.Outcome == AdminAuditOutcome.Succeeded).Select(e => e.Action)
            .Should().BeEquivalentTo("products.create", "products.update", "products.archive");
        log.Items.Where(e => e.TargetId == product.Id.ToString()).Should().OnlyContain(e => e.TargetLabel == "Test Lamp");
        log.Items.Should().Contain(e => e.Action == "products.archive" && e.StatusCode == 409);
    }

    [Fact]
    public async Task Stock_movements_change_the_stock_and_the_owner_is_named()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        using HttpClient client = await SignInAsync(factory, AdminEmail);
        Product product = (await ListAsync(client, "?search=lamp")).Items[0];
        Uri movements = Url($"/api/admin/products/{product.Id}/movements");

        HttpResponseMessage invalid = await client.PostAsJsonAsync(movements, new MovementInput(0, " "), Ct);
        (await ErrorKeysAsync(invalid)).Should().BeEquivalentTo("change", "note");
        (await ErrorKeysAsync(await client.PostAsJsonAsync(movements, new MovementInput(int.MinValue, "Gone"), Ct))).Should().BeEquivalentTo("change");

        HttpResponseMessage moved = await client.PostAsJsonAsync(movements, new MovementInput(5, "Delivery"), Ct);
        moved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await moved.Content.ReadFromJsonAsync<Product>(Json, Ct))!.Stock.Should().Be(product.Stock + 5);

        Guid owner;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            owner = (await scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>().FindByEmailAsync(AdminEmail))!.Id;
        }

        var input = new ProductInput(product.Name, product.Sku, product.Price, product.Stock, product.Status, product.Featured, product.ReleasedOn, "One\nTwo", owner);
        (await client.PutAsJsonAsync(Url($"/api/admin/products/{product.Id}"), input, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        Product read = (await client.GetFromJsonAsync<Product>(Url($"/api/admin/products/{product.Id}"), Json, Ct))!;
        read.Description.Should().Be("One\nTwo");
        read.OwnerName.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Without_the_products_permissions_the_api_answers_403()
    {
        await using DemoHostFactory factory = await CreateHostAsync();
        await CreateUserAsync(factory, "viewer@example.test", AdminPermissions.AdminAccess);
        await CreateUserAsync(factory, "reader@example.test", AdminPermissions.AdminAccess, DemoProductsModule.ReadPermission);
        using HttpClient viewer = await SignInAsync(factory, "viewer@example.test");
        using HttpClient reader = await SignInAsync(factory, "reader@example.test");
        var input = new ProductInput("A", "A-1", 1, 1, "draft", false, null);

        (await viewer.GetAsync(Url("/api/admin/products"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync(Url($"/api/admin/products/{Guid.Empty}"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync(Url($"/api/admin/products/{Guid.Empty}/movements"), Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        Product product = (await ListAsync(reader, "?pageSize=1")).Items[0];
        (await reader.PostAsJsonAsync(Url("/api/admin/products"), input, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PutAsJsonAsync(Url($"/api/admin/products/{product.Id}"), input, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.PostAsync(Url($"/api/admin/products/{product.Id}/archive"), null, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static Uri Url(string path) => new(path, UriKind.Relative);

    private static async Task<DemoPage<Product>> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<DemoPage<Product>>(Url("/api/admin/products" + query), Json, Ct))!;

    private static async Task<IEnumerable<string>> ErrorKeysAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["errors"]!.AsObject().Select(p => p.Key);

    private async Task<DemoHostFactory> CreateHostAsync() =>
        new(await postgres.CreateDatabaseAsync(), new Dictionary<string, string?>
        {
            ["Admin:Bootstrap:Email"] = AdminEmail,
            ["Admin:Bootstrap:Password"] = Password,
        });

    private static async Task CreateUserAsync(DemoHostFactory factory, string email, params string[] permissions)
    {
        factory.CreateClient().Dispose(); // ensure the host (and migrations) started
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<AdminUser> users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        RoleManager<AdminRole> roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();

        var user = new AdminUser { UserName = email, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        (await users.CreateAsync(user, Password)).Succeeded.Should().BeTrue();

        var role = new AdminRole { Name = "role-" + Guid.NewGuid().ToString("N") };
        (await roles.CreateAsync(role)).Succeeded.Should().BeTrue();
        foreach (string permission in permissions)
        {
            await roles.AddClaimAsync(role, new Claim(AdminPermissions.ClaimType, permission));
        }

        await users.AddToRoleAsync(user, role.Name!);
    }

    private static async Task<HttpClient> SignInAsync(DemoHostFactory factory, string email)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-Atya-Admin", "1");
        HttpResponseMessage login = await client.PostAsJsonAsync(Url("/api/admin/auth/login"), new LoginRequest(email, Password), Ct);
        login.EnsureSuccessStatusCode();
        return client;
    }
}
