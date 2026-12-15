namespace Atya.Admin.DemoHost;

/// <summary>A product of the demo module. <c>OwnerId</c> is an admin user.</summary>
public sealed record Product(
    Guid Id,
    string Name,
    string Sku,
    decimal Price,
    int Stock,
    string Status,
    bool Featured,
    DateOnly? ReleasedOn,
    DateTimeOffset CreatedAt,
    int Number = 0,
    string? Description = null,
    Guid? OwnerId = null)
{
    /// <summary>The owner's name; filled in when one product is read.</summary>
    public string? OwnerName { get; init; }

    /// <summary>Whether the product can still be archived or restocked: the detail page hides those buttons otherwise.</summary>
    public bool CanArchive => Status != "archived";
}

/// <summary>A change of a product's stock.</summary>
public sealed record StockMovement(Guid Id, DateTimeOffset At, int Change, string Note);

/// <summary>The body of adding a stock movement.</summary>
public sealed record MovementInput(int? Change, string? Note);

/// <summary>The body of creating or editing a product. Everything is nullable so that a missing value is reported per field.</summary>
public sealed record ProductInput(
    string? Name,
    string? Sku,
    decimal? Price,
    int? Stock,
    string? Status,
    bool Featured,
    DateOnly? ReleasedOn,
    string? Description = null,
    Guid? OwnerId = null);

/// <summary>
/// The demo's products, kept in memory (they are reset on restart). Registered as a singleton; every member is thread-safe.
/// </summary>
public sealed class DemoProductStore
{
    /// <summary>The statuses a product can have.</summary>
    public static readonly IReadOnlyList<string> Statuses = ["draft", "active", "archived"];

    private static readonly string[] Names =
    [
        "Aurora Desk Lamp", "Basalt Coaster Set", "Cedar Pen Tray", "Drift Water Bottle", "Ember Candle",
        "Fjord Wool Blanket", "Granite Bookend", "Harbor Tote Bag", "Iris Notebook", "Juniper Soap Bar",
        "Kestrel Wall Clock", "Linen Apron", "Meadow Tea Towel", "Nimbus Pillow", "Onyx Key Tray",
        "Pebble Speaker", "Quartz Planter", "Ridge Backpack", "Sable Wallet", "Tundra Mug",
        "Umber Bowl", "Vellum Journal", "Willow Basket", "Xenon Bike Light", "Yarrow Seed Kit",
        "Zephyr Desk Fan", "Alder Cutting Board", "Birch Coat Hook", "Copper Kettle", "Dune Picnic Mat",
    ];

    private readonly Lock gate = new();
    private readonly Dictionary<Guid, Product> products = [];
    private readonly Dictionary<Guid, List<StockMovement>> movements = [];
    private readonly TimeProvider time;

    /// <summary>Creates the store with its seed data.</summary>
    public DemoProductStore(TimeProvider time)
    {
        this.time = time;
        var start = new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < Names.Length; i++)
        {
            var id = Guid.CreateVersion7();
            DateTimeOffset created = start.AddDays(i * 3);
            int stock = i * 7 % 40;
            products.Add(id, new Product(
                id,
                Names[i],
                $"DEMO-{i + 1:D3}",
                4.50m + (i * 13 % 29 * 3.25m),
                stock,
                i % 10 == 9 ? "archived" : i % 4 == 3 ? "draft" : "active",
                i % 5 == 0,
                i % 4 == 3 ? null : DateOnly.FromDateTime(created.UtcDateTime).AddDays(14),
                created,
                Number: i + 1,
                Description: $"{Names[i]}, part of the demo catalogue.\nDelivered in recycled packaging."));
            movements.Add(id,
            [
                new StockMovement(Guid.CreateVersion7(), created, stock + 3, "Initial delivery"),
                new StockMovement(Guid.CreateVersion7(), created.AddDays(10), -2, "Order shipped"),
                new StockMovement(Guid.CreateVersion7(), created.AddDays(20), -1, "Damaged in storage"),
            ]);
        }
    }

    /// <summary>A snapshot of all products.</summary>
    public IReadOnlyList<Product> All()
    {
        lock (gate)
        {
            return [.. products.Values];
        }
    }

    /// <summary>One product, or <see langword="null"/>.</summary>
    public Product? Find(Guid id)
    {
        lock (gate)
        {
            return products.GetValueOrDefault(id);
        }
    }

    /// <summary>A snapshot of a product's stock movements, or <see langword="null"/> when there is no such product.</summary>
    public IReadOnlyList<StockMovement>? Movements(Guid id)
    {
        lock (gate)
        {
            return movements.TryGetValue(id, out List<StockMovement>? list) ? [.. list] : null;
        }
    }

    /// <summary>Adds a validated product; <see langword="null"/> when the SKU is taken.</summary>
    public Product? Add(ProductInput input)
    {
        lock (gate)
        {
            if (SkuTaken(input.Sku!.Trim(), except: null))
            {
                return null;
            }

            var id = Guid.CreateVersion7();
            int number = products.Values.Max(p => p.Number) + 1;
            Product product = Apply(new Product(id, string.Empty, string.Empty, 0, 0, "draft", false, null, time.GetUtcNow(), number), input);
            products.Add(id, product);
            movements.Add(id, product.Stock == 0 ? [] : [new StockMovement(Guid.CreateVersion7(), product.CreatedAt, product.Stock, "Initial stock")]);
            return product;
        }
    }

    /// <summary>Changes a product. <c>Old</c> is <see langword="null"/> when there is no such product, <c>New</c> when the SKU is taken.</summary>
    public (Product? Old, Product? New) Update(Guid id, ProductInput input)
    {
        lock (gate)
        {
            if (!products.TryGetValue(id, out Product? old))
            {
                return (null, null);
            }

            if (SkuTaken(input.Sku!.Trim(), except: id))
            {
                return (old, null);
            }

            Product product = Apply(old, input);
            products[id] = product;
            if (product.Stock != old.Stock)
            {
                movements[id].Add(new StockMovement(Guid.CreateVersion7(), time.GetUtcNow(), product.Stock - old.Stock, "Stock corrected"));
            }

            return (old, product);
        }
    }

    /// <summary>Archives a product. <c>Old</c> is <see langword="null"/> when there is no such product, <c>New</c> when it is archived already.</summary>
    public (Product? Old, Product? New) Archive(Guid id)
    {
        lock (gate)
        {
            if (!products.TryGetValue(id, out Product? old))
            {
                return (null, null);
            }

            if (old.Status == "archived")
            {
                return (old, null);
            }

            Product product = old with { Status = "archived" };
            products[id] = product;
            return (old, product);
        }
    }

    /// <summary>Adds a stock movement. <c>Old</c> is <see langword="null"/> when there is no such product, <c>New</c> when the stock would drop below zero.</summary>
    public (Product? Old, Product? New) Move(Guid id, int change, string note)
    {
        lock (gate)
        {
            if (!products.TryGetValue(id, out Product? old))
            {
                return (null, null);
            }

            if ((long)old.Stock + change is < 0 or > int.MaxValue)
            {
                return (old, null);
            }

            Product product = old with { Stock = old.Stock + change };
            products[id] = product;
            movements[id].Add(new StockMovement(Guid.CreateVersion7(), time.GetUtcNow(), change, note));
            return (old, product);
        }
    }

    private static Product Apply(Product product, ProductInput input) => product with
    {
        Name = input.Name!.Trim(),
        Sku = input.Sku!.Trim(),
        Price = input.Price!.Value,
        Stock = input.Stock!.Value,
        Status = input.Status!,
        Featured = input.Featured,
        ReleasedOn = input.ReleasedOn,
        Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.ReplaceLineEndings("\n").Trim(),
        OwnerId = input.OwnerId,
    };

    private bool SkuTaken(string sku, Guid? except) =>
        products.Values.Any(p => p.Id != except && string.Equals(p.Sku, sku, StringComparison.OrdinalIgnoreCase));
}
