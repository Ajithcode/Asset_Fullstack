using System.Text.RegularExpressions;
using A360.Repository.Sequences;

namespace A360.SharedPlatform.Api.NumberingEngine.Shared;

/// <summary>A record type a module numbers today, known without waiting for its first number.</summary>
public sealed record BuiltInRecordType(string Module, string RecordType, string Description, string Example, string? DefaultCounter = null);

/// <summary>The record types the platform's modules number (the catalogue starts with these; modules may register more).</summary>
public static class BuiltInRecordTypes
{
    private const string Platform = "Shared Platform Services";

    public static readonly IReadOnlyList<BuiltInRecordType> All =
    [
        new("Maintenance", "Work Order", "Maintenance work orders", "WO-2026-001"),
        new("Contracts & ERP", "Asset Contract", "Asset contracts", "CTR-000001", "contracts_asset_contract_number"),
        new("WIP / Operations", "Project", "WIP projects", "PRJ-0001", "wip_project_number"),
        new("WIP / Operations", "Asset Allocation", "Assets allocated to projects", "ALC-000001", "wip_asset_allocation_number"),
        new("Movement & Custody", "Asset Movement", "Asset movement requests", "MR-2026-0001"),
        new("Movement & Custody", "Check-Out", "Asset check-outs", "CO-2026-0001"),
        new("Movement & Custody", "Custody Record", "Custody records", "CUS-000001", "custody_record_number"),
        new("Movement & Custody", "Ownership Assignment", "Ownership assignments", "ASN-000001", "ownership_assignment_number"),
        new("Movement & Custody", "Ownership Change", "Ownership change requests", "OWC-000001", "ownership_change_number"),
        new("Movement & Custody", "Reservation", "Asset reservations", "RV-2026-0001"),
        new("Movement & Custody", "Exception", "Movement exceptions", "EXC-000001", "movement_custody_exception_number"),
        new(Platform, "Workflow Definition", "Workflow Engine › workflows", "WF-0001", "platform_workflow_definition"),
        new(Platform, "Workflow Instance", "Workflow Engine › runs", "WFI-000001", "platform_workflow_instance"),
        new(Platform, "Workflow Task", "Workflow Engine › approval / task steps", "WFT-000001", "platform_workflow_task"),
        new(Platform, "Workflow Task Instance", "Workflow Engine › hand-made tasks", "WI-000001", "platform_workflow_task_instance"),
        new(Platform, "Checklist Item", "Checklist Engine › library items", "ITM-000001", "platform_checklist_item"),
        new(Platform, "Checklist Template", "Checklist Engine › templates", "CHK-00001", "platform_checklist_template"),
        new(Platform, "Incident", "Issue & Exception Engine › incidents (one sequence with defects and issues)", "INC-100001", "platform_issue_record"),
        new(Platform, "Defect", "Issue & Exception Engine › defects", "DEF-100002", "platform_issue_record"),
        new(Platform, "Issue", "Issue & Exception Engine › issues", "ISS-100003", "platform_issue_record"),
        new(Platform, "Checklist", "Checklist Engine › checklists run", "CLR-000001", "platform_checklist_run"),
        new(Platform, "Notification Template", "Notification Engine › templates", "NTT-0001", "platform_notification_template"),
        new(Platform, "Escalation Policy", "Notification Engine › escalation policies", "ESC-001", "platform_notification_escalation_policy"),
        new(Platform, "Notification Alert", "Notification Engine › alerts", "NTA-000001", "platform_notification_alert"),
        new(Platform, "SLA Definition", "SLA Engine › SLA definitions", "SLA-001", "platform_sla_definition"),
        new(Platform, "SLA Tracker", "SLA Engine › clocks", "SLT-000001", "platform_sla_tracker"),
        new(Platform, "SLA Breach Alert", "SLA Engine › breach alerts", "SLB-000001", "platform_sla_breach"),
        new(Platform, "Working Calendar", "Calendar Engine › working calendars", "CAL-001", "platform_calendar_working"),
        new(Platform, "Holiday Calendar", "Calendar Engine › holiday calendars", "HOL-001", "platform_calendar_holiday"),
        new(Platform, "Number Format", "Numbering Engine › number formats", "NF-001", "platform_numbering_format"),
        new(Platform, "Document", "Document Engine › documents", "DOC-000001", "platform_document"),
        new(Platform, "Signature", "Signature Engine › signatures", "SIG-000001", "platform_signature"),
        new(Platform, "Stamp", "Signature Engine › stamp designs", "STP-001", "platform_signature_stamp"),
        new(Platform, "Stamp Impression", "Signature Engine › stamps applied", "STI-000001", "platform_stamp_impression"),
        new(Platform, "Signature Request", "Signature Engine › approval requests", "SGR-000001", "platform_signature_request"),
        new(Platform, "Report", "Reporting Engine › custom reports", "RPT-0001", "platform_report"),
        new(Platform, "Dashboard", "Reporting Engine › custom dashboards", "DSH-001", "platform_report_dashboard")
    ];
}

/// <summary>Puts the built-in record types in the catalogue at start-up (those already there keep what they have).</summary>
public sealed class NumberingCatalogSeeder(IServiceScopeFactory scopes, ILogger<NumberingCatalogSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var catalog = scope.ServiceProvider.GetRequiredService<NumberedRecordTypeRepository>();
            foreach (var type in BuiltInRecordTypes.All)
            {
                if (await catalog.GetAsync(type.Module, type.RecordType, null, stoppingToken) is { Description: not null })
                {
                    continue;
                }

                await catalog.RegisterAsync(type.Module, type.RecordType, null, type.Description, type.Example, type.DefaultCounter, "built-in", stoppingToken);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Numbering catalogue could not be seeded; it fills as numbers are issued.");
        }
    }
}

public static partial class NumberingText
{
    [GeneratedRegex("[A-Za-z0-9]+")]
    private static partial Regex Word();

    /// <summary>"Work Order" → "WO", "Inspection" → "INS".</summary>
    public static string Initials(string recordType)
    {
        var words = Word().Matches(recordType).Select(m => m.Value.ToUpperInvariant()).ToList();
        return words.Count switch
        {
            0 => "NO",
            1 => words[0].Length <= 3 ? words[0] : words[0][..3],
            _ => string.Concat(words.Take(4).Select(w => w[0]))
        };
    }

    /// <summary>The built-in default the engine uses for a record type that has neither a format nor a sequence.</summary>
    public static NumberingDefault EngineDefault(string module, string recordType, string? prefix) =>
        new($"numbering-engine:{module.Trim().ToLowerInvariant()}:{recordType.Trim().ToLowerInvariant()}",
            n => $"{(string.IsNullOrWhiteSpace(prefix) ? Initials(recordType) : prefix.Trim().ToUpperInvariant())}-{n:D6}");

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Context values from a caller: at most 10, names letters / digits / '_'.</summary>
    public static Dictionary<string, string> Context(Dictionary<string, string>? context) =>
        (context ?? []).Where(c => Regex.IsMatch(c.Key ?? "", "^[A-Za-z0-9_]{1,30}$") && !string.IsNullOrWhiteSpace(c.Value)).Take(10)
            .ToDictionary(c => c.Key, c => c.Value.Trim().Length > 100 ? c.Value.Trim()[..100] : c.Value.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>The engine's own record numbers (formats: NF-001), through the same numbering as every module.</summary>
public sealed class NumberingNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Format = new("platform_numbering_format", n => $"NF-{n:D3}");

    public Task<string> FormatAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Number Format", Format, clientId, cancellationToken);
}
