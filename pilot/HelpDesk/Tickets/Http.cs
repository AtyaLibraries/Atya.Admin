namespace HelpDesk.Tickets;

/// <summary>The list answer the admin UI expects (README, "Data contract").</summary>
internal sealed record Paged<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages);

internal static class Paged
{
    public static (int Page, int Size) Clamp(int? page, int? pageSize) =>
        (Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? 20, 1, 100));

    public static Paged<T> Of<T>(IReadOnlyList<T> items, int page, int size, int total) =>
        new(items, page, size, total, (total + size - 1) / size);
}

internal static class Problems
{
    public static IResult Conflict(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status409Conflict);

    public static IResult Forbidden(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status403Forbidden);

    public static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
