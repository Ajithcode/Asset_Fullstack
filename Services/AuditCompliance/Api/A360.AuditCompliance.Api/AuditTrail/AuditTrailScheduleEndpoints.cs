using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.AuditTrail;
using A360.AuditCompliance.Domain.ComplianceManagement;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.AuditTrail.AuditTrailSchedule>;

namespace A360.AuditCompliance.Api.AuditTrail;

/// <summary>The Schedule Report dialog; Name and Recipients are needed. The rest are the screen's filters, which the report uses.</summary>
/// <param name="Recipients">One or more email addresses, separated by commas or semicolons.</param>
public sealed record AuditTrailScheduleRequest(
    string? Name, string? Frequency, string? Format, string? Recipients, string? Tab, string? Search, string? Module, string? Action, string? User, string? From, string? To);

/// <summary>The Settings dialog; what is left out stays as it is.</summary>
public sealed record AuditTrailSettingsRequest(string? Retention, bool? AlertSecurity, bool? AlertFailedLogin, bool? MaskIp);

/// <summary>What the two dialogs keep. Nothing sends the reports or alerts, or deletes old events, yet.</summary>
public static class AuditTrailScheduleEndpoints
{
    public static readonly string[] Frequencies = ["Daily", "Weekly", "Monthly", "Quarterly"];
    public static readonly string[] Formats = ["PDF", "Excel", "CSV"];
    public static readonly string[] Retentions = ["1 year", "3 years", "5 years", "7 years", "10 years"];

    public static void MapAuditTrailSchedules(this RouteGroupBuilder module)
    {
        module.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        module.MapPut("/settings", async (AuditTrailSettingsRequest request, Store store, CancellationToken token) => Settings(await store.SaveSettingsAsync((settings, form) =>
        {
            settings.TrailRetention = form.Pick(request.Retention, "Retention", "Log retention period", Retentions, settings.TrailRetention);
            settings.TrailAlertSecurity = request.AlertSecurity ?? settings.TrailAlertSecurity;
            settings.TrailAlertFailedLogin = request.AlertFailedLogin ?? settings.TrailAlertFailedLogin;
            settings.TrailMaskIp = request.MaskIp ?? settings.TrailMaskIp;
        }, token)));

        var group = module.MapGroup("/schedules");
        group.MapGet("", async (Store store, CancellationToken token) => (await store.ListAsync(token)).Select(Show));
        group.MapPost("", async (AuditTrailScheduleRequest request, Store store, CancellationToken token) =>
        {
            var schedule = new AuditTrailSchedule { Status = "Active" };
            Apply(request, schedule);
            await store.AddAsync(schedule, await store.NumberAsync("audit_compliance.audit_trail_schedule", "ATR-", 4, token), $"Scheduled {schedule.Frequency.ToLowerInvariant()} ({schedule.Format})", token);
            return Results.Created($"{AuditTrailModule.Route}/schedules/{schedule.Id}", Show(schedule));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => Show(await store.GetAsync(key, token)));
        group.MapPut("/{key}", async (string key, AuditTrailScheduleRequest request, Store store, CancellationToken token) =>
        {
            var schedule = await store.ForChangeAsync(key, token);
            Apply(request, schedule);
            await store.SaveAsync(schedule, "Schedule updated", token);
            return Show(schedule);
        });
        group.MapDelete<AuditTrailSchedule>();
    }

    private static object Settings(ComplianceSettings s) => new { Retention = s.TrailRetention, AlertSecurity = s.TrailAlertSecurity, AlertFailedLogin = s.TrailAlertFailedLogin, MaskIp = s.TrailMaskIp };

    private static object Show(AuditTrailSchedule s) => new
    {
        Key = s.Id, Id = s.Code, s.Name, s.Frequency, s.Format, Recipients = string.Join(", ", s.Recipients),
        Filters = new { s.Tab, s.Search, s.Module, s.Action, s.User, From = s.From is { } from ? AuditText.Day(from) : null, To = s.To is { } to ? AuditText.Day(to) : null }, s.CreatedBy, s.CreatedAt
    };

    private static void Apply(AuditTrailScheduleRequest request, AuditTrailSchedule s)
    {
        var form = new Form();
        s.Name = form.Need(request.Name, "Name", "Report name", 200);
        s.Frequency = form.Pick(request.Frequency, "Frequency", "Frequency", Frequencies, "Weekly");
        s.Format = form.Pick(request.Format, "Format", "Format", Formats, "PDF");
        s.Recipients = form.Emails(request.Recipients, "Recipients", "Recipients");
        s.Tab = form.Pick(request.Tab, "Tab", "Tab", [.. AuditTrailEndpoints.Tabs.Select(t => t.Key)], "log");
        s.Search = form.Text(request.Search, "Search", "Search");
        s.Module = form.Text(AuditText.Wanted(request.Module), "Module", "Module");
        s.Action = form.Text(AuditText.Wanted(request.Action), "Action", "Action");
        s.User = form.Text(AuditText.Wanted(request.User), "User", "User");
        s.From = form.Day(request.From, "From");
        s.To = form.Day(request.To, "To");
        if (s.From > s.To) form.Error("To", "To can't be before From");
        form.Check();
    }
}
