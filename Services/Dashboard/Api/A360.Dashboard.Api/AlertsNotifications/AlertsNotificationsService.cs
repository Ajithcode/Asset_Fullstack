using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.InspectionOverview;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.AlertsNotifications;
using A360.Dashboard.Repository.AssetOverview;
using A360.Dashboard.Repository.ComplianceOverview;
using A360.Dashboard.Repository.Executive;
using A360.Dashboard.Repository.InspectionOverview;

namespace A360.Dashboard.Api.AlertsNotifications;

/// <summary>
/// Dashboard › Alerts &amp; Notifications. Read-only. Only IoT alerts are stored as alerts; the others are worked out from the records:
/// <list type="bullet">
/// <item>Maintenance: a work order not finished by its due date, raised when that passed;</item>
/// <item>Inspection: one not done by its due day, raised the day after; and one that failed, until all its findings are closed;</item>
/// <item>Compliance: a calibration, audit or compliance inspection past its due day, and a certificate or permit that expired;</item>
/// <item>Asset: a condition assessment that found the asset critical, until a better one;</item>
/// <item>Inventory: a spare part low on stock now. Parts have no site, so they are left out when an organization or site is chosen.</item>
/// </list>
/// The severity is the record's own, else its priority's; failed, expired and critical ones are High.
/// </summary>
public sealed class AlertsNotificationsService(
    IAlertsNotificationsRepository repository,
    IExecutiveDashboardRepository work,
    IInspectionOverviewRepository inspections,
    IComplianceOverviewRepository compliance,
    IAssetOverviewRepository assets,
    DashboardScopeLoader scopes)
{
    public const int DefaultDays = 7;
    public const string All = "all";
    public const string Active = "active";

    private const string Critical = "Critical";
    private const string High = "High";
    private const string Medium = "Medium";
    private const string Low = "Low";

    private const string Open = "Open";
    private const string InProgress = "In Progress";
    private const string Acknowledged = "Acknowledged";
    private const string Closed = "Closed";

    private const string Maintenance = "Maintenance";
    private const string Inspection = "Inspection";
    private const string IoT = "IoT & Tracking";
    private const string Asset = "Asset";
    private const string Compliance = "Compliance";
    private const string Inventory = "Inventory";

    private const int TopRows = 6;

    private static readonly string[] Severities = [Critical, High, Medium, Low];
    private static readonly string[] Statuses = [Open, InProgress, Acknowledged, Closed];
    private static readonly string[] Modules = [Maintenance, Inspection, IoT, Asset, Compliance];
    private static readonly (string Key, string Name)[] Channels = [("Email", "Email"), ("Sms", "SMS"), ("InApp", "In-App")];
    private static readonly (string Name, double Hours)[] Ages =
        [("< 1 Hour", 1), ("1 – 4 Hours", 4), ("4 – 8 Hours", 8), ("8 – 24 Hours", 24), ("> 24 Hours", double.MaxValue)];

    /// <summary>all = raised in the period; active = not closed now; or a severity, of the period.</summary>
    public static readonly string[] Views = [All, Active, .. Severities.Select(s => s.ToLowerInvariant())];

    private sealed record Alert(
        string Id, string Source, string? Reference, string What, string Module, string Severity, string Status, DateTime RaisedAt,
        string? AssetKey, string? AssetName, params string?[] SiteKeys)
    {
        public bool IsActive => Status != Closed;
    }

    /// <summary>This screen opens on the last 7 days, unlike the other dashboards.</summary>
    public static DashboardFilterQuery WithDefault(DashboardFilterQuery query) => query.Days is not null || query.From is not null || query.To is not null
        ? query
        : new DashboardFilterQuery { OrganizationId = query.OrganizationId, SiteId = query.SiteId, Days = DefaultDays };

    public async Task<DashboardFiltersResponse> GetFiltersAsync(string? clientId, CancellationToken ct) =>
        await scopes.GetFiltersAsync(clientId, ct) with { DefaultDays = DefaultDays };

    public async Task<(AlertsNotificationsResponse? Dashboard, Dictionary<string, string[]>? Errors)> GetAsync(
        string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var notificationsTask = repository.GetNotificationsAsync(clientId, period.Previous.From, period.To, ct);
        var alertsTask = LoadAsync(clientId, query, period.Previous.From, now, ct);
        await Task.WhenAll(notificationsTask, alertsTask);

        var (scope, alerts, errors) = alertsTask.Result;
        if (errors is not null) return (null, errors);

        var raised = alerts.Where(a => period.Contains(a.RaisedAt)).ToList();
        var active = alerts.Where(a => a.IsActive).ToList();
        var notifications = notificationsTask.Result.Where(n => scope.Covers(n.AssetId)).ToList();
        var mine = notifications.Where(n => period.Contains(n.At)).ToList();
        var sent = mine.Where(IsSent).ToList();

        AlertsKpi Card(string severity) => new(raised.Count(a => a.Severity == severity), Percent(raised.Count(a => a.Severity == severity), raised.Count));

        return (new AlertsNotificationsResponse(
            period.From,
            period.To,
            now,
            new AlertsCards(
                new AlertsKpi(raised.Count, null, Change(raised.Count, alerts.Count(a => period.Previous.Contains(a.RaisedAt)))),
                Card(Critical), Card(High), Card(Medium), Card(Low),
                new AlertsKpi(sent.Count, null, Change(sent.Count, notifications.Count(n => IsSent(n) && period.Previous.Contains(n.At))))),
            Breakdown(raised, a => a.Module, raised.Any(a => a.Module == Inventory) ? [.. Modules, Inventory] : Modules),
            period.Intervals().Select(i =>
            {
                var then = raised.Where(a => a.RaisedAt >= i.From && a.RaisedAt < i.To).ToList();
                return new AlertsTrendPoint(i.Label, i.From, i.To, Count(then, Critical), Count(then, High), Count(then, Medium), Count(then, Low));
            }).ToList(),
            Breakdown(raised, a => a.Status, Statuses),
            Sorted(active).Take(TopRows).Select(a => Row(scope, a, now)).ToList(),
            raised.GroupBy(a => SiteOf(scope, a))
                .Select(g => new AlertsSiteRow(g.Key.Id, g.Key.Name, Count(g, Critical), Count(g, High), Count(g, Medium), Count(g, Low), g.Count()))
                .OrderBy(s => s.Id is null).ThenByDescending(s => s.Total).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            new AlertsDelivery(
                sent.Count,
                sent.Count == 0 ? null : Percent(sent.Count(n => n.Outcome == NotificationOutcomes.Delivered), sent.Count),
                Breakdown(sent, n => n.Outcome, [NotificationOutcomes.Delivered, NotificationOutcomes.Pending, NotificationOutcomes.Failed]).Items,
                mine.Count - sent.Count),
            Breakdown(active, a => Ages.First(b => (now - a.RaisedAt).TotalHours < b.Hours).Name, Ages.Select(b => b.Name)),
            Breakdown(sent, n => Channels.FirstOrDefault(c => c.Key.Equals(n.Channel, StringComparison.OrdinalIgnoreCase)).Name ?? n.Channel, Channels.Select(c => c.Name))), null);
    }

    /// <summary>The alerts of one view, the most severe first, then the newest.</summary>
    public async Task<(List<AlertsRow>? Rows, Dictionary<string, string[]>? Errors)> GetAlertsAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var (scope, alerts, errors) = await LoadAsync(clientId, query, period.From, now, ct);
        if (errors is not null) return (null, errors);

        return (Sorted(alerts.Where(a => view == Active
                ? a.IsActive
                : period.Contains(a.RaisedAt) && (view == All || a.Severity.Equals(view, StringComparison.OrdinalIgnoreCase))))
            .Select(a => Row(scope, a, now)).ToList(), null);
    }

    // ------------------------------------------------------------------ alerts

    /// <summary>Every alert raised since <paramref name="since"/>, plus the older ones still active.</summary>
    private async Task<(DashboardScope Scope, List<Alert> Alerts, Dictionary<string, string[]>? Errors)> LoadAsync(
        string? clientId, DashboardFilterQuery query, DateTime since, DateTime now, CancellationToken ct)
    {
        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        var iotTask = repository.GetIoTAlertsAsync(clientId, since, ct);
        var ordersTask = work.GetWorkOrdersAsync(clientId, since, ct);
        var partsTask = work.GetLowStockPartsAsync(clientId, ct);
        var inspectionsTask = InspectionAlertsAsync(clientId, since, now, ct);
        var itemsTask = compliance.GetItemsAsync(clientId, since, ct);
        var certificatesTask = compliance.GetCertificatesAsync(clientId, now, ct);
        var assessmentsTask = assets.GetAssessmentsAsync(clientId, now, ct);
        await Task.WhenAll(scopeTask, iotTask, ordersTask, partsTask, inspectionsTask, itemsTask, certificatesTask, assessmentsTask);

        var (scope, _, errors) = scopeTask.Result;
        if (errors is not null) return (scope, [], errors);

        var alerts = iotTask.Result.Select(a => new Alert(
                a.Id, "IoTAlert", a.AlertId, a.Message ?? a.EventType ?? "IoT alert", IoT, SeverityOf(a.Severity), StatusOf(a.Status), a.RaisedAt, a.AssetId, a.AssetName, a.SiteId, a.SiteName))
            .Concat(ordersTask.Result.Select(o => OverdueOrder(o, now)).OfType<Alert>())
            .Concat(inspectionsTask.Result)
            .Concat(itemsTask.Result.Select(i => OverdueItem(i, now)).OfType<Alert>())
            .Concat(certificatesTask.Result.Where(c => c.ExpiresAt < now).Select(c => new Alert(
                c.Id, "Certificate", c.Number, $"{c.Name ?? c.Source} expired{(c.Holder is null ? "" : $" – {c.Holder}")}", Compliance, High, Open, c.ExpiresAt!.Value,
                c.AssetKey, null, c.SiteId, c.SiteName)))
            .Concat(CriticalAssets(scope, assessmentsTask.Result))
            .Where(a => scope.Covers(a.AssetKey, a.SiteKeys));
        if (scope.IsEverything)
        {
            alerts = alerts.Concat(partsTask.Result.Select(p => new Alert(
                p.Id, "SparePart", p.PartId, FormattableString.Invariant($"{p.Name ?? p.PartId} low on stock: {p.InStock} left (minimum {p.Minimum})"), Inventory,
                p.InStock <= 0 ? High : Medium, Open, p.UpdatedAt ?? now, null, null)));
        }

        return (scope, alerts.Where(a => a.IsActive || a.RaisedAt >= since).ToList(), null);
    }

    private static Alert? OverdueOrder(ExecutiveWorkOrder order, DateTime now)
    {
        if (WorkOrderRules.IsCancelled(order.Status) || (order.DueDate ?? order.ScheduledDate) is not { } due || due >= now) return null;

        var finished = WorkOrderRules.IsCompleted(order.Status);
        if (finished && ((order.ActualEndDate ?? order.UpdatedAt) is not { } at || WorkOrderRules.IsOnTime(due, at))) return null;

        return new Alert(
            order.Id, "WorkOrder", order.WorkOrderId, $"Work order {order.WorkOrderId} overdue", Maintenance, PriorityOf(order.Priority),
            finished ? Closed : FindingRules.IsInProgress(order.Status) ? InProgress : Open, due, order.AssetId, order.AssetName, order.Site);
    }

    private async Task<List<Alert>> InspectionAlertsAsync(string? clientId, DateTime since, DateTime now, CancellationToken ct)
    {
        var rows = await inspections.GetInspectionsAsync(clientId, since, ct);
        var failed = rows.Where(i => i.Failed && IsDone(i)).ToList();
        var findings = (await inspections.GetFindingsAsync(clientId, now, failed.Select(i => i.Code).OfType<string>().Distinct().ToList(), ct))
            .Where(f => f.InspectionCode is not null).ToLookup(f => f.InspectionCode!, StringComparer.OrdinalIgnoreCase);

        var alerts = new List<Alert>();
        foreach (var i in rows)
        {
            var due = InspectionWindow.DueOf(i);
            var missed = IsDone(i) ? i.CompletedAt?.Date > due?.Date : InspectionWindow.StatusAt(i, now, now) == InspectionWindow.Overdue;
            if (missed && (due?.Date.AddDays(1) ?? i.CreatedAt) is { } raised)
            {
                // One marked overdue by hand can be so before its due day has passed.
                alerts.Add(Of(i, "overdue", PriorityOf(i.Priority), IsDone(i) ? Closed : i.StartedAt is not null ? InProgress : Open, raised < now ? raised : i.CreatedAt ?? now));
            }
        }

        foreach (var i in failed)
        {
            if ((i.CompletedAt ?? InspectionWindow.DueOf(i) ?? i.CreatedAt) is not { } at) continue;
            var raisedBy = i.Code is null ? [] : findings[i.Code].ToList();
            var status = raisedBy.Count > 0 && raisedBy.All(f => FindingRules.IsClosed(f.Status)) ? Closed
                : raisedBy.Any(f => FindingRules.IsClosed(f.Status) || FindingRules.IsInProgress(f.Status) || FindingRules.IsPendingVerification(f.Status)) ? InProgress : Open;
            alerts.Add(Of(i, "failed", High, status, at));
        }

        return alerts;

        bool IsDone(OverviewInspection i) => InspectionWindow.StatusAt(i, now, now) == InspectionWindow.Completed;

        static Alert Of(OverviewInspection i, string what, string severity, string status, DateTime at) => new(
            i.Id, "Inspection", i.Code, $"Inspection {i.Code ?? i.Title} {what}", Inspection, severity, status, at, i.AssetCode, i.AssetName, i.SiteName, i.Location);
    }

    /// <summary>Inspections are left out: they have their own alerts.</summary>
    private static Alert? OverdueItem(ComplianceItem item, DateTime now)
    {
        if (item.Source == Inspection || item.DueAt?.Date.AddDays(1) is not { } raised || raised > now || item.DoneAt < raised) return null;

        return new Alert(
            item.Id, "ComplianceItem", item.Reference, $"{item.Source} {item.Reference ?? item.Requirement} overdue", Compliance, High, item.DoneAt is null ? Open : Closed, raised,
            item.AssetKey, item.AssetName, item.SiteName, item.Location);
    }

    /// <summary>One alert each time an asset's assessments turn critical; closed by the next one that is not.</summary>
    private static IEnumerable<Alert> CriticalAssets(DashboardScope scope, IReadOnlyList<OverviewAssessment> assessments)
    {
        foreach (var asset in assessments.GroupBy(a => scope.FindAsset(a.AssetId)?.Id ?? a.AssetId, StringComparer.OrdinalIgnoreCase))
        {
            OverviewAssessment? since = null;
            foreach (var assessment in asset.OrderBy(a => a.Date))
            {
                if (AssetOverviewSnapshot.ScoreOf(assessment) is not { } score) continue;
                if (score < AssetOverviewSnapshot.WarningScore) since ??= assessment;
                else if (since is not null)
                {
                    yield return Of(since, Closed);
                    since = null;
                }
            }

            if (since is not null) yield return Of(since, Open);
        }

        static Alert Of(OverviewAssessment a, string status) =>
            new(FormattableString.Invariant($"{a.AssetId}:{a.Date:yyyyMMddHHmmss}"), "Assessment", null, "Asset condition critical", Asset, High, status, a.Date, a.AssetId, null);
    }

    // ------------------------------------------------------------------ rows

    private static IEnumerable<Alert> Sorted(IEnumerable<Alert> alerts) =>
        alerts.OrderBy(a => Array.IndexOf(Severities, a.Severity)).ThenByDescending(a => a.RaisedAt).ThenBy(a => a.Id, StringComparer.Ordinal);

    private static AlertsRow Row(DashboardScope scope, Alert alert, DateTime now)
    {
        var asset = scope.FindAsset(alert.AssetKey);
        var name = asset?.Name ?? alert.AssetName;
        var tag = asset?.Tag ?? asset?.RegistrationId ?? alert.AssetKey;
        var about = name is null ? tag : tag is null ? name : $"{name} ({tag})";
        return new AlertsRow(
            alert.Id, alert.Source, alert.Reference, about is null ? alert.What : $"{alert.What} – {about}", alert.Module, alert.Severity, alert.Status, alert.RaisedAt,
            alert.IsActive ? (int)Math.Max(0, (now - alert.RaisedAt).TotalMinutes) : null, asset?.RegistrationId ?? alert.AssetKey, asset?.Tag, name,
            SiteOf(scope, alert) is { Id: not null } site ? site.Name : null);
    }

    private static (string? Id, string Name) SiteOf(DashboardScope scope, Alert alert) =>
        scope.SiteOf(alert.AssetKey, alert.SiteKeys) is { } site ? (site.Id, site.Name) : (null, "No site");

    // ------------------------------------------------------------------ words

    private static string SeverityOf(string? severity) => severity?.Trim().ToLowerInvariant() switch
    {
        "critical" or "emergency" => Critical,
        "high" or "major" => High,
        "info" or "informational" or "low" => Low,
        _ => Medium
    };

    /// <summary>Urgent work is critical; without a priority it is Medium.</summary>
    private static string PriorityOf(string? priority) => string.Equals(priority?.Trim(), "Urgent", StringComparison.OrdinalIgnoreCase) ? Critical : SeverityOf(priority);

    private static string StatusOf(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "resolved" or "closed" or "dismissed" => Closed,
        "acknowledged" => Acknowledged,
        "assigned" or "in progress" => InProgress,
        _ => Open
    };

    private static bool IsSent(SentNotification notification) => notification.Outcome != NotificationOutcomes.Skipped;

    // ------------------------------------------------------------------ maths

    private static int Count(IEnumerable<Alert> alerts, string severity) => alerts.Count(a => a.Severity == severity);

    private static AlertsBreakdown Breakdown<T>(List<T> items, Func<T, string> by, IEnumerable<string> names)
    {
        var counts = items.GroupBy(by).ToDictionary(g => g.Key, g => g.Count());
        return new AlertsBreakdown(items.Count, names.Union(counts.Keys)
            .Select(n => new AlertsSlice(n, n, counts.GetValueOrDefault(n), Percent(counts.GetValueOrDefault(n), items.Count))).ToList());
    }

    private static double Percent(int part, int total) => total == 0 ? 0 : Math.Round(100d * part / total, 1);

    private static double? Change(int current, int before) => before == 0 ? null : Math.Round(100d * (current - before) / before, 1);
}
