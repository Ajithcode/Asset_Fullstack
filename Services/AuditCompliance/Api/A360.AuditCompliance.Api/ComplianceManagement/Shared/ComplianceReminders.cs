using System.Security.Cryptography;
using System.Text;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Certifications;
using A360.AuditCompliance.Api.ComplianceManagement.ExpiryRenewal;
using A360.AuditCompliance.Api.ComplianceManagement.RegulationStandards;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.InspectionCompliance;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Domain.InspectionCompliance;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.AuditCompliance.Repository.ComplianceManagement;
using A360.Domain.Notifications;
using A360.Repository.Outbox;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

/// <summary>
/// What the Settings dialogs promise to happen by itself: reminders, the weekly digest, renewal tasks and requests, and the
/// monthly checks. Each reminder goes out once per date and step; one message lists everything for the same person.
/// Without a known person the notification rules decide who gets it (administrators unless set otherwise).
/// </summary>
public sealed class ComplianceReminders(
    ComplianceRepository<RegulatoryAuthority> authorities, ComplianceRepository<ComplianceStandard> standards, ComplianceRepository<Certification> certifications,
    ComplianceRepository<RenewalItem> items, ComplianceRepository<CorrectiveAction> correctiveActions, ComplianceRepository<PreventiveAction> preventiveActions,
    ComplianceRepository<ComplianceInspection> inspections, ComplianceRepository<ComplianceInspectionPlan> plans, ComplianceSettingsRepository settings, RegisterSource source, IOutbox outbox, ComplianceClock clock)
{
    public const string Due = "audit-compliance.compliance-due";
    public const string Overdue = "audit-compliance.compliance-overdue";
    public const string Digest = "audit-compliance.obligation-digest";
    private const string System = "System";
    private const string Page = "/audit-compliance/";

    private readonly Dictionary<string, ComplianceSettings> _settings = [];
    private readonly Dictionary<string, IReadOnlyList<AuditUser>> _users = [];
    private readonly Dictionary<string, Dictionary<string, string?>> _assignees = [];

    private sealed record Notice(string? ClientId, string? User, string Key, string Line, bool IsOverdue);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await CertificationsAsync(cancellationToken);
        await ObligationsAsync(cancellationToken);
        await RenewalsAsync(cancellationToken);
        await CapaAsync(correctiveActions, "capa-management/corrective-action", "corrective action", s => s.CorrectiveReminderDays, cancellationToken);
        await CapaAsync(preventiveActions, "capa-management/preventive-action", "preventive action", s => s.PreventiveReminderDays, cancellationToken);
        await DueAsync(inspections, InspectionRules.IsWaiting, i => i.Planned, i => i.Inspector, i => i.Title, "inspection-compliance", "inspection", s => s.InspectionReminderDays, cancellationToken);
        await DueAsync(plans, _ => true, p => p.NextDue, p => p.Inspector, p => p.Title, "inspection-compliance", "planned inspection", s => s.InspectionReminderDays, cancellationToken);
        await CheckStandardsAsync(cancellationToken);
    }

    private async Task CertificationsAsync(CancellationToken cancellationToken)
    {
        var (notices, changed) = (new List<Notice>(), new List<Certification>());
        foreach (var c in await certifications.AllAsync(cancellationToken))
        {
            var set = await SettingsAsync(c.ClientId, cancellationToken);
            var days = clock.DaysTo(c.ValidUntil);
            if (c.UnderRenewal || days > set.CertificateReminderDays) continue;
            var save = false;
            if (set.AutoRenewalTask && c.RenewalTaskOn is null)
            {
                c.RenewalTaskOn = clock.Today;
                if (c.Renewal == CertificationRules.Completed) c.Renewal = CertificationRules.NotStarted;
                Note(c, "Renewal task created");
                save = true;
            }

            var step = $"{AuditText.Day(c.ValidUntil)}:{(days < 0 ? "expired" : "soon")}";
            if (c.Reminded != step)
            {
                c.Reminded = step;
                notices.Add(new Notice(c.ClientId, await UserAsync(c.ClientId, c.Owner, cancellationToken), $"{c.Id}:{step}", $"{c.CertNo} {c.Name} – {When(days, "expires", "expired")}", days < 0));
                save = true;
            }

            if (save) changed.Add(c);
        }

        await SendAsync("compliance-management/certification", "certificate", notices, cancellationToken);
        foreach (var c in changed) await certifications.SaveAsync(c, cancellationToken);
    }

    private async Task ObligationsAsync(CancellationToken cancellationToken)
    {
        var (notices, changed) = (new List<Notice>(), new List<RegulatoryAuthority>());
        var open = new List<(string? ClientId, string User, string Line)>();
        foreach (var a in (await authorities.AllAsync(cancellationToken)).Where(a => a.Status == "Active"))
        {
            var set = await SettingsAsync(a.ClientId, cancellationToken);
            var save = false;
            foreach (var o in a.Obligations)
            {
                var status = ObligationRules.StatusOf(o, clock.Today, set.ObligationReminderDays);
                if (status == ObligationRules.Compliant || o.NextDue is not { } due) continue;
                var line = $"{a.Code}: {o.Title} – {When(clock.DaysTo(due), "due", "was due")}";
                var user = await UserAsync(a.ClientId, o.Owner, cancellationToken);
                if (set.EmailDigest && user is not null) open.Add((a.ClientId, user, line));
                var step = $"{AuditText.Day(due)}:{(status == ObligationRules.NonCompliant ? "late" : "soon")}";
                if (o.Reminded == step) continue;
                o.Reminded = step;
                notices.Add(new Notice(a.ClientId, user, $"{a.Id}:{o.Number}:{step}", line, status == ObligationRules.NonCompliant));
                save = true;
            }

            if (save) changed.Add(a);
        }

        await SendAsync("compliance-management/regulatory-authority", "obligation", notices, cancellationToken);
        foreach (var a in changed) await authorities.SaveAsync(a, cancellationToken);
        if (clock.Today.DayOfWeek != DayOfWeek.Monday) return;
        foreach (var mine in open.GroupBy(o => (o.ClientId, o.User)))
        {
            await EnqueueAsync($"compliance-digest:{mine.Key.ClientId}:{mine.Key.User}:{AuditText.Day(clock.Today)}", Digest, $"{AuditText.Count(mine.Count(), "obligation")} open this week",
                Lines([.. mine.Select(o => o.Line)]), NotificationSeverities.Info, "compliance-management/regulatory-authority", mine.Key.User, mine.Key.ClientId, cancellationToken);
        }
    }

    private async Task RenewalsAsync(CancellationToken cancellationToken)
    {
        var (notices, changed) = (new List<Notice>(), new List<RenewalItem>());
        foreach (var i in await items.AllAsync(cancellationToken))
        {
            var set = await SettingsAsync(i.ClientId, cancellationToken);
            var days = clock.DaysTo(i.Expiry);
            var save = false;
            if (set.AutoRenewal && set.Alerts[1] && !i.InRenewal && i.Stage < 0 && days <= set.LeadTime)
            {
                RenewalRules.SetStage(i, 0, clock.Today);
                Note(i, "Renewal requested automatically");
                save = true;
            }

            // The smallest reminder step reached, e.g. 7 of "30, 15, 7 Days" from the seventh day on.
            var reached = days < 0 ? -1 : set.Frequency.Replace("Days", "").Split(',').Select(d => int.Parse(d, global::System.Globalization.CultureInfo.InvariantCulture)).Where(d => days <= d).DefaultIfEmpty(int.MaxValue).Min();
            var step = $"{AuditText.Day(i.Expiry)}:{reached}";
            if (reached != int.MaxValue && set.Alerts[days < 0 ? 3 : 0] && i.Reminded != step)
            {
                i.Reminded = step;
                var user = set.Alerts[2] ? (await AssigneesAsync(i.ClientId, cancellationToken)).GetValueOrDefault(i.CodeKey) : null;
                notices.Add(new Notice(i.ClientId, user, $"{i.Id}:{step}", $"{i.Code} {i.Name}, {i.ExpiryType} – {When(days, "expires", "expired")}", days < 0));
                save = true;
            }

            if (save) changed.Add(i);
        }

        await SendAsync("compliance-management/expiry-renewal", "item", notices, cancellationToken);
        foreach (var i in changed) await items.SaveAsync(i, cancellationToken);
    }

    private Task CapaAsync<T>(ComplianceRepository<T> actions, string page, string thing, Func<ComplianceSettings, int> daysBefore, CancellationToken cancellationToken) where T : CapaRecord =>
        DueAsync(actions, a => a.Status != CapaStatus.Closed, a => a.Due, a => a.Owner, a => a.Name, page, thing, daysBefore, cancellationToken);

    /// <summary>Once some days before a record is due, and once when that day has passed.</summary>
    private async Task DueAsync<T>(
        ComplianceRepository<T> records, Func<T, bool> isOpen, Func<T, DateTime> dueOf, Func<T, string?> ownerOf, Func<T, string> nameOf, string page, string thing, Func<ComplianceSettings, int> daysBefore,
        CancellationToken cancellationToken)
        where T : ComplianceRecord
    {
        var (notices, changed) = (new List<Notice>(), new List<T>());
        foreach (var r in (await records.AllAsync(cancellationToken)).Where(isOpen))
        {
            var days = clock.DaysTo(dueOf(r));
            var step = $"{AuditText.Day(dueOf(r))}:{(days < 0 ? "late" : "soon")}";
            if (days > daysBefore(await SettingsAsync(r.ClientId, cancellationToken)) || r.Reminded == step) continue;
            r.Reminded = step;
            notices.Add(new Notice(r.ClientId, await UserAsync(r.ClientId, ownerOf(r), cancellationToken), $"{r.Id}:{step}", $"{r.Code} {nameOf(r)} – {When(days, "due", "was due")}", days < 0));
            changed.Add(r);
        }

        await SendAsync(page, thing, notices, cancellationToken);
        foreach (var r in changed) await records.SaveAsync(r, cancellationToken);
    }

    /// <summary>Monthly checks: a month after the last one, or after the standard was added.</summary>
    private async Task CheckStandardsAsync(CancellationToken cancellationToken)
    {
        foreach (var s in (await standards.AllAsync(cancellationToken)).Where(s => s.Lifecycle == StandardRules.Current))
        {
            var last = s.Checks.Count > 0 ? s.Checks[0].Date : clock.Local(s.CreatedAt ?? clock.UtcNow).Date;
            if (last.AddMonths(1) > clock.Today || !(await SettingsAsync(s.ClientId, cancellationToken)).AutoCheck || !StandardRules.Check(s, clock.Today, System)) continue;
            Note(s, $"Compliance check completed: {s.Checks[0].Score:0.#}% – {s.Checks[0].Result}");
            await standards.SaveAsync(s, cancellationToken);
        }
    }

    // ---- helpers

    private void Note(ComplianceRecord record, string text) => record.History.Insert(0, new ComplianceEvent { At = clock.UtcNow, Text = text, By = System });

    private static string When(int days, string ahead, string past) => days switch
    {
        0 => $"{ahead} today",
        > 0 => $"{ahead} in {AuditText.Count(days, "day")}",
        _ => $"{past} {AuditText.Count(-days, "day")} ago"
    };

    private static string Lines(IReadOnlyList<string> lines) => string.Join("; ", lines.Take(5)) + (lines.Count > 5 ? $"; and {lines.Count - 5} more" : "");

    private async Task SendAsync(string page, string thing, List<Notice> notices, CancellationToken cancellationToken)
    {
        foreach (var group in notices.GroupBy(n => (n.ClientId, n.User, n.IsOverdue)))
        {
            // Named after what is in it: sent again after a crash it is the same message, with anything new it is another.
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', group.Select(n => n.Key).Order(StringComparer.Ordinal)))))[..32];
            var count = AuditText.Count(group.Count(), thing);
            await EnqueueAsync($"compliance-due:{group.Key.User}:{hash}".ToLowerInvariant(), group.Key.IsOverdue ? Overdue : Due, group.Key.IsOverdue ? $"{count} overdue" : $"{count} due soon", Lines([.. group.Select(n => n.Line)]),
                group.Key.IsOverdue ? NotificationSeverities.High : NotificationSeverities.Medium, page, group.Key.User, group.Key.ClientId, cancellationToken);
        }
    }

    private Task EnqueueAsync(string id, string type, string title, string message, string severity, string page, string? user, string? clientId, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(AuditNotifier.MessageType, id, new NotificationEvent(id, type, "Audit & Compliance", title, message, severity, null, null, Page + page, user is null ? null : [user], null, clientId, clock.UtcNow), cancellationToken);

    private async Task<ComplianceSettings> SettingsAsync(string? clientId, CancellationToken cancellationToken) =>
        _settings.TryGetValue(clientId ?? "", out var known) ? known : _settings[clientId ?? ""] = await settings.GetAsync(clientId, cancellationToken);

    /// <summary>The one user with this name; owners can also be a team, or a name two users share.</summary>
    private async Task<string?> UserAsync(string? clientId, string? owner, CancellationToken cancellationToken)
    {
        if (AuditText.Clean(owner) is null) return null;
        if (!_users.TryGetValue(clientId ?? "", out var users)) users = _users[clientId ?? ""] = await source.UsersAsync(clientId, cancellationToken);
        var found = users.Where(u => AuditText.Same(u.UserName, owner) || AuditText.Same(u.Name, owner)).ToList();
        return found.Count == 1 ? found[0].UserName : null;
    }

    /// <summary>Who the register's assets are assigned to, by asset id and tag.</summary>
    private async Task<Dictionary<string, string?>> AssigneesAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (_assignees.TryGetValue(clientId ?? "", out var known)) return known;
        var by = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var assets = await source.AssetsAsync(clientId, cancellationToken);
        foreach (var asset in assets) by.TryAdd(asset.RegistrationId, asset.AssignedToUserId);
        foreach (var asset in assets.Where(a => a.Tag is not null)) by.TryAdd(asset.Tag!, asset.AssignedToUserId);
        return _assignees[clientId ?? ""] = by;
    }
}

public sealed class ComplianceReminderWorker(IServiceScopeFactory scopes, ILogger<ComplianceReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ComplianceReminders>().RunAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Compliance reminders failed; trying again in an hour.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
