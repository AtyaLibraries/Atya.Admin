using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Atya.Admin.E2E;

/// <summary>
/// The declared pages of the demo host's <c>products</c> module. All tests share its in-memory store,
/// so a test changes only products it created (named <c>zz-…</c>, which sorts them after the seeded ones).
/// </summary>
public sealed partial class ProductsTests(E2EFixture fixture) : BrowserTest(fixture)
{
    private ILocator Rows => Page.GetByRole(AriaRole.Table, new() { Name = "Products" }).GetByRole(AriaRole.Row);

    private ILocator StatusChoice => Page.GetByRole(AriaRole.Combobox, new() { Name = "Status", Exact = true });

    private ILocator Sku => Page.GetByRole(AriaRole.Textbox, new() { NameRegex = SkuLabel() });

    private ILocator Details => Page.GetByRole(AriaRole.Region, new() { Name = "Details", Exact = true });

    private ILocator ProductHeading(string name) => Page.GetByRole(AriaRole.Heading, new() { Level = 1 }).Filter(new() { HasText = name });

    [Fact]
    public async Task Search_filter_sort_and_open_a_product()
    {
        await SignInAsync();
        string tag = Unique("zz-");
        string alpha = tag + " alpha";
        string beta = tag + " beta";
        await CreateProductAsync(alpha, price: "20", status: "active");
        await CreateProductAsync(beta, price: "10", status: "draft");

        await OpenFromNavigationAsync("Products");
        await Expect(Heading("Products")).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Searchbox, new() { NameRegex = SearchLabel() }).FillAsync(tag);
        await Expect(Rows).ToHaveCountAsync(3); // header + the two
        await Expect(Rows.Nth(1)).ToContainTextAsync(alpha);

        ILocator price = Page.GetByRole(AriaRole.Columnheader, new() { Name = "Price" });
        await price.GetByRole(AriaRole.Button).ClickAsync();
        await Expect(price).ToHaveAttributeAsync("aria-sort", "ascending");
        await Expect(Rows.Nth(1)).ToContainTextAsync(beta);
        await price.GetByRole(AriaRole.Button).ClickAsync();
        await Expect(price).ToHaveAttributeAsync("aria-sort", "descending");
        await Expect(Rows.Nth(1)).ToContainTextAsync(alpha);

        await StatusChoice.SelectOptionAsync("active");
        await Expect(Rows).ToHaveCountAsync(2);

        // The list's state is in the URL.
        await Page.ReloadAsync();
        await Expect(StatusChoice).ToHaveValueAsync("active");
        await Expect(Rows).ToHaveCountAsync(2);

        await Rows.Nth(1).GetByRole(AriaRole.Link, new() { Name = alpha }).ClickAsync();
        await Expect(ProductHeading(alpha)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Detail_shows_the_fields_and_archive_asks_for_confirmation()
    {
        await SignInAsync();
        string name = Unique("zz-archive-");
        string sku = await CreateProductAsync(name, price: "12.50", status: "active");

        await Expect(Details.GetByText(sku, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Details.GetByText("active", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Stock movements" })).ToBeVisibleAsync();

        await Button("Archive").ClickAsync();
        await Expect(Dialog).ToBeVisibleAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Archive", Exact = true }).ClickAsync();

        await Expect(Dialog).ToHaveCountAsync(0);
        await Expect(Details.GetByText("archived", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_seeded_product_lists_its_stock_movements()
    {
        await SignInAsync();
        await OpenFromNavigationAsync("Products");
        await Rows.Nth(1).GetByRole(AriaRole.Link).First.ClickAsync();

        ILocator movements = Page.GetByRole(AriaRole.Region, new() { Name = "Stock movements" });
        await Expect(movements.GetByRole(AriaRole.Row).Nth(1)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_duplicate_sku_shows_the_field_error_and_a_fixed_one_saves()
    {
        await SignInAsync();
        string taken = await CreateProductAsync(Unique("zz-first-"));
        string name = Unique("zz-second-");

        await OpenFromNavigationAsync("Products");
        await Page.GetByRole(AriaRole.Link, new() { Name = "New product" }).ClickAsync();
        await FillProductAsync(name, taken, price: "5", status: "draft");
        await Button("Save").ClickAsync();

        await Expect(Sku).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(Page).ToHaveURLAsync(NewProductUrl());

        await Sku.FillAsync(Unique("SKU-"));
        await Button("Save").ClickAsync();
        await Expect(ProductHeading(name)).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync(ProductUrl());
    }

    [Fact]
    public async Task Edit_warns_about_unsaved_changes_and_saves()
    {
        await SignInAsync();
        string name = Unique("zz-edit-");
        await CreateProductAsync(name);

        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(Textbox("Name")).ToHaveValueAsync(name);
        string renamed = name + " renamed";
        await Textbox("Name").FillAsync(renamed);

        await Button("Cancel").ClickAsync();
        await Expect(Dialog).ToBeVisibleAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Keep editing", Exact = true }).ClickAsync();
        await Expect(Textbox("Name")).ToHaveValueAsync(renamed);

        await Button("Save").ClickAsync();
        await Expect(ProductHeading(renamed)).ToBeVisibleAsync();
        await Expect(Page.GetByText("Saved.", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Without_the_write_permission_there_is_no_create_edit_or_archive()
    {
        await SignInAsync();
        string name = Unique("zz-readonly-");
        await CreateProductAsync(name);
        string productPath = new Uri(Page.Url).AbsolutePath;

        // A role that may open the admin and view products, on a new user.
        string roleName = Unique("product-viewers-");
        await OpenFromNavigationAsync("Roles");
        await Page.GetByRole(AriaRole.Link, new() { Name = "New role" }).ClickAsync();
        await Textbox("Name").FillAsync(roleName);
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = "Open the admin", Exact = true }).CheckAsync();
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = "View products", Exact = true }).CheckAsync();
        await Button("Create role").ClickAsync();
        await Expect(Page.GetByText("Role created.")).ToBeVisibleAsync();

        (string email, _, string password) = await CreateUserAsync("viewer");
        await Page.GetByRole(AriaRole.Checkbox, new() { Name = roleName, Exact = true }).CheckAsync();
        await Button("Save roles").ClickAsync();
        await Expect(Page.GetByText("Roles saved.")).ToBeVisibleAsync();

        await Button("Sign out").ClickAsync();
        await Expect(Heading("Sign in")).ToBeVisibleAsync();
        await SignInAsync(email, password);

        await OpenFromNavigationAsync("Products");
        await Expect(Rows.Nth(1)).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "New product" })).ToHaveCountAsync(0);

        await Page.GotoAsync(productPath);
        await Expect(ProductHeading(name)).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true })).ToHaveCountAsync(0);
        await Expect(Button("Archive")).ToHaveCountAsync(0);

        await GoToAsync("/products/new");
        await Expect(Page.GetByText("You don't have access to this page")).ToBeVisibleAsync();
    }

    /// <summary>Creates a product through its form and leaves the browser on its page. Returns the SKU.</summary>
    private async Task<string> CreateProductAsync(string name, string price = "1", string status = "active")
    {
        string sku = Unique("SKU-");
        await GoToAsync("/products/new");
        await FillProductAsync(name, sku, price, status);
        await Button("Save").ClickAsync();
        await Expect(ProductHeading(name)).ToBeVisibleAsync();
        return sku;
    }

    private async Task FillProductAsync(string name, string sku, string price, string status)
    {
        await Textbox("Name").FillAsync(name);
        await Sku.FillAsync(sku);
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "Price", Exact = true }).FillAsync(price);
        await Page.GetByRole(AriaRole.Spinbutton, new() { Name = "Stock", Exact = true }).FillAsync("3");
        await StatusChoice.SelectOptionAsync(status);
    }

    [GeneratedRegex("^sku$", RegexOptions.IgnoreCase)]
    private static partial Regex SkuLabel();

    [GeneratedRegex("^Search")]
    private static partial Regex SearchLabel();

    [GeneratedRegex("/admin/products/new$")]
    private static partial Regex NewProductUrl();

    [GeneratedRegex("/admin/products/[0-9a-fA-F-]{36}$")]
    private static partial Regex ProductUrl();
}
