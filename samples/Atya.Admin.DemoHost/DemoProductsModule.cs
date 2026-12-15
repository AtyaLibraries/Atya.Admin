using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Identity;
using Atya.Admin.Modules;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atya.Admin.DemoHost;

/// <summary>
/// A module with pages declared in C#: a product list, a detail page with an action and a related list, and create and edit forms.
/// The admin UI draws them; the module has no frontend code.
/// </summary>
public sealed class DemoProductsModule : IAdminModule
{
    /// <summary>The module id.</summary>
    public const string Id = "products";

    /// <summary>View products.</summary>
    public const string ReadPermission = "products.read";

    /// <summary>Create, edit and archive products.</summary>
    public const string WritePermission = "products.write";

    private const int MaxPageSize = 100;

    private static readonly Dictionary<string, Func<Product, IComparable?>> ProductSorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["id"] = p => p.Id,
        ["name"] = p => p.Name.ToUpperInvariant(),
        ["sku"] = p => p.Sku.ToUpperInvariant(),
        ["number"] = p => p.Number,
        ["price"] = p => p.Price,
        ["stock"] = p => p.Stock,
        ["status"] = p => p.Status,
        ["featured"] = p => p.Featured,
        ["releasedOn"] = p => p.ReleasedOn,
        ["createdAt"] = p => p.CreatedAt,
    };

    private static readonly Dictionary<string, Func<StockMovement, IComparable?>> MovementSorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["at"] = m => m.At,
        ["change"] = m => m.Change,
        ["note"] = m => m.Note,
    };

    /// <inheritdoc />
    public AdminModuleDescriptor Descriptor { get; } = new(Id, "Products");

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<DemoProductStore>();
    }

    /// <inheritdoc />
    public void Contribute(IAdminContributions contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        contributions.Permission(new PermissionDefinition(ReadPermission, "View products"));
        contributions.Permission(new PermissionDefinition(WritePermission, "Manage products", IsDangerous: true));
        contributions.Navigation(new NavigationItem("products.list", "Products", "/products", Icon: "package", Group: "Demo", Permission: ReadPermission));

        contributions.Page(AdminPage.List<Product>("products.list", "/products", "Products", ReadPermission)
            .From("/")
            .Column(p => p.Name, "Name")
            .Column(p => p.Sku, "SKU")
            .Column(p => p.Number, "Number", ValueFormat.Template("P-{number}"))
            .Column(p => p.Price, "Price", ValueFormat.Money("EUR"))
            .Column(p => p.Stock, "Stock")
            .Column(p => p.Status, "Status", StatusBadge(), sortable: false)
            .Column(p => p.Featured, "Featured")
            .Column(p => p.ReleasedOn, "Released")
            .Search("Search products")
            .Filter(p => p.Status, "Status", StatusChoices)
            .Filter(p => p.Featured, "Featured")
            .Filter(p => p.ReleasedOn, "Released")
            .DefaultSort(p => p.Name)
            .RowLink("/products/{id}")
            .Create("New product", "/products/new", WritePermission));

        contributions.Page(AdminPage.Detail<Product>("products.detail", "/products/{id}", "{name}", ReadPermission)
            .From("/{id}")
            .Field(p => p.Name, "Name")
            .Field(p => p.Sku, "SKU")
            .Field(p => p.Price, "Price", ValueFormat.Money("EUR"))
            .Field(p => p.Stock, "Stock")
            .Field(p => p.Status, "Status", StatusBadge())
            .Field(p => p.Featured, "Featured")
            .Field(p => p.ReleasedOn, "Released")
            .Field(p => p.CreatedAt, "Created")
            .Field(p => p.Number, "Number", ValueFormat.Template("P-{number}"))
            .Field(p => p.OwnerId, "Owner", ValueFormat.User((Product p) => p.OwnerName))
            .Field(p => p.Description, "Description")
            .Link("Restock", "/products/{id}/movements/new", WritePermission, visibleWhen: p => p.CanArchive)
            .Action("Archive", HttpMethod.Post, "/{id}/archive", WritePermission,
                confirm: "Archive this product? It stays in the list with the status archived.", dangerous: true,
                visibleWhen: p => p.CanArchive)
            .Edit("/products/{id}/edit", WritePermission)
            .Section("Stock movements", ListSection.Of<StockMovement>()
                .From("/{id}/movements")
                .Column(m => m.At, "When")
                .Column(m => m.Change, "Change")
                .Column(m => m.Note, "Note")
                .DefaultSort(m => m.At, descending: true)
                .Create("New movement", "/products/{id}/movements/new", WritePermission)));

        contributions.Page(ProductForm(AdminPage.Form<ProductInput>("products.create", "/products/new", "New product", WritePermission)
            .Submit(HttpMethod.Post, "/")));

        contributions.Page(ProductForm(AdminPage.Form<ProductInput>("products.edit", "/products/{id}/edit", "Edit product", WritePermission)
            .Load("/{id}")
            .Submit(HttpMethod.Put, "/{id}")));

        contributions.Page(AdminPage.Form<MovementInput>("products.restock", "/products/{id}/movements/new", "New stock movement", WritePermission)
            .Submit(HttpMethod.Post, "/{id}/movements")
            .Field(m => m.Change, "Change", required: true, description: "Negative to take stock out.", defaultValue: 1)
            .Field(m => m.Note, "Note", required: true, maxLength: 200)
            .AfterSave("/products/{id}"));
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapGet("/", List).RequirePermission(ReadPermission);
        group.MapGet("/{id:guid}", Get).RequirePermission(ReadPermission);
        group.MapPost("/", Create).RequirePermission(WritePermission).Audited("products.create");
        group.MapPut("/{id:guid}", Update).RequirePermission(WritePermission).Audited("products.update");
        group.MapPost("/{id:guid}/archive", Archive).RequirePermission(WritePermission).Audited("products.archive");
        group.MapGet("/{id:guid}/movements", Movements).RequirePermission(ReadPermission);
        group.MapPost("/{id:guid}/movements", AddMovement).RequirePermission(WritePermission).Audited("products.restock");
    }

    private static readonly IReadOnlyList<Choice> StatusChoices = Choices.Of(("draft", "Draft"), ("active", "Active"), ("archived", "Archived"));

    private static ValueFormat StatusBadge() =>
        ValueFormat.Badge(("draft", "Draft", Tone.Info), ("active", "Active", Tone.Success), ("archived", "Archived", Tone.Neutral));

    private static FormPageBuilder<ProductInput> ProductForm(FormPageBuilder<ProductInput> form) => form
        .Field(p => p.Name, "Name", required: true, maxLength: 100)
        .Field(p => p.Sku, "SKU", required: true, maxLength: 20)
        .Field(p => p.Price, "Price", required: true, min: 0, currency: "EUR")
        .Field(p => p.Stock, "Stock", required: true, min: 0)
        .Field(p => p.Status, "Status", required: true, options: StatusChoices, defaultValue: "draft")
        .Field(p => p.Featured, "Featured")
        .Field(p => p.ReleasedOn, "Released", description: "Leave empty while the product is not released.")
        .Field(p => p.OwnerId, "Owner", input: FormInput.User(permission: ReadPermission))
        .Field(p => p.Description, "Description", maxLength: 1000, multiline: true)
        .AfterSave("/products/{id}");

    private static IResult List(
        DemoProductStore store,
        int? page,
        int? pageSize,
        string? search,
        string? sort,
        string? dir,
        string? status,
        bool? featured,
        DateOnly? releasedOnFrom,
        DateOnly? releasedOnTo)
    {
        IEnumerable<Product> products = store.All();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string text = search.Trim();
            products = products.Where(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Sku.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(status))
        {
            products = products.Where(p => p.Status == status);
        }

        if (featured is { } only)
        {
            products = products.Where(p => p.Featured == only);
        }

        if (releasedOnFrom is { } from)
        {
            products = products.Where(p => p.ReleasedOn >= from);
        }

        if (releasedOnTo is { } to)
        {
            products = products.Where(p => p.ReleasedOn <= to);
        }

        return PageOf(products, p => p.Id, ProductSorts, sort ?? "name", dir, page, pageSize);
    }

    private static IResult Movements(Guid id, DemoProductStore store, int? page, int? pageSize, string? sort, string? dir) =>
        store.Movements(id) is { } movements
            ? PageOf(movements, m => m.Id, MovementSorts, sort ?? "at", dir ?? (sort is null ? "desc" : null), page, pageSize)
            : NotFound();

    private static async Task<IResult> Get(Guid id, DemoProductStore store, UserManager<AdminUser> users)
    {
        if (store.Find(id) is not { } product)
        {
            return NotFound();
        }

        AdminUser? owner = product.OwnerId is { } ownerId ? await users.FindByIdAsync(ownerId.ToString()) : null;
        return Results.Ok(product with { OwnerName = owner?.DisplayName ?? owner?.Email });
    }

    private static IResult AddMovement(Guid id, MovementInput input, DemoProductStore store, IAdminAuditContext audit)
    {
        audit.Target("product", id.ToString(), null);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (input.Change is null or 0)
        {
            errors["change"] = ["Enter a change other than 0."];
        }

        if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Trim().Length > 200)
        {
            errors["note"] = ["Enter a note of at most 200 characters."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        (Product? old, Product? product) = store.Move(id, input.Change!.Value, input.Note!.Trim());
        if (old is null)
        {
            return NotFound();
        }

        if (product is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["change"] = ["The stock cannot go below 0."] });
        }

        audit.Target("product", id.ToString(), product.Name);
        audit.Change("stock", old.Stock, product.Stock);
        return Results.Ok(product);
    }

    private static IResult Create(ProductInput input, DemoProductStore store, IAdminAuditContext audit)
    {
        audit.Target("product", null, input.Name);
        if (Validate(input) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        if (store.Add(input) is not { } product)
        {
            return DuplicateSku();
        }

        audit.Target("product", product.Id.ToString(), product.Name);
        audit.Change("sku", null, product.Sku);
        return Results.Created($"/api/admin/{Id}/{product.Id}", product);
    }

    private static IResult Update(Guid id, ProductInput input, DemoProductStore store, IAdminAuditContext audit)
    {
        audit.Target("product", id.ToString(), input.Name);
        if (Validate(input) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        (Product? old, Product? product) = store.Update(id, input);
        if (old is null)
        {
            return NotFound();
        }

        if (product is null)
        {
            return DuplicateSku();
        }

        audit.Target("product", id.ToString(), product.Name);
        RecordChange(audit, "name", old.Name, product.Name);
        RecordChange(audit, "sku", old.Sku, product.Sku);
        RecordChange(audit, "price", old.Price, product.Price);
        RecordChange(audit, "stock", old.Stock, product.Stock);
        RecordChange(audit, "status", old.Status, product.Status);
        RecordChange(audit, "featured", old.Featured, product.Featured);
        RecordChange(audit, "releasedOn", old.ReleasedOn, product.ReleasedOn);
        RecordChange(audit, "description", old.Description, product.Description);
        RecordChange(audit, "ownerId", old.OwnerId, product.OwnerId);
        return Results.Ok(product);
    }

    private static IResult Archive(Guid id, DemoProductStore store, IAdminAuditContext audit)
    {
        (Product? old, Product? product) = store.Archive(id);
        if (old is null)
        {
            return NotFound();
        }

        audit.Target("product", id.ToString(), old.Name);
        if (product is null)
        {
            return Results.Problem(title: "Conflict", detail: "The product is already archived.", statusCode: StatusCodes.Status409Conflict);
        }

        audit.Change("status", old.Status, product.Status);
        return Results.Ok(product);
    }

    private static void RecordChange<T>(IAdminAuditContext audit, string field, T old, T current)
    {
        if (!EqualityComparer<T>.Default.Equals(old, current))
        {
            audit.Change(field, old, current);
        }
    }

    private static Dictionary<string, string[]>? Validate(ProductInput input)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        Text("name", input.Name, 100);
        Text("sku", input.Sku, 20);

        if (input.Description?.Length > 1000)
        {
            errors["description"] = ["Use at most 1000 characters."];
        }

        if (input.Price is null or < 0)
        {
            errors["price"] = ["Enter a price of 0 or more."];
        }

        if (input.Stock is null or < 0)
        {
            errors["stock"] = ["Enter a stock of 0 or more."];
        }

        if (input.Status is null || !DemoProductStore.Statuses.Contains(input.Status))
        {
            errors["status"] = ["Choose draft, active or archived."];
        }

        return errors.Count == 0 ? null : errors;

        void Text(string field, string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors[field] = ["This field is required."];
            }
            else if (value.Trim().Length > max)
            {
                errors[field] = [$"Use at most {max} characters."];
            }
        }
    }

    private static IResult DuplicateSku() =>
        Results.ValidationProblem(new Dictionary<string, string[]>(StringComparer.Ordinal) { ["sku"] = ["Another product uses this SKU."] });

    private static ProblemHttpResult NotFound() =>
        TypedResults.Problem(title: "Not found", detail: "The product does not exist.", statusCode: StatusCodes.Status404NotFound);

    /// <summary>Sorts and pages in the platform's page shape.</summary>
    private static IResult PageOf<T>(
        IEnumerable<T> items,
        Func<T, Guid> id,
        Dictionary<string, Func<T, IComparable?>> sorts,
        string sort,
        string? dir,
        int? page,
        int? pageSize)
    {
        int number = page ?? 1;
        int size = pageSize ?? 20;
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (number < 1)
        {
            errors["page"] = ["The page starts at 1."];
        }

        if (size is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"Use a page size from 1 to {MaxPageSize}."];
        }

        if (!sorts.TryGetValue(sort, out Func<T, IComparable?>? key))
        {
            errors["sort"] = ["Unknown sort column."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        bool descending = string.Equals(dir, "desc", StringComparison.OrdinalIgnoreCase);
        IOrderedEnumerable<T> ordered = descending ? items.OrderByDescending(key!) : items.OrderBy(key!);
        List<T> all = [.. ordered.ThenBy(id)];
        List<T> slice = [.. all.Skip((int)Math.Min((long)(number - 1) * size, int.MaxValue)).Take(size)];
        return Results.Ok(new DemoPage<T>(slice, number, size, all.Count, (all.Count + size - 1) / size));
    }
}

/// <summary>One page, in the shape a declared list expects.</summary>
public sealed record DemoPage<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);
