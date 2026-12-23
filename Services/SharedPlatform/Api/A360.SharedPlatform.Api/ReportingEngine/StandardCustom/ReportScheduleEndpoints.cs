using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

/// <summary>
/// Scheduled Reports (/api/reporting-engine/schedules) and Report Distribution (/distribution-lists, /deliveries).
/// </summary>
public static class ReportScheduleEndpoints
{
    private const string Entity = "Report Schedule";

    public static void MapReportScheduleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reporting-engine/schedules").WithTags("Reporting Engine · Scheduled Reports");
        group.MapGet("/options", Options).WithName("GetReportScheduleOptions");
        group.MapGet("", SearchAsync).WithName("GetReportSchedules");
        group.MapGet("/{idOrCode}", GetAsync).WithName("GetReportSchedule");
        group.MapPost("", CreateAsync).WithName("CreateReportSchedule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateReportSchedule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteReportSchedule");
        group.MapPost("/{id}/pause", (string id, HttpContext c, ReportScheduleService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            StatusAsync(id, ReportScheduleStatus.Paused, c, s, e, u, a, t)).WithName("PauseReportSchedule");
        group.MapPost("/{id}/resume", (string id, HttpContext c, ReportScheduleService s, IEventLogger e, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            StatusAsync(id, ReportScheduleStatus.Active, c, s, e, u, a, t)).WithName("ResumeReportSchedule");
        group.MapPost("/{id}/run-now", RunNowAsync).WithName("RunReportScheduleNow");
        group.MapPost("/{id}/subscribe", (string id, HttpContext c, ReportScheduleService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            SubscribeAsync(id, true, c, s, u, a, t)).WithName("SubscribeReportSchedule");
        group.MapPost("/{id}/unsubscribe", (string id, HttpContext c, ReportScheduleService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            SubscribeAsync(id, false, c, s, u, a, t)).WithName("UnsubscribeReportSchedule");

        var lists = routes.MapGroup("/api/reporting-engine/distribution-lists").WithTags("Reporting Engine · Report Distribution");
        lists.MapGet("", ListsAsync).WithName("GetReportDistributionLists");
        lists.MapGet("/{idOrCode}", ListAsync).WithName("GetReportDistributionList");
        lists.MapPost("", CreateListAsync).WithName("CreateReportDistributionList");
        lists.MapPut("/{id}", UpdateListAsync).WithName("UpdateReportDistributionList");
        lists.MapPost("/{id}/send-now", SendToListAsync).WithName("SendToReportDistributionList");
        lists.MapDelete("/{id}", DeleteListAsync).WithName("DeleteReportDistributionList");

        var deliveries = routes.MapGroup("/api/reporting-engine/deliveries").WithTags("Reporting Engine · Report Distribution");
        deliveries.MapGet("", DeliveriesAsync).WithName("GetReportDeliveries");
        deliveries.MapGet("/summary", DeliverySummaryAsync).WithName("GetReportDistributionSummary");
    }

    private static IResult Options() => Results.Ok(new
    {
        Frequencies = ScheduleFrequencies.All, Statuses = ReportScheduleStatus.All, RecipientTypes = ReportRecipientTypes.All,
        Days = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" },
        Formats = ExportFormats.Cards.Select(c => new { c.Format, c.Label, c.Extension }),
        PeriodDays = new[] { 0, 1, 7, 30, 90, 365 }
    });

    private static Task<IResult> SearchAsync(
        string? status, string? frequency, string? report, string? module, string? search, bool? mine, int? page, int? pageSize, HttpContext context,
        ReportScheduleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = ReportPaging.Of(page, pageSize);
            var (items, total) = await service.SearchAsync(status, frequency, report, module, search, mine == true, skip, size, caller, cancellationToken);
            return Results.Ok(ReportPaging.Page(items.Select(ReportScheduleService.View).ToList(), total, number, size));
        });

    private static Task<IResult> GetAsync(
        string idOrCode, HttpContext context, ReportScheduleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(ReportScheduleService.View(await service.GetAsync(idOrCode, caller, cancellationToken))));

    private static Task<IResult> CreateAsync(
        SaveScheduleCommand command, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var schedule = await service.CreateAsync(command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, schedule.Id, $"{schedule.Code} {schedule.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/schedules/{schedule.Id}", ReportScheduleService.View(schedule));
        });

    private static Task<IResult> UpdateAsync(
        string id, SaveScheduleCommand command, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var schedule = await service.UpdateAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, schedule.Id, $"{schedule.Code} {schedule.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(ReportScheduleService.View(schedule));
        });

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var schedule = await service.DeleteAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, schedule.Id, $"{schedule.Code} {schedule.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static Task<IResult> StatusAsync(
        string id, string status, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var schedule = await service.SetStatusAsync(id, status, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, schedule.Id, $"{schedule.Code} {schedule.Name}", status == ReportScheduleStatus.Active ? "Resumed" : "Paused", cancellationToken);
            return Results.Ok(ReportScheduleService.View(schedule));
        });

    private static Task<IResult> RunNowAsync(
        string id, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var delivery = await service.RunNowAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, delivery.ScheduleId ?? id, $"{delivery.ScheduleCode} sent now ({delivery.Number}: {delivery.Outcome})", "Sent", cancellationToken);
            return Results.Ok(delivery);
        });

    private static Task<IResult> SubscribeAsync(
        string id, bool subscribe, HttpContext context, ReportScheduleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(ReportScheduleService.View(await service.SubscribeAsync(id, subscribe, caller, cancellationToken))));

    private static Task<IResult> ListsAsync(
        string? search, HttpContext context, ReportScheduleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var reports = await service.ReportsOfListsAsync(caller, cancellationToken);
            return Results.Ok((await service.ListsAsync(search, caller, cancellationToken)).Select(l => ListView(l, reports.GetValueOrDefault(l.Code), caller)));
        });

    private static object ListView(ReportDistributionList l, int reports, PlatformCaller caller) => new
    {
        l.Id, l.Code, l.Name, l.Description, l.Members, l.Owner, l.Status, l.LastSentAt, Reports = reports, l.CreatedAt, l.UpdatedAt,
        CanEdit = ReportScheduleService.CanChange(l, caller, A360Actions.Edit), CanDelete = ReportScheduleService.CanChange(l, caller, A360Actions.Delete)
    };

    private static Task<IResult> SendToListAsync(
        string id, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (list, deliveries) = await service.SendToListAsync(id, caller, cancellationToken);
            var sent = deliveries.Count(d => d.Outcome == "Sent");
            await eventLogger.LogAsync("Report Distribution List", list.Id, $"{list.Code} {list.Name}: {sent} of {deliveries.Count} report(s) sent", "Sent", cancellationToken);
            return Results.Ok(new { list.LastSentAt, Sent = sent, NotSent = deliveries.Count - sent, Error = deliveries.FirstOrDefault(d => d.Error is not null)?.Error, Deliveries = deliveries });
        });

    private static Task<IResult> ListAsync(
        string idOrCode, HttpContext context, ReportScheduleService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.ListAsync(idOrCode, caller, cancellationToken)));

    private static Task<IResult> CreateListAsync(
        SaveDistributionListCommand command, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await service.SaveListAsync(null, command, caller, cancellationToken);
            await eventLogger.LogAsync("Report Distribution List", list.Id, $"{list.Code} {list.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/distribution-lists/{list.Id}", list);
        });

    private static Task<IResult> UpdateListAsync(
        string id, SaveDistributionListCommand command, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await service.SaveListAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync("Report Distribution List", list.Id, $"{list.Code} {list.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(list);
        });

    private static Task<IResult> DeleteListAsync(
        string id, HttpContext context, ReportScheduleService service, IEventLogger eventLogger, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await service.DeleteListAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync("Report Distribution List", list.Id, $"{list.Code} {list.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static Task<IResult> DeliveriesAsync(
        string? schedule, string? outcome, int? page, int? pageSize, HttpContext context, ReportScheduleService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size, skip) = ReportPaging.Of(page, pageSize);
            var (items, total) = await service.DeliveriesAsync(schedule, outcome, skip, size, caller, cancellationToken);
            return Results.Ok(ReportPaging.Page(items, total, number, size));
        });

    /// <summary>Report Distribution cards: active schedules, active subscriptions, lists, and deliveries sent / failed.</summary>
    private static Task<IResult> DeliverySummaryAsync(
        HttpContext context, ReportScheduleRepository schedules, ReportDistributionListRepository lists, ReportDeliveryRepository deliveries,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            ActiveSchedules = await schedules.CountAsync(new ScheduleQuery(caller.ClientId, null, ReportScheduleStatus.Active, null, null, null, null), cancellationToken),
            PausedSchedules = await schedules.CountAsync(new ScheduleQuery(caller.ClientId, null, ReportScheduleStatus.Paused, null, null, null, null), cancellationToken),
            ActiveSubscriptions = await schedules.ActiveRecipientsAsync(caller.ClientId, cancellationToken),
            DistributionLists = (await lists.SearchAsync(caller.ClientId, null, cancellationToken)).Count,
            Sent = await deliveries.CountAsync(caller.ClientId, null, "Sent", null, cancellationToken),
            Failed = await deliveries.CountAsync(caller.ClientId, null, "Failed", null, cancellationToken)
        }), A360Actions.View);
}
