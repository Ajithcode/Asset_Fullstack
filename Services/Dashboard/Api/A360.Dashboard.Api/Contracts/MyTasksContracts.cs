using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The filter bar of My Tasks / Approvals. The period only limits what counts as completed: open work is always shown, however
/// old. It is <c>period</c> = today, week (since Monday, the default) or month (since the 1st); <c>days</c> or
/// <c>from</c> … <c>to</c> replace it. Days are UTC.
/// </summary>
public sealed class MyTasksQuery
{
    public const string DefaultPeriod = "week";
    public static readonly string[] Periods = ["today", DefaultPeriod, "month"];

    [FromQuery(Name = "organizationId")]
    public string? OrganizationId { get; init; }

    [FromQuery(Name = "siteId")]
    public string? SiteId { get; init; }

    [FromQuery(Name = "period")]
    public string? Period { get; init; }

    [FromQuery(Name = "days")]
    public int? Days { get; init; }

    [FromQuery(Name = "from")]
    public DateTime? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTime? To { get; init; }

    private string Chosen => Period?.Trim().ToLowerInvariant() is { Length: > 0 } period ? period : DefaultPeriod;

    public Dictionary<string, string[]>? Validate() =>
        Periods.Contains(Chosen) ? Filter(DateTime.UtcNow).Validate() : new() { ["period"] = [$"period must be one of: {string.Join(", ", Periods)}."] };

    public DashboardFilterQuery Filter(DateTime now)
    {
        var from = From;
        if (from is null && To is null && Days is null)
        {
            from = Chosen switch
            {
                "today" => now.Date,
                "month" => now.Date.AddDays(1 - now.Day),
                _ => now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7))
            };
        }

        return new DashboardFilterQuery { OrganizationId = OrganizationId, SiteId = SiteId, Days = Days, From = from, To = To };
    }
}

public sealed record MyTasksFiltersResponse(
    IReadOnlyList<DashboardOrganizationOption> Organizations, IReadOnlyList<DashboardSiteOption> Sites, IReadOnlyList<string> Periods, string DefaultPeriod);

/// <param name="Overdue">Due before today.</param>
/// <param name="Completed">Finished in the period.</param>
/// <param name="CompletionRate">Completed ÷ (completed + open) × 100; null without tasks.</param>
public sealed record MyTasksCards(int OpenTasks, int PendingApprovals, int DueToday, int Overdue, int Completed, double? CompletionRate);

/// <param name="Type">work-order, inspection or workflow-task.</param>
/// <param name="Status">As its service has it.</param>
/// <param name="State">Overdue, In Progress or Open.</param>
/// <param name="Link">The API path of the record; null when it has none.</param>
public sealed record MyTaskRow(
    string Type, string Id, string? Number, string Title, string? AssetName, string? AssetTag, string Module, string? Priority, DateTime? Due, string? Status, string State,
    string? Link);

/// <summary>
/// How to decide an approval: POST to the service that owns it, which checks the person's rights again. A comment goes in the
/// JSON body under ApproveCommentField or RejectCommentField.
/// </summary>
public sealed record MyApprovalDecision(string ApproveUrl, string RejectUrl, string ApproveCommentField, string RejectCommentField, bool RejectNeedsReason);

/// <param name="Type">e.g. Asset Disposal.</param>
/// <param name="AssetName">The first asset; Assets says how many there are.</param>
/// <param name="AgeHours">Whole hours since it was requested.</param>
/// <param name="Decision">Null for a task entered by hand in the Workflows list, which has nothing to decide on.</param>
public sealed record MyApprovalRow(
    string Source, string Id, string? Number, string Type, string? Title, string? AssetName, string? AssetTag, int Assets, string Module, string? RequestedBy,
    DateTime? RequestedAt, int? AgeHours, DateTime? Due, string? Priority, MyApprovalDecision? Decision);

public sealed record MyTasksSlice(string Name, int Count, double Percent);

/// <param name="DueNext3Days">After today.</param>
/// <param name="ApprovalsOver24Hours">Waiting for more than 24 hours.</param>
public sealed record MyTasksUpcoming(int Overdue, int DueToday, int DueNext3Days, int ApprovalsOver24Hours);

/// <param name="Tasks">The first ones by due date; the rest are on /tasks.</param>
/// <param name="Approvals">The longest waiting; the rest are on /approvals.</param>
/// <param name="Status">Completed, In Progress, Open and Overdue; a late task counts only as Overdue.</param>
/// <param name="ByModule">Open tasks; also the tabs of the task list.</param>
public sealed record MyTasksResponse(
    DateTime From, DateTime To, DateTime GeneratedAt, MyTasksCards Cards, IReadOnlyList<MyTaskRow> Tasks, IReadOnlyList<MyApprovalRow> Approvals,
    IReadOnlyList<MyTasksSlice> Status, IReadOnlyList<MyTasksSlice> ByModule, MyTasksUpcoming Upcoming);

/// <summary>Who is asking, as the token says.</summary>
public sealed record MyTasksCaller(string? ClientId, string? Id, string? UserId, string? UserName, string? Email, IReadOnlyList<string> Roles);
