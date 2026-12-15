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

    private ILocator RestockLink => Page.GetByRole(AriaRole.Link, new() { Name = "Restock", Exact = true });

    private ILocator Movements => Page.GetByRole(AriaRole.Region, new() { Name = "Stock movements" });

    private ILocator Owner => Page.GetByRole(AriaRole.Combobox, new() { Name = "Owner", Exact = true });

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
        await Expect(Details.GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Stock movements" })).ToBeVisibleAsync();

        await Button("Archive").ClickAsync();
        await Expect(Dialog).ToBeVisibleAsync();
        await Dialog.GetByRole(AriaRole.Button, new() { Name = "Archive", Exact = true }).ClickAsync();

        await Expect(Dialog).ToHaveCountAsync(0);
        await Expect(Details.GetByText("Archived", new() { Exact = true })).ToBeVisibleAsync();
        // Archive and Restock are shown only while the product can still be archived.
        await Expect(Button("Archive")).ToHaveCountAsync(0);
        await Expect(RestockLink).ToHaveCountAsync(0);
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
        await Expect(RestockLink).ToHaveCountAsync(0);
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "New movement", Exact = true })).ToHaveCountAsync(0);

        await GoToAsync("/products/new");
        await Expect(Page.GetByText("You don't have access to this page")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Choices_show_their_labels_and_a_new_form_starts_with_its_default()
    {
        await SignInAsync();
        await GoToAsync("/products/new");
        await Expect(StatusChoice).ToHaveValueAsync("draft");
        await Expect(StatusChoice.GetByRole(AriaRole.Option, new() { Name = "Draft", Exact = true })).ToHaveCountAsync(1);

        string name = Unique("zz-labels-");
        await CreateProductAsync(name, status: "active");
        await OpenFromNavigationAsync("Products");
        await Expect(StatusChoice.GetByRole(AriaRole.Option, new() { Name = "Archived", Exact = true })).ToHaveCountAsync(1);
        await Page.GetByRole(AriaRole.Searchbox, new() { NameRegex = SearchLabel() }).FillAsync(name);
        await Expect(Rows).ToHaveCountAsync(2);
        await Expect(Rows.Nth(1).GetByText("Active", new() { Exact = true })).ToBeVisibleAsync();
        // The number column is a text template and sorts by the number itself.
        await Expect(Rows.Nth(1).GetByRole(AriaRole.Cell, new() { NameRegex = ProductNumber() })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Columnheader, new() { Name = "Number" }).GetByRole(AriaRole.Button)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_multiline_description_keeps_its_line_breaks()
    {
        await SignInAsync();
        await CreateProductAsync(Unique("zz-lines-"));
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Textbox("Description").FillAsync("First line\nSecond line");
        await Button("Save").ClickAsync();

        ILocator text = Details.GetByText("First line");
        await Expect(text).ToHaveCSSAsync("white-space", "pre-wrap");
        (await text.InnerTextAsync()).Should().Contain("First line\nSecond line");
    }

    [Fact]
    public async Task Links_and_the_section_button_open_the_movement_form()
    {
        await SignInAsync();
        string name = Unique("zz-restock-");
        await CreateProductAsync(name);
        await Expect(RestockLink).ToBeVisibleAsync();

        await Movements.GetByRole(AriaRole.Link, new() { Name = "New movement", Exact = true }).ClickAsync();
        await Expect(Heading("New stock movement")).ToBeVisibleAsync();
        ILocator change = Page.GetByRole(AriaRole.Spinbutton, new() { Name = "Change", Exact = true });
        await Expect(change).ToHaveValueAsync("1");
        await change.FillAsync("4");
        string note = Unique("note-");
        await Textbox("Note").FillAsync(note);
        await Button("Save").ClickAsync();

        await Expect(ProductHeading(name)).ToBeVisibleAsync();
        await Expect(Movements.GetByText(note, new() { Exact = true })).ToBeVisibleAsync();

        await RestockLink.ClickAsync();
        await Expect(Heading("New stock movement")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_owner_is_picked_by_searching_and_can_be_cleared()
    {
        // The lookup endpoint is mocked: the browser test covers the input, not the platform's search.
        const string ownerId = "0199c000-0000-7000-8000-000000000001";
        var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await Page.RouteAsync(UserLookup(), route =>
        {
            requests.Enqueue(Uri.UnescapeDataString(route.Request.Url));
            return route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = $$"""[{"id":"{{ownerId}}","displayName":"Ada Owner","email":"ada@example.com"}]""",
            });
        });

        await SignInAsync();
        await CreateProductAsync(Unique("zz-owner-"));
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();

        await Owner.PressSequentiallyAsync("ada");
        await Expect(Page.GetByRole(AriaRole.Option, new() { NameRegex = OwnerName() })).ToBeVisibleAsync();
        await Owner.PressAsync("Enter");
        await Expect(Owner).ToHaveValueAsync("Ada Owner");
        await Expect(Page.GetByText("ada@example.com", new() { Exact = true })).ToBeVisibleAsync();
        requests.Should().Contain(url => url.Contains("search=ada", StringComparison.Ordinal) && url.Contains("permission=products.read", StringComparison.Ordinal));
        await Button("Save").ClickAsync();

        // Editing loads the stored user's name.
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(Owner).ToHaveValueAsync("Ada Owner");
        requests.Should().Contain(url => url.Contains("lookup?id=" + ownerId, StringComparison.Ordinal));

        await Button("Clear").ClickAsync();
        await Expect(Owner).ToHaveValueAsync(string.Empty);
        await Button("Save").ClickAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
        await Expect(Textbox("Name")).ToBeVisibleAsync();
        await Expect(Owner).ToHaveValueAsync(string.Empty);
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

    [GeneratedRegex("/api/admin/users/lookup")]
    private static partial Regex UserLookup();

    [GeneratedRegex("^Ada Owner")]
    private static partial Regex OwnerName();

    [GeneratedRegex(@"^P-\d+$")]
    private static partial Regex ProductNumber();

    [GeneratedRegex("^sku$", RegexOptions.IgnoreCase)]
    private static partial Regex SkuLabel();

    [GeneratedRegex("^Search")]
    private static partial Regex SearchLabel();

    [GeneratedRegex("/admin/products/new$")]
    private static partial Regex NewProductUrl();

    [GeneratedRegex("/admin/products/[0-9a-fA-F-]{36}$")]
    private static partial Regex ProductUrl();
}
