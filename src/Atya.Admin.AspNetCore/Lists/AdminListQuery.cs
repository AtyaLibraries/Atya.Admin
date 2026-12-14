using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Atya.Admin;

/// <summary>
/// The query of a list request, as a declared list page sends it:
/// <c>?page=&amp;pageSize=&amp;search=&amp;sort={key}&amp;dir=asc|desc</c>. Take it as a parameter of a minimal API handler.
/// Page number and size are clamped to the platform's limits, so they never cause an error; check the sort with <see cref="Validate"/>.
/// </summary>
public sealed record AdminListQuery
{
    /// <summary>The page size when the request gives none.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>The largest page size.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Creates a query. Out of range values are clamped, blank texts become <see langword="null"/>.</summary>
    /// <param name="pageNumber">One-based page number.</param>
    /// <param name="pageSize">Rows per page, 1 to <see cref="MaxPageSize"/>.</param>
    /// <param name="search">The search text.</param>
    /// <param name="sort">The sort key.</param>
    /// <param name="direction"><c>asc</c> or <c>desc</c>.</param>
    public AdminListQuery(int pageNumber = 1, int pageSize = DefaultPageSize, string? search = null, string? sort = null, string? direction = null)
    {
        PageNumber = Math.Max(1, pageNumber);
        PageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        Search = Clean(search);
        Sort = Clean(sort);
        Direction = Clean(direction)?.ToLowerInvariant();
    }

    /// <summary>Gets the one-based page number (<c>page</c>).</summary>
    public int PageNumber { get; }

    /// <summary>Gets the number of rows per page (<c>pageSize</c>).</summary>
    public int PageSize { get; }

    /// <summary>Gets the trimmed search text (<c>search</c>), or <see langword="null"/>.</summary>
    public string? Search { get; }

    /// <summary>Gets the sort key (<c>sort</c>), or <see langword="null"/> for the endpoint's default order.</summary>
    public string? Sort { get; }

    /// <summary>Gets the sort direction (<c>dir</c>) in lower case, or <see langword="null"/>.</summary>
    public string? Direction { get; }

    /// <summary>Gets a value indicating whether the request asked for descending order.</summary>
    public bool Descending => Direction == "desc";

    /// <summary>
    /// Gets the <c>ILIKE</c> pattern that finds <see cref="Search"/> anywhere in a text, or <see langword="null"/> without a search.
    /// Use it with <c>EF.Functions.ILike(column, pattern, AdminSearch.EscapeCharacter)</c>.
    /// </summary>
    public string? SearchPattern => Search is null ? null : AdminSearch.ContainsPattern(Search);

    /// <summary>Checks the sort key and the direction.</summary>
    /// <param name="sortKeys">The keys the endpoint can sort by, compared without case.</param>
    /// <returns>The 400 answer with <c>errors</c> for <c>sort</c> or <c>dir</c>, or <see langword="null"/> when both are fine.</returns>
    public ValidationProblem? Validate(params string[] sortKeys)
    {
        ArgumentNullException.ThrowIfNull(sortKeys);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (Sort is not null && !sortKeys.Contains(Sort, StringComparer.OrdinalIgnoreCase))
        {
            errors["sort"] = [sortKeys.Length == 0 ? "This list cannot be sorted." : $"Use one of: {string.Join(", ", sortKeys)}."];
        }

        if (Direction is not (null or "asc" or "desc"))
        {
            errors["dir"] = ["Use 'asc' or 'desc'."];
        }

        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }

    /// <summary>Reads the query of a request; minimal APIs call it for a parameter of this type.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The query.</returns>
    public static ValueTask<AdminListQuery?> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        IQueryCollection query = context.Request.Query;
        return ValueTask.FromResult<AdminListQuery?>(new AdminListQuery(
            Number(query["page"], 1),
            Number(query["pageSize"], DefaultPageSize),
            query["search"],
            query["sort"],
            query["dir"]));
    }

    private static int Number(string? value, int fallback) =>
        int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out int number) ? number : fallback;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
