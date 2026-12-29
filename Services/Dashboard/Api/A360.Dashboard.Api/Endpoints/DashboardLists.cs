using A360.Dashboard.Api.Contracts;

namespace A360.Dashboard.Api.Endpoints;

/// <summary>The paged "View All" lists of the web dashboards: checks the filters, view and paging, then returns one page.</summary>
internal static class DashboardLists
{
    private const int MaxPageSize = 100;

    public static async Task<IResult> PageAsync<T>(
        DashboardFilterQuery query, string? view, string[] views, int page, int pageSize, Func<string, Task<(List<T>? Rows, Dictionary<string, string[]>? Errors)>> load)
    {
        var invalid = query.Validate() ?? [];
        var wanted = view?.Trim().ToLowerInvariant();
        if (wanted is null || !views.Contains(wanted))
        {
            invalid["view"] = [$"view must be one of: {string.Join(", ", views)}."];
        }

        if (page is < 1 or > 1_000_000)
        {
            invalid["page"] = ["page must be 1 or more."];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            invalid["pageSize"] = [$"pageSize must be between 1 and {MaxPageSize}."];
        }

        if (invalid.Count > 0)
        {
            return Results.ValidationProblem(invalid);
        }

        var (rows, errors) = await load(wanted!);
        return errors is not null
            ? Results.ValidationProblem(errors)
            : Results.Ok(new DashboardPage<T>(rows!.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, rows!.Count));
    }
}
