using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using static A360.Wip.Api.Endpoints.WipEndpointHelpers;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Alerts &amp; Notifications API of the WIP / Operations module: alerts and their handling (acknowledge, start,
/// resolve), alert rules, and the client's notification channels. Everything is scoped to the signed-in user's client.
/// The channels an alert went out on are recorded; delivering e-mail / SMS, and watching rule conditions, belong to
/// the connectivity work.
/// </summary>
public static class AlertMasterEndpoints
{
    private const string EntityName = "AlertMaster";
    private const string RuleEntityName = "AlertRule";

    public static RouteGroupBuilder MapAlertMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/alert-masters")
            .WithTags("AlertMasters");

        group.MapGet("", GetAlertsAsync).WithName("GetAlertMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetAlertMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetAlertMasterFilterOptions");
        group.MapGet("/next-id", GetNextIdAsync).WithName("GetNextAlertMasterId");
        group.MapGet("/export", ExportAsync).WithName("ExportAlertMasters");
        group.MapGet("/asset/{assetId}", GetByAssetAsync).WithName("GetAlertMastersByAssetId");

        group.MapGet("/rules", GetRulesAsync).WithName("GetWipAlertRules");
        group.MapGet("/rules/{id}", GetRuleAsync).WithName("GetWipAlertRuleById");
        group.MapPost("/rules", CreateRuleAsync).WithName("CreateWipAlertRule");
        group.MapPut("/rules/{id}", UpdateRuleAsync).WithName("UpdateWipAlertRule");
        group.MapPatch("/rules/{id}/enabled", SetRuleEnabledAsync).WithName("SetWipAlertRuleEnabled");
        group.MapPost("/rules/{id}/trigger", TriggerRuleAsync).WithName("TriggerWipAlertRule");
        group.MapDelete("/rules/{id}", DeleteRuleAsync).WithName("DeleteWipAlertRule");

        group.MapGet("/channels", GetChannelsAsync).WithName("GetAlertChannels");
        group.MapPut("/channels", SaveChannelsAsync).WithName("SaveAlertChannels");

        group.MapGet("/{id}", GetByIdAsync).WithName("GetAlertMasterById");
        group.MapPost("", CreateAsync).WithName("CreateAlertMaster");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateAlertMaster");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeAlertMaster");
        group.MapPost("/{id}/start", StartAsync).WithName("StartAlertMaster");
        group.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveAlertMaster");
        group.MapPost("/{id}/reopen", ReopenAsync).WithName("ReopenAlertMaster");
        group.MapPatch("/{id}/status", SetStatusAsync).WithName("SetAlertMasterStatus");
        group.MapPost("/{id}/notes", AddNoteAsync).WithName("AddAlertMasterNote");
        group.MapPost("/bulk-acknowledge", BulkAcknowledgeAsync).WithName("BulkAcknowledgeAlertMasters");
        group.MapPost("/bulk-resolve", BulkResolveAsync).WithName("BulkResolveAlertMasters");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteAlertMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteAlertMasters");

        return group;
    }

    // ------------------------------------------------------------------ alerts: queries

    /// <summary>
    /// The grid. tab: active (Open, not yet acknowledged; default), unresolved (Open + Acknowledged + In Progress),
    /// acknowledged, inProgress, resolved, all. status may be a comma-separated list (overrides tab). Filters:
    /// status, category, severity, relatedType, location, source, ruleId, search (id, title, description, related to,
    /// location), and a time range (period: today, last7Days, last30Days, … or from / to). sortBy: time (default,
    /// newest first), alertId, title, category, severity (Critical first), relatedTo, location, status.
    /// The response carries the tab counts for the same filters.
    /// </summary>
    private static async Task<IResult> GetAlertsAsync(
        IAlertMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? tab = null,
        string? status = null,
        string? category = null,
        string? severity = null,
        string? relatedType = null,
        string? location = null,
        string? source = null,
        string? ruleId = null,
        string? search = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 10)
    {
        (page, pageSize) = Paging(page, pageSize);
        var key = sortBy?.Trim();
        var descending = string.IsNullOrWhiteSpace(sortDir) ? key is null or "time" or "severity" : IsDescending(sortDir);
        var window = Window(period, from, to, DateTime.UtcNow);

        AlertQuery QueryFor(IReadOnlyCollection<string>? statuses) => new(
            ClientOf(currentUser), statuses, Clean(category), Clean(severity), Clean(relatedType), Clean(location), Clean(source), Clean(ruleId),
            Clean(search), window.From, window.To, key, descending);

        var statuses = StatusesOf(status) ?? StatusesOfTab(tab);
        var query = QueryFor(statuses);

        IReadOnlyList<AlertMaster> items;
        long total;

        if (string.Equals(key, "severity", StringComparison.OrdinalIgnoreCase))
        {
            var all = await repository.FindAllAsync(query, cancellationToken);
            var ranked = Order(all, a => AlertDefaults.Rank(AlertText.SeverityOf(a)), Comparer<int>.Default, !descending)
                .ThenByDescending(a => AlertText.TimeOf(a))
                .ToList();
            (items, total) = (PageOf(ranked, page, pageSize), ranked.Count);
        }
        else
        {
            (items, total) = await repository.SearchAsync(query, page, pageSize, cancellationToken);
        }

        var tabs = new AlertTabCounts(
            await repository.CountAsync(QueryFor([AlertStatuses.Open]), cancellationToken),
            await repository.CountAsync(QueryFor([AlertStatuses.Acknowledged]), cancellationToken),
            await repository.CountAsync(QueryFor([AlertStatuses.InProgress]), cancellationToken),
            await repository.CountAsync(QueryFor([AlertStatuses.Resolved]), cancellationToken),
            await repository.CountAsync(QueryFor(null), cancellationToken),
            await repository.CountAsync(QueryFor(AlertStatuses.Unresolved.ToList()), cancellationToken));

        return Results.Ok(new AlertPageResponse(items.Select(AlertResponse.From).ToList(), total, page, pageSize, tabs));
    }

    /// <summary>The cards and the three charts (see <see cref="AlertSummaryResponse"/>). category / severity / location narrow them.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IAlertMasterRepository repository,
        IAlertRuleRepository rules,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? category = null,
        string? severity = null,
        string? location = null)
    {
        var clientId = ClientOf(currentUser);
        var now = DateTime.UtcNow;
        var today = now.Date;
        var since30 = today.AddDays(-29);

        var alerts = (await repository.GetRecentOrOpenAsync(clientId, since30, cancellationToken))
            .Select(AlertResponse.From)
            .Where(a => Clean(category) is null || Same(a.Category, category))
            .Where(a => Clean(severity) is null || Same(a.Severity, severity))
            .Where(a => Clean(location) is null || Same(a.Location, location))
            .ToList();

        var open = alerts.Where(a => a.Status != AlertStatuses.Resolved).ToList();
        var last30 = alerts.Where(a => a.Time >= since30).ToList();

        var trend = Enumerable.Range(0, 7)
            .Select(i => today.AddDays(i - 6))
            .Select(day =>
            {
                var ofDay = last30.Where(a => a.Time >= day && a.Time < day.AddDays(1)).ToList();
                return new AlertTrendPoint(day, day.ToString("dd MMM"),
                    ofDay.Count(a => a.Severity == "Critical"), ofDay.Count(a => a.Severity == "High"),
                    ofDay.Count(a => a.Severity == "Medium"), ofDay.Count(a => a.Severity == "Low"), ofDay.Count);
            })
            .ToList();

        List<AlertCount> CountsOf(IEnumerable<string> names, Func<AlertResponse, string> key) =>
            names.Select(name =>
            {
                var count = last30.Count(a => key(a) == name);
                return new AlertCount(name, count, last30.Count == 0 ? 0 : Math.Round(100.0 * count / last30.Count, 1));
            }).ToList();

        var ruleList = await rules.GetAllForClientAsync(clientId, null, cancellationToken);
        var acknowledged = last30.Where(a => a.MinutesToAcknowledge is not null).ToList();
        var resolved = last30.Where(a => a.MinutesToResolve is not null).ToList();

        return Results.Ok(new AlertSummaryResponse(
            open.Count(a => a.Severity == "Critical"),
            open.Count(a => a.Severity == "High"),
            open.Count(a => a.Severity == "Medium"),
            open.Count(a => a.Severity == "Low"),
            alerts.Count(a => a.Status == AlertStatuses.Resolved && a.ResolvedAt >= today),
            last30.Count,
            trend,
            CountsOf(AlertDefaults.Categories, a => a.Category),
            CountsOf(AlertStatuses.All, a => a.Status),
            acknowledged.Count == 0 ? null : Math.Round(acknowledged.Average(a => a.MinutesToAcknowledge!.Value), 1),
            resolved.Count == 0 ? null : Math.Round(resolved.Average(a => a.MinutesToResolve!.Value), 1),
            ruleList.Count,
            ruleList.Count(r => r.Enabled)));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        IAlertMasterRepository repository,
        ILocationMasterRepository locations,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var places = await locations.GetAllForClientAsync(clientId, cancellationToken);
        var (orders, _) = await jobOrders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, 200, cancellationToken);

        return Results.Ok(new
        {
            Tabs = new[] { "active", "unresolved", "acknowledged", "inProgress", "resolved", "all" },
            Statuses = AlertStatuses.All,
            Categories = AlertDefaults.Categories,
            DefaultCategory = AlertDefaults.DefaultCategory,
            Severities = AlertDefaults.Severities,
            DefaultSeverity = AlertDefaults.DefaultSeverity,
            RelatedTypes = AlertDefaults.RelatedTypes,
            Sources = AlertDefaults.Sources,
            Channels = AlertDefaults.Channels,
            WebhookChannels = AlertDefaults.WebhookChannels,
            Locations = Merge(places.Select(l => l.LocationName).OfType<string>(), await repository.GetDistinctLocationsAsync(clientId, cancellationToken)),
            JobOrders = orders.Select(o => new { o.Id, o.JobOrderNo, o.JobName, Label = $"{o.JobOrderNo} – {o.JobName}", o.LocationName }),
            Periods = new[] { "today", "last7Days", "last30Days", "thisMonth", "lastMonth" }
        });
    }

    private static async Task<IResult> GetNextIdAsync(IAlertMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok(new { AlertId = await NextAlertIdAsync(repository, ClientOf(currentUser), cancellationToken) });

    private static async Task<IResult> ExportAsync(
        IAlertMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? tab = "all",
        string? status = null,
        string? category = null,
        string? severity = null,
        string? relatedType = null,
        string? location = null,
        string? source = null,
        string? search = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var window = Window(period, from, to, DateTime.UtcNow);
        var statuses = StatusesOf(status) ?? StatusesOfTab(tab);
        var rows = await repository.FindAllAsync(
            new AlertQuery(ClientOf(currentUser), statuses, Clean(category), Clean(severity), Clean(relatedType), Clean(location), Clean(source), null,
                Clean(search), window.From, window.To, null, true),
            cancellationToken);

        return CsvFile(
            "alerts",
            "Alert ID,Title,Description,Category,Severity,Related Type,Related To,Location,Time,Status,Source,Rule,Channels,Acknowledged At,Acknowledged By,Resolved At,Resolved By,Resolution",
            rows.Select(AlertResponse.From).Select(a => new[]
            {
                Csv(a.AlertId), Csv(a.Title), Csv(a.Description), Csv(a.Category), Csv(a.Severity), Csv(a.RelatedType), Csv(a.RelatedTo), Csv(a.Location),
                Date(a.Time), Csv(a.Status), Csv(a.Source), Csv(a.RuleName), Csv(string.Join("; ", a.Channels)), Date(a.AcknowledgedAt), Csv(a.AcknowledgedBy),
                Date(a.ResolvedAt), Csv(a.ResolvedBy), Csv(a.Resolution)
            }));
    }

    private static async Task<IResult> GetByAssetAsync(string assetId, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var alerts = await repository.GetByAssetIdAsync(assetId, cancellationToken);
        return Results.Ok(alerts.Where(a => Visible(a, currentUser)).Select(AlertResponse.From));
    }

    private static async Task<IResult> GetByIdAsync(string id, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Viewed, cancellationToken);
        return Results.Ok(AlertResponse.From(alert));
    }

    // ------------------------------------------------------------------ alerts: commands

    /// <summary>Raise Alert (by hand). It goes out on the client's enabled channels for its severity.</summary>
    private static async Task<IResult> CreateAsync(
        SaveAlertRequest request,
        IAlertMasterRepository repository,
        IAlertChannelSettingsRepository channels,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var alert = new AlertMaster
        {
            Category = "Others",
            Severity = "Medium",
            Source = "Manual",
            ClientId = user?.ClientId,
            TenantId = user?.TenantId
        };

        request.ApplyTo(alert);

        if (await LinkJobAsync(alert, jobOrders, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        alert = await RaiseAsync(alert, request.Channels is null ? null : alert.Channels, user?.UserName ?? request.UserName, repository, channels, cancellationToken);

        await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/alert-masters/{alert.Id}", AlertResponse.From(alert));
    }

    /// <summary>Edit. Status changes go through acknowledge / start / resolve / reopen.</summary>
    private static async Task<IResult> UpdateAsync(
        string id,
        SaveAlertRequest request,
        IAlertMasterRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        if (!AlertLifecycle.Allows(AlertStatuses.Of(alert.Status), AlertLifecycle.Edit))
        {
            return Results.Conflict(new { message = "A resolved alert cannot be edited; reopen it first." });
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var relatedBefore = (alert.RelatedType, alert.RelatedId, alert.RelatedTo);
        request.ApplyTo(alert);

        if ((alert.RelatedType, alert.RelatedId, alert.RelatedTo) != relatedBefore
            && await LinkJobAsync(alert, jobOrders, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var userName = UserOf(currentUser, request.UserName);
        alert.History.Add(new AlertEvent { At = DateTime.UtcNow, By = userName, Action = "Updated" });

        return await SaveAsync(alert, userName, repository, eventLogger, cancellationToken);
    }

    private static Task<IResult> AcknowledgeAsync(string id, AlertActionRequest? request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        MoveAsync(id, AlertLifecycle.Acknowledge, request?.Note, request?.UserName, repository, currentUser, eventLogger, cancellationToken);

    private static Task<IResult> StartAsync(string id, AlertActionRequest? request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        MoveAsync(id, AlertLifecycle.Start, request?.Note, request?.UserName, repository, currentUser, eventLogger, cancellationToken);

    private static Task<IResult> ResolveAsync(string id, ResolveAlertRequest? request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        MoveAsync(id, AlertLifecycle.Resolve, request?.Resolution, request?.UserName, repository, currentUser, eventLogger, cancellationToken);

    private static Task<IResult> ReopenAsync(string id, AlertActionRequest? request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        MoveAsync(id, AlertLifecycle.Reopen, request?.Note, request?.UserName, repository, currentUser, eventLogger, cancellationToken);

    /// <summary>
    /// The status menu: moves the alert to Open, Acknowledged, In Progress or Resolved from any status (reopen from any,
    /// acknowledge from In Progress, …). Who and when go into the alert's history; the note is the resolution when resolving.
    /// </summary>
    private static async Task<IResult> SetStatusAsync(string id, SetAlertStatusRequest request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (AlertStatuses.Parse(request.Status) is not { } target)
        {
            return Invalid("Status", $"Status must be one of: {string.Join(", ", AlertStatuses.All)}.");
        }

        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        var current = AlertStatuses.Of(alert.Status);

        if (current == target)
        {
            return Results.Ok(AlertResponse.From(alert));
        }

        var userName = UserOf(currentUser, request.UserName);
        var now = DateTime.UtcNow;
        var note = Clean(request.Note);

        if (target != AlertStatuses.Resolved)
        {
            alert.ResolvedAt = null;
            alert.ResolvedBy = null;
            alert.Resolution = null;
        }

        switch (target)
        {
            case AlertStatuses.Open:
                alert.AcknowledgedAt = null;
                alert.AcknowledgedBy = null;
                alert.StartedAt = null;
                break;

            case AlertStatuses.Acknowledged:
                alert.AcknowledgedAt = now;
                alert.AcknowledgedBy = userName;
                alert.StartedAt = null;
                break;

            case AlertStatuses.InProgress:
                alert.StartedAt = now;
                alert.AcknowledgedAt ??= now;
                alert.AcknowledgedBy ??= userName;
                break;

            case AlertStatuses.Resolved:
                alert.ResolvedAt = now;
                alert.ResolvedBy = userName;
                alert.Resolution = note ?? alert.Resolution;
                alert.AcknowledgedAt ??= now;
                alert.AcknowledgedBy ??= userName;
                break;
        }

        alert.Status = target;
        alert.History.Add(new AlertEvent { At = now, By = userName, Action = $"Status changed from {current} to {target}", Note = note });

        return await SaveAsync(alert, userName, repository, eventLogger, cancellationToken);
    }

    private static async Task<IResult> AddNoteAsync(string id, AlertActionRequest request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Note) is not { } note)
        {
            return Invalid("Note", "Write a note.");
        }

        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        var userName = UserOf(currentUser, request.UserName);
        alert.History.Add(new AlertEvent { At = DateTime.UtcNow, By = userName, Action = "Note", Note = note });
        return await SaveAsync(alert, userName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Acknowledges the selected Open alerts; returns the count and the alert ids skipped (not Open).</summary>
    private static Task<IResult> BulkAcknowledgeAsync(BulkAlertRequest request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        BulkMoveAsync(request, AlertLifecycle.Acknowledge, repository, currentUser, eventLogger, cancellationToken);

    private static Task<IResult> BulkResolveAsync(BulkAlertRequest request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        BulkMoveAsync(request, AlertLifecycle.Resolve, repository, currentUser, eventLogger, cancellationToken);

    private static async Task<IResult> DeleteAsync(string id, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        if (!await repository.SoftDeleteAsync(alert.Id, UserOf(currentUser), cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(BulkAlertRequest request, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one alert.");
        }

        var deleted = await repository.SoftDeleteManyAsync(request.Ids, ClientOf(currentUser), UserOf(currentUser, request.UserName), cancellationToken);
        return Results.Ok(new { deleted });
    }

    // ------------------------------------------------------------------ rules

    /// <summary>The alert rules, with how many unresolved alerts each has raised. enabled / category / severity / search filter.</summary>
    private static async Task<IResult> GetRulesAsync(
        IAlertRuleRepository rules,
        IAlertMasterRepository alerts,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        bool? enabled = null,
        string? category = null,
        string? severity = null,
        string? search = null)
    {
        var clientId = ClientOf(currentUser);
        var list = (await rules.GetAllForClientAsync(clientId, null, cancellationToken))
            .Where(r => enabled is null || r.Enabled == enabled)
            .Where(r => Clean(category) is null || Same(r.Category, category))
            .Where(r => Clean(severity) is null || Same(r.Severity, severity))
            .Where(r => Clean(search) is not { } text || Has(r.RuleName, text) || Has(r.Condition, text) || Has(r.RuleId, text))
            .OrderBy(r => r.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var open = (await alerts.FindAllAsync(
                new AlertQuery(clientId, [AlertStatuses.Open, AlertStatuses.Acknowledged, AlertStatuses.InProgress], null, null, null, null, "Rule", null, null, null, null, null, true),
                cancellationToken))
            .Where(a => a.RuleId is not null)
            .GroupBy(a => a.RuleId!)
            .ToDictionary(g => g.Key, g => g.Count());

        return Results.Ok(list.Select(r => AlertRuleResponse.From(r, open.GetValueOrDefault(r.Id))));
    }

    private static async Task<IResult> GetRuleAsync(string id, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var (rule, error) = await LoadRuleAsync(id, rules, currentUser, cancellationToken);
        return rule is null ? error! : Results.Ok(AlertRuleResponse.From(rule));
    }

    /// <summary>Create Alert Rule: Rule Name and Condition required; Category IoT / Tracking and Severity High by default; enabled.</summary>
    private static async Task<IResult> CreateRuleAsync(SaveAlertRuleRequest request, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();

        if (await rules.ValueExistsAsync(user?.ClientId, "rule_name", request.RuleName!, null, cancellationToken))
        {
            return Results.Conflict(new { message = $"A rule named '{request.RuleName!.Trim()}' already exists." });
        }

        var rule = new AlertRule
        {
            RuleId = await rules.NextNumberAsync(user?.ClientId, "rule_id", AlertDefaults.RulePrefix, 3, cancellationToken),
            Category = AlertDefaults.DefaultCategory,
            Severity = AlertDefaults.DefaultSeverity,
            Enabled = true,
            ClientId = user?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow
        };

        request.ApplyTo(rule);
        rule.Status = rule.Enabled ? "Enabled" : "Disabled";
        rule = await rules.CreateAsync(rule, cancellationToken);

        await eventLogger.LogAsync(RuleEntityName, rule.Id, rule.RuleId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/alert-masters/rules/{rule.Id}", AlertRuleResponse.From(rule));
    }

    private static async Task<IResult> UpdateRuleAsync(string id, SaveAlertRuleRequest request, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (rule, error) = await LoadRuleAsync(id, rules, currentUser, cancellationToken);

        if (rule is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (Clean(request.RuleName) is { } name && !Same(name, rule.RuleName)
            && await rules.ValueExistsAsync(rule.ClientId, "rule_name", name, rule.Id, cancellationToken))
        {
            return Results.Conflict(new { message = $"A rule named '{name}' already exists." });
        }

        request.ApplyTo(rule);
        return await SaveRuleAsync(rule, UserOf(currentUser, request.UserName), rules, eventLogger, cancellationToken);
    }

    /// <summary>The toggle in the rules list.</summary>
    private static async Task<IResult> SetRuleEnabledAsync(string id, SetAlertRuleEnabledRequest request, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (rule, error) = await LoadRuleAsync(id, rules, currentUser, cancellationToken);

        if (rule is null)
        {
            return error!;
        }

        rule.Enabled = request.Enabled;
        return await SaveRuleAsync(rule, UserOf(currentUser, request.UserName), rules, eventLogger, cancellationToken);
    }

    /// <summary>Fires the rule: raises an alert with its category and severity on its channels. A disabled rule is refused (409).</summary>
    private static async Task<IResult> TriggerRuleAsync(
        string id,
        TriggerAlertRuleRequest? request,
        IAlertRuleRepository rules,
        IAlertMasterRepository repository,
        IAlertChannelSettingsRepository channels,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (rule, error) = await LoadRuleAsync(id, rules, currentUser, cancellationToken);

        if (rule is null)
        {
            return error!;
        }

        if (!rule.Enabled)
        {
            return Results.Conflict(new { message = $"Rule {rule.RuleId} is disabled." });
        }

        var userName = UserOf(currentUser, request?.UserName);
        var alert = new AlertMaster
        {
            Title = Clean(request?.Title) ?? rule.RuleName,
            Description = Clean(request?.Description) ?? rule.Condition,
            Category = rule.Category,
            Severity = rule.Severity,
            RelatedType = Clean(request?.RelatedType),
            RelatedId = Clean(request?.RelatedId),
            RelatedTo = Clean(request?.RelatedTo),
            Location = Clean(request?.Location),
            RaisedAt = request?.RaisedAt?.ToUniversalTime(),
            Source = "Rule",
            RuleId = rule.Id,
            RuleName = rule.RuleName,
            TriggerCondition = rule.Condition,
            ClientId = rule.ClientId,
            TenantId = rule.TenantId
        };

        if (await LinkJobAsync(alert, jobOrders, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        alert = await RaiseAsync(alert, rule.Channels, userName, repository, channels, cancellationToken);

        rule.LastTriggeredAt = DateTime.UtcNow;
        rule.TriggerCount++;
        await rules.UpdateAsync(rule.Id, rule, cancellationToken);

        await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/alert-masters/{alert.Id}", AlertResponse.From(alert));
    }

    /// <summary>Deletes a rule. Alerts it raised are kept (they still show the rule name).</summary>
    private static async Task<IResult> DeleteRuleAsync(string id, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (rule, error) = await LoadRuleAsync(id, rules, currentUser, cancellationToken);

        if (rule is null)
        {
            return error!;
        }

        if (!await rules.SoftDeleteAsync(rule.Id, UserOf(currentUser), cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(RuleEntityName, rule.Id, rule.RuleId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    // ------------------------------------------------------------------ channels

    private static async Task<IResult> GetChannelsAsync(IAlertChannelSettingsRepository channels, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var settings = await channels.GetForClientAsync(ClientOf(currentUser), cancellationToken);
        return Results.Ok(AlertText.ChannelsWithDefaults(settings).Select(ToResponse));
    }

    /// <summary>Notification Channels: In-App, Email, SMS on / off, with recipients and an optional minimum severity.</summary>
    private static async Task<IResult> SaveChannelsAsync(SaveAlertChannelsRequest request, IAlertChannelSettingsRepository channels, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (request.Channels is null || request.Channels.Count == 0)
        {
            return Invalid("Channels", "Send at least one channel.");
        }

        if (request.Channels.FirstOrDefault(c => AlertDefaults.ChannelOf(c.Channel) is null) is { } unknown)
        {
            return Invalid("Channels", $"Unknown channel '{unknown.Channel}'. Use: {string.Join(", ", AlertDefaults.Channels)}.");
        }

        if (request.Channels.FirstOrDefault(c => Clean(c.MinSeverity) is not null && AlertDefaults.SeverityOf(c.MinSeverity) is null) is { } badSeverity)
        {
            return Invalid("MinSeverity", $"Unknown severity '{badSeverity.MinSeverity}'.");
        }

        if (request.Channels.FirstOrDefault(c => Clean(c.WebhookUrl) is { } url
                && !(Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))) is { } badUrl)
        {
            return Invalid("WebhookUrl", $"'{badUrl.WebhookUrl}' is not a valid http(s) URL.");
        }

        var user = currentUser.GetCurrentUser();
        var settings = await channels.GetForClientAsync(user?.ClientId, cancellationToken)
            ?? new AlertChannelSettings { ClientId = user?.ClientId, TenantId = user?.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = user?.UserName ?? request.UserName };

        var merged = AlertText.ChannelsWithDefaults(settings);

        foreach (var change in request.Channels)
        {
            var name = AlertDefaults.ChannelOf(change.Channel)!;
            var channel = merged.First(c => c.Channel == name);
            channel.Enabled = change.Enabled;
            channel.MinSeverity = AlertDefaults.SeverityOf(change.MinSeverity);

            if (change.WebhookUrl is not null)
            {
                channel.WebhookUrl = Clean(change.WebhookUrl);
            }

            if (change.Recipients is not null)
            {
                channel.Recipients = change.Recipients.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        settings.Channels = merged;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = user?.UserName ?? request.UserName;
        await channels.SaveAsync(settings, cancellationToken);

        return Results.Ok(merged.Select(ToResponse));
    }

    // ------------------------------------------------------------------ shared

    /// <summary>
    /// Numbers, stamps and stores a new alert (Open, with a Raised event) and records the channels it goes out on:
    /// <paramref name="ruleChannels"/> limits them; the client's channel settings decide which are on. Used by the
    /// KPI screen too, when a reading falls into red.
    /// </summary>
    internal static async Task<AlertMaster> RaiseAsync(
        AlertMaster alert,
        IReadOnlyCollection<string>? ruleChannels,
        string? userName,
        IAlertMasterRepository repository,
        IAlertChannelSettingsRepository channels,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var settings = AlertText.ChannelsWithDefaults(await channels.GetForClientAsync(alert.ClientId, cancellationToken));

        alert.AlertId = await NextAlertIdAsync(repository, alert.ClientId, cancellationToken);
        alert.Status = AlertStatuses.Open;
        alert.RaisedAt ??= now;
        alert.Channels = AlertText.SendOn(settings, ruleChannels, AlertText.SeverityOf(alert));
        alert.CreatedAt = now;
        alert.CreatedBy = userName;
        alert.IsDeleted = false;
        alert.History = [new AlertEvent { At = now, By = userName, Action = "Raised", Note = alert.Source == "Manual" ? null : alert.RuleName }];

        return await repository.CreateAsync(alert, cancellationToken);
    }

    private static Task<string> NextAlertIdAsync(IAlertMasterRepository repository, string? clientId, CancellationToken cancellationToken) =>
        repository.NextNumberAsync(clientId, "alert_id", AlertDefaults.Prefix, 5, cancellationToken);

    /// <summary>The status filter: one status or a comma-separated list (e.g. "Open,Acknowledged"); null when none is sent.</summary>
    private static IReadOnlyCollection<string>? StatusesOf(string? status) =>
        Clean(status) is { } text
            ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(AlertStatuses.Of).Distinct().ToList()
            : null;

    private static IReadOnlyCollection<string>? StatusesOfTab(string? tab) =>
        tab?.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant() switch
        {
            "all" => null,
            "unresolved" => AlertStatuses.Unresolved,
            "acknowledged" => [AlertStatuses.Acknowledged],
            "inprogress" => [AlertStatuses.InProgress],
            "resolved" => [AlertStatuses.Resolved],
            _ => [AlertStatuses.Open]
        };

    /// <summary>For a Job Order, resolves the id or number and fills in Related To (the number), the id and the location.</summary>
    private static async Task<IResult?> LinkJobAsync(AlertMaster alert, IJobOrderRepository jobOrders, CancellationToken cancellationToken)
    {
        if (!Same(alert.RelatedType, "Job Order") || (alert.RelatedId ?? alert.RelatedTo) is not { } reference)
        {
            return null;
        }

        var job = await ProgressLogEndpoints.FindJobOrderAsync(reference, jobOrders, alert.ClientId, cancellationToken);

        if (job is null)
        {
            return Invalid("RelatedId", $"Job Order '{reference}' not found.");
        }

        alert.RelatedType = "Job Order";
        alert.RelatedId = job.Id;
        alert.RelatedTo = job.JobOrderNo;
        alert.Location ??= job.LocationName;
        return null;
    }

    private static async Task<IResult> MoveAsync(string id, string action, string? note, string? requestUser, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (alert, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (alert is null)
        {
            return error!;
        }

        var userName = UserOf(currentUser, requestUser);
        return Move(alert, action, note, userName) is { } refused
            ? refused
            : await SaveAsync(alert, userName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Applies a lifecycle action; returns a 409 when the alert's status does not allow it.</summary>
    private static IResult? Move(AlertMaster alert, string action, string? note, string? userName)
    {
        var status = AlertStatuses.Of(alert.Status);

        if (!AlertLifecycle.Allows(status, action))
        {
            return Results.Conflict(new { message = $"Alert {alert.AlertId} is {status}; it cannot be {Past(action)}." });
        }

        var now = DateTime.UtcNow;

        switch (action)
        {
            case AlertLifecycle.Acknowledge:
                alert.Status = AlertStatuses.Acknowledged;
                alert.AcknowledgedAt = now;
                alert.AcknowledgedBy = userName;
                break;

            case AlertLifecycle.Start:
                alert.Status = AlertStatuses.InProgress;
                alert.StartedAt = now;
                alert.AcknowledgedAt ??= now;
                alert.AcknowledgedBy ??= userName;
                break;

            case AlertLifecycle.Resolve:
                alert.Status = AlertStatuses.Resolved;
                alert.ResolvedAt = now;
                alert.ResolvedBy = userName;
                alert.Resolution = Clean(note) ?? alert.Resolution;
                alert.AcknowledgedAt ??= now;
                alert.AcknowledgedBy ??= userName;
                break;

            case AlertLifecycle.Reopen:
                alert.Status = AlertStatuses.Open;
                alert.ResolvedAt = null;
                alert.ResolvedBy = null;
                alert.Resolution = null;
                alert.AcknowledgedAt = null;
                alert.AcknowledgedBy = null;
                alert.StartedAt = null;
                break;
        }

        alert.History.Add(new AlertEvent { At = now, By = userName, Action = Past(action) is var p ? char.ToUpperInvariant(p[0]) + p[1..] : action, Note = Clean(note) });
        return null;
    }

    private static string Past(string action) => action switch
    {
        AlertLifecycle.Acknowledge => "acknowledged",
        AlertLifecycle.Start => "started",
        AlertLifecycle.Resolve => "resolved",
        AlertLifecycle.Reopen => "reopened",
        _ => action
    };

    private static async Task<IResult> BulkMoveAsync(BulkAlertRequest request, string action, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one alert.");
        }

        var userName = UserOf(currentUser, request.UserName);
        var done = 0;
        var skipped = new List<string>();

        foreach (var id in request.Ids.Distinct())
        {
            var (alert, _) = await LoadAsync(id, repository, currentUser, cancellationToken);

            if (alert is null)
            {
                continue;
            }

            if (Move(alert, action, request.Note, userName) is not null)
            {
                skipped.Add(alert.AlertId);
                continue;
            }

            alert.UpdatedAt = DateTime.UtcNow;
            alert.UpdatedBy = userName;

            if (await repository.UpdateAsync(alert.Id, alert, cancellationToken))
            {
                done++;
                await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Updated, cancellationToken);
            }
        }

        return Results.Ok(new { updated = done, skipped });
    }

    private static AlertChannelResponse ToResponse(AlertChannel c) =>
        new(c.Channel, c.Enabled, c.Recipients, c.MinSeverity, c.WebhookUrl, AlertDefaults.WebhookChannels.Contains(c.Channel));

    private static bool Visible(BaseEntity e, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !e.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || e.ClientId == clientId);
    }

    private static async Task<(AlertMaster? Alert, IResult? Error)> LoadAsync(string id, IAlertMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid alert id." }));
        }

        var alert = await repository.GetByIdAsync(id, cancellationToken);
        return alert is null || !Visible(alert, currentUser) ? (null, Results.NotFound()) : (alert, null);
    }

    private static async Task<(AlertRule? Rule, IResult? Error)> LoadRuleAsync(string id, IAlertRuleRepository rules, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid rule id." }));
        }

        var rule = await rules.GetByIdAsync(id, cancellationToken);
        return rule is null || !Visible(rule, currentUser) ? (null, Results.NotFound()) : (rule, null);
    }

    private static async Task<IResult> SaveAsync(AlertMaster alert, string? userName, IAlertMasterRepository repository, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        alert.UpdatedBy = userName;
        alert.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(alert.Id, alert, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, alert.Id, alert.AlertId, EventAction.Updated, cancellationToken);
        return Results.Ok(AlertResponse.From(alert));
    }

    private static async Task<IResult> SaveRuleAsync(AlertRule rule, string? userName, IAlertRuleRepository rules, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        rule.Status = rule.Enabled ? "Enabled" : "Disabled";
        rule.UpdatedBy = userName;
        rule.UpdatedAt = DateTime.UtcNow;

        if (!await rules.UpdateAsync(rule.Id, rule, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(RuleEntityName, rule.Id, rule.RuleId, EventAction.Updated, cancellationToken);
        return Results.Ok(AlertRuleResponse.From(rule));
    }
}
