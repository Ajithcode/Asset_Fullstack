using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Endpoints.AnalyticsPageEndpoints;

namespace A360.ReportAnalytics.Api.Endpoints;

/// <summary>Create Action Plan. Page is the page it is raised on, e.g. inventory-analytics.</summary>
public sealed record CreateAnalyticsActionPlanRequest(string? Page, string? Title, string? Owner, DateOnly? Due, string? Priority, string? Notes, string? Context);

public sealed record AnalyticsActionPlanResponse(
    string PlanId, string Page, string Title, string Owner, string Due, string Priority, string? Notes, string? Context, string? Status, string? CreatedBy, DateTime? CreatedAt)
{
    public static AnalyticsActionPlanResponse From(AnalyticsActionPlan plan) => new(
        plan.PlanId, plan.Page, plan.Title, plan.Owner, plan.DueDate.ToString("yyyy-MM-dd"), plan.Priority, plan.Notes, plan.Context, plan.Status, plan.CreatedBy, plan.CreatedAt);
}

/// <summary>The action plans the Reports &amp; Analytics pages raise from their insights, and the people who can own one.</summary>
public static class AnalyticsActionPlanEndpoints
{
    private const string EntityType = "AnalyticsActionPlan";
    private static readonly string[] Priorities = ["Critical", "High", "Medium", "Low"];

    public static IEndpointRouteBuilder MapAnalyticsActionPlanEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/analytics-action-plans").WithTags("Analytics Action Plans");
        group.MapGet("/options", OptionsAsync).WithName("GetAnalyticsActionPlanOptions");
        group.MapGet("", ListAsync).WithName("GetAnalyticsActionPlans");
        group.MapPost("", CreateAsync).WithName("CreateAnalyticsActionPlan");
        return routes;
    }

    /// <summary>Names only: the active users of the caller's own company, and the caller.</summary>
    private static async Task<IResult> OptionsAsync(HttpContext http, IAnalyticsSourceRepository source)
    {
        var user = User(http);
        var users = await source.ReadAsync("user_management_users", user?.TenantId, user?.ClientId, null, ["name", "status"], null, http.RequestAborted);
        var owners = users.Where(row => row.Text("status")?.ToLowerInvariant() is not ("inactive" or "suspended" or "disabled" or "locked"))
            .Select(row => row.Text("name")).Append(user?.UserName).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return Results.Ok(new { owners, priorities = Priorities });
    }

    private static async Task<IResult> ListAsync(HttpContext http, AnalyticsActionPlanRepository plans, string? page)
    {
        var user = User(http);
        var rows = await plans.GetForTenantAsync(user?.TenantId, user?.ClientId, string.IsNullOrWhiteSpace(page) ? null : page.Trim(), http.RequestAborted);
        return Results.Ok(rows.Select(AnalyticsActionPlanResponse.From).ToList());
    }

    private static async Task<IResult> CreateAsync(
        CreateAnalyticsActionPlanRequest request, HttpContext http, AnalyticsActionPlanRepository plans, ISequenceGenerator sequences, IEventLogger log)
    {
        var errors = new Dictionary<string, string[]>();
        string? Read(string field, string? value, int max, bool required)
        {
            var text = value?.Trim() ?? string.Empty;
            if (text.Length > max || required && text.Length == 0)
            {
                errors[field] = [text.Length == 0 ? $"{field} is required" : $"{field} must be {max} characters or fewer"];
            }

            return text.Length == 0 ? null : text;
        }

        var page = Read("Page", request.Page, 60, true);
        var title = Read("Title", request.Title, 300, true);
        var owner = Read("Owner", request.Owner, 120, true);
        var notes = Read("Notes", request.Notes, 2000, false);
        var context = Read("Context", request.Context, 1000, false);
        var priority = Priorities.FirstOrDefault(value => string.Equals(value, request.Priority?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (priority is null)
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", Priorities)}"];
        }

        // A day of slack: it can still be yesterday in UTC where the user is.
        if (request.Due is not { } due || due < DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1))
        {
            errors["Due"] = [request.Due is null ? "Due is required" : "The due date cannot be in the past"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = User(http);
        var plan = new AnalyticsActionPlan
        {
            PlanId = $"AP-{DateTime.UtcNow.Year}-{await sequences.GetNextValueAsync("analytics_action_plan", http.RequestAborted):D5}",
            Page = page!, Title = title!, Owner = owner!, DueDate = request.Due!.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), Priority = priority!, Notes = notes, Context = context,
            Status = "Open", TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow
        };
        await plans.CreateAsync(plan, http.RequestAborted);
        await log.LogAsync(EntityType, plan.Id, plan.Title, EventAction.Created, http.RequestAborted);
        return Results.Created($"/api/analytics-action-plans/{plan.PlanId}", AnalyticsActionPlanResponse.From(plan));
    }
}
