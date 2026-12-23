using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.ExportApi;

/// <summary>Export / API screen: cards, Usage &amp; Logs, Settings, Data Feeds; and the people reports can be sent to.</summary>
public static class ReportingUsageEndpoints
{
    public static void MapReportingUsageEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup("/api/reporting-engine").WithTags("Reporting Engine · Export API");
        root.MapGet("/usage-summary", (HttpContext c, ReportApiUsageService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.SummaryAsync(caller, t)))).WithName("GetReportUsageSummary");
        root.MapGet("/api-calls", (string? status, DateTime? from, DateTime? to, int? page, int? pageSize, HttpContext c, ReportApiUsageService s, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) => PlatformAccess.RunAsync(c, u, a, t, async caller =>
        {
            var (number, size, skip) = ReportPaging.Of(page, pageSize, 50);
            var (items, total) = await s.SearchAsync(status, from?.ToUniversalTime(), to?.ToUniversalTime(), skip, size, caller, t);
            return Results.Ok(ReportPaging.Page(items.Select(x => new { x.Id, x.At, x.Method, x.Path, x.StatusCode, x.TookMs, Client = x.ApiKeyName, x.IpAddress, x.Error }).ToList(), total, number, size));
        })).WithName("GetReportApiCalls");

        root.MapGet("/settings", (HttpContext c, ReportingClientSettingsService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(new { Settings = await s.GetAsync(caller.ClientId, t), CanEdit = caller.Allows(A360Actions.Edit) })))
            .WithName("GetReportingSettings");
        root.MapPut("/settings", (SaveReportingSettingsRequest request, HttpContext c, ReportingClientSettingsService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a,
            CancellationToken t) => PlatformAccess.RunAsync(c, u, a, t, async caller =>
        {
            var saved = await s.SaveAsync(request, caller, t);
            await e.LogAsync("Reporting Settings", caller.ClientId ?? "default", "Reporting settings", EventAction.Updated, t);
            return Results.Ok(new { Settings = saved, CanEdit = true });
        })).WithName("SaveReportingSettings");

        root.MapGet("/people", (HttpContext c, PlatformUsers users, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async _ =>
            {
                var people = await users.ActiveAsync(t);
                return Results.Ok(new
                {
                    Users = people.Select(p => new { p.Key, Name = p.Name ?? p.UserName ?? p.Key, p.Email, p.Role }),
                    Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                });
            })).WithName("GetReportingPeople");

        var feeds = routes.MapGroup("/api/reporting-engine/feeds").WithTags("Reporting Engine · Data Feeds");
        feeds.MapGet("/options", () => Results.Ok(new { Formats = new[] { "JSON", "CSV" }, Frequencies = FeedFrequencies.All })).WithName("GetReportFeedOptions");
        feeds.MapGet("", (HttpContext c, ReportDataFeedService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok((await s.SearchAsync(caller, t)).Select(f => ReportDataFeedService.View(f, caller))))).WithName("GetReportFeeds");
        feeds.MapPost("", (SaveFeedRequest r, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, EventAction.Created, caller => s.SaveAsync(null, r, caller, t))).WithName("CreateReportFeed");
        feeds.MapPut("/{id}", (string id, SaveFeedRequest r, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, EventAction.Updated, caller => s.SaveAsync(id, r, caller, t))).WithName("UpdateReportFeed");
        feeds.MapPost("/{id}/pause", (string id, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, "Paused", caller => s.SetStatusAsync(id, ReportScheduleStatus.Paused, caller, t))).WithName("PauseReportFeed");
        feeds.MapPost("/{id}/resume", (string id, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, "Resumed", caller => s.SetStatusAsync(id, ReportScheduleStatus.Active, caller, t))).WithName("ResumeReportFeed");
        feeds.MapPost("/{id}/send-now", (string id, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, "Sent", caller => s.SendNowAsync(id, caller, t))).WithName("SendReportFeedNow");
        feeds.MapDelete("/{id}", (string id, HttpContext c, ReportDataFeedService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ChangeAsync(c, e, u, a, t, EventAction.Deleted, caller => s.DeleteAsync(id, caller, t))).WithName("DeleteReportFeed");
    }

    private static Task<IResult> ChangeAsync(
        HttpContext context, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken, string action,
        Func<PlatformCaller, Task<ReportDataFeed>> change) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var feed = await change(caller);
            await eventLogger.LogAsync("Report Data Feed", feed.Id, $"{feed.Code} {feed.Name}", action, cancellationToken);
            return action == EventAction.Deleted ? Results.NoContent()
                : action == EventAction.Created ? Results.Created($"/api/reporting-engine/feeds/{feed.Id}", ReportDataFeedService.View(feed, caller))
                : Results.Ok(ReportDataFeedService.View(feed, caller));
        });
}
