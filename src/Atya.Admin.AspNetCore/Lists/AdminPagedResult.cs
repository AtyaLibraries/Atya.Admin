using Microsoft.EntityFrameworkCore;

namespace Atya.Admin;

/// <summary>
/// One page of a list, in the shape declared list pages read: <c>items</c>, <c>pageNumber</c>, <c>pageSize</c>,
/// <c>totalCount</c> and <c>totalPages</c>.
/// </summary>
/// <typeparam name="T">The row type.</typeparam>
/// <param name="Items">The rows of this page.</param>
/// <param name="PageNumber">One-based page number.</param>
/// <param name="PageSize">Rows per page.</param>
/// <param name="TotalCount">Rows of all pages.</param>
/// <param name="TotalPages">Number of pages; 0 when there are no rows.</param>
public sealed record AdminPagedResult<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages)
{
    /// <summary>Maps the rows and keeps the numbers, for example from entities to response records.</summary>
    /// <typeparam name="TOut">The new row type.</typeparam>
    /// <param name="map">Maps one row.</param>
    /// <returns>The mapped page.</returns>
    public AdminPagedResult<TOut> Map<TOut>(Func<T, TOut> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return new AdminPagedResult<TOut>(Items.Select(map).ToList(), PageNumber, PageSize, TotalCount, TotalPages);
    }
}

/// <summary>Creates pages and applies them to queries.</summary>
public static class AdminPagedResult
{
    /// <summary>A page whose rows you read yourself; the number of pages is computed.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="items">The rows of this page.</param>
    /// <param name="query">The page that was asked for.</param>
    /// <param name="totalCount">Rows of all pages.</param>
    /// <returns>The page.</returns>
    public static AdminPagedResult<T> Create<T>(IReadOnlyList<T> items, AdminListQuery query, int totalCount)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Create(items, query.PageNumber, query.PageSize, totalCount);
    }

    /// <summary>A page with its own numbers, for an endpoint with other limits than <see cref="AdminListQuery"/>.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="items">The rows of this page.</param>
    /// <param name="pageNumber">One-based page number.</param>
    /// <param name="pageSize">Rows per page, at least 1.</param>
    /// <param name="totalCount">Rows of all pages.</param>
    /// <returns>The page.</returns>
    public static AdminPagedResult<T> Create<T>(IReadOnlyList<T> items, int pageNumber, int pageSize, int totalCount)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        return new AdminPagedResult<T>(items, pageNumber, pageSize, totalCount, (int)Math.Ceiling(totalCount / (double)pageSize));
    }

    /// <summary>Skips and takes the asked page. Order the query first.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="source">The ordered query.</param>
    /// <param name="query">The page that was asked for.</param>
    /// <returns>The query of that page.</returns>
    public static IQueryable<T> ApplyPage<T>(this IQueryable<T> source, AdminListQuery query)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(query);
        return source
            .Skip((int)Math.Min((query.PageNumber - 1L) * query.PageSize, int.MaxValue))
            .Take(query.PageSize);
    }

    /// <summary>Counts an Entity Framework query and reads the asked page. Filter and order it first.</summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="source">The filtered and ordered query.</param>
    /// <param name="query">The page that was asked for.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The page.</returns>
    public static async Task<AdminPagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> source,
        AdminListQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(query);
        int total = await source.CountAsync(cancellationToken).ConfigureAwait(false);
        List<T> items = await source.ApplyPage(query).ToListAsync(cancellationToken).ConfigureAwait(false);
        return Create<T>(items, query, total);
    }
}
