using A360.Domain.Entities;
using A360.Inspection.Api.Contracts;
using A360.Inspection.Api.Services;
using A360.Inspection.Domain.Entities;
using A360.Inspection.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using InspectionEntity = A360.Inspection.Domain.Entities.Inspection;
using InspectionFindingEntity = A360.Inspection.Domain.Entities.InspectionFinding;
using InspectionPlanEntity = A360.Inspection.Domain.Entities.InspectionPlan;

namespace A360.Inspection.Api.Endpoints;

// ---------------------------------------------------------------- reads

public sealed record FindingGroup(string Key, string Label, int Count, int Open, int Overdue, int Critical, int Major,
    IReadOnlyList<FindingGroupItem> Findings);

public sealed record FindingGroupItem(string Id, string FindingCode, string Title, string Severity, string Priority, string Status, string? DueDate);

public sealed record LevelCount(string Name, int Count, double Percent);

public sealed record MatrixCell(string Severity, string Priority, int Count);

/// <param name="InProgress">As the Defects screen counts it: in progress or pending verification.</param>
public sealed record DefectTiles(int Total, int Open, int InProgress, int PendingVerification, int Resolved, int Overdue);

public sealed record EvidenceTiles(int TotalFindings, int WithEvidence, double WithEvidencePercent, int Photos, int Videos, long AverageFileBytes, long TotalBytes);

/// <param name="AverageClosureDays">Action raised → completed, over completed actions.</param>
/// <param name="OnTimeClosurePercent">Completed actions finished on or before their target date (null target: not on time).</param>
public sealed record CorrectiveActionTiles(int TotalFindings, int WithAction, int Open, int InProgress, int Completed, double? AverageClosureDays, double OnTimeClosurePercent);

/// <param name="VerificationRate">Verified &amp; closed over actions completed.</param>
/// <param name="AverageVerificationDays">Action completed → verified, over verified findings.</param>
public sealed record VerificationTiles(int TotalFindings, int ActionsCompleted, int PendingVerification, int VerifiedClosed, double VerificationRate, double? AverageVerificationDays);

public sealed record FindingSummary(
    DefectTiles Defects,
    IReadOnlyList<LevelCount> BySeverity,
    IReadOnlyList<LevelCount> ByPriority,
    EvidenceTiles Evidence,
    CorrectiveActionTiles CorrectiveActions,
    VerificationTiles Verification);

public sealed record SeverityMatrix(
    IReadOnlyList<SeverityLevel> Levels,
    IReadOnlyList<PriorityLevel> Priorities,
    IReadOnlyList<LevelCount> BySeverity,
    IReadOnlyList<MatrixCell> Cells);

public sealed record FindingOption(string Id, string FindingCode, string Title, string Severity, string AssetCode, string AssetName, string InspectionCode);

public sealed record InspectionLinkOption(string InspectionCode, string Title, string AssetCode, string AssetName, string Location);

public sealed record FindingFormOptions(
    IReadOnlyList<InspectionLinkOption> Inspections,
    IReadOnlyList<SeverityLevel> Severities,
    IReadOnlyList<PriorityLevel> Priorities,
    IReadOnlyList<string> Owners,
    IReadOnlyList<string> Assignees,
    IReadOnlyList<string> ActionTypes,
    IReadOnlyList<FindingOption> FindingsWithoutAction,
    IReadOnlyList<ScreenOption> VerificationResults,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> CaptureDevices,
    IReadOnlyList<string> EvidenceExtensions,
    long MaxEvidenceBytes);

public sealed record FindingHistoryEntry(string At, string By, string Kind, string Text);

// ---------------------------------------------------------------- writes

public sealed record CorrectiveActionRequest(string? Description, string? AssignedTo, string? ActionType, string? TargetDate, string? Priority, string? WorkOrder);

/// <param name="Status">In Progress or Completed (Open / Initiated puts a completed action back to open).</param>
public sealed record ActionStatusRequest(string? Status, string? Remarks);

public sealed record RemarkRequest(string? Text);

/// <param name="Result">Verified (close), NotVerified (reopen) or Partial (more action); the screen's labels work too.</param>
public sealed record VerifyFindingRequest(string? Result, string? VerifiedBy, DateTime? VerifiedAt, string? Remarks, List<string>? EvidenceIds);

public sealed record EvidenceLinkRequest(string? Url, string? FileName, string? ContentType, long? SizeBytes, string? Stage, DateTime? CapturedAt,
    string? CapturedBy, string? CaptureDevice, string? Location, string? Caption);

public sealed record EvidenceUpdateRequest(string? Caption, string? Stage, DateTime? CapturedAt, string? CapturedBy, string? CaptureDevice, string? Location);

/// <param name="Ids">Finding ids or codes (at most 200).</param>
public sealed record BulkFindingUpdateRequest(List<string>? Ids, string? Status, string? Owner, string? AssignedTo, string? Priority, string? DueDate, string? ActionTargetDate);

public sealed record BulkVerifyRequest(List<string>? Ids, string? Result, string? VerifiedBy, DateTime? VerifiedAt, string? Remarks);

public sealed record BulkItemResult(string Id, bool Succeeded, string? Error, InspectionFindingResponse? Finding);

/// <summary>
/// What the Inspection Findings screens (Defects, Severity / Priority, Evidence, Corrective Action, Verification) need on top of
/// the finding CRUD: filtered lists, groupings, tiles, the severity matrix, picker values, evidence upload, the corrective action
/// workflow, verification and bulk actions.
/// </summary>
public static class InspectionFindingScreenEndpoints
{
    private const string Entity = "InspectionFinding";
    private const int MaxBulk = 200;
    private const int MaxFilesPerUpload = 10;
    private const long MaxUploadRequestBytes = FindingRules.MaxEvidenceBytes + 5L * 1024 * 1024;

    public static IEndpointRouteBuilder MapInspectionFindingScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/inspection-findings").WithTags("InspectionFindings");

        group.MapGet("/board", BoardAsync).WithName("GetInspectionFindingBoard");
        group.MapGet("/groups", GroupsAsync).WithName("GetInspectionFindingGroups");
        group.MapGet("/summary", SummaryAsync).WithName("GetInspectionFindingSummary");
        group.MapGet("/severity-matrix", SeverityMatrixAsync).WithName("GetInspectionFindingSeverityMatrix");
        group.MapGet("/form-options", FormOptionsAsync).WithName("GetInspectionFindingFormOptions");
        group.MapGet("/{id}/history", HistoryAsync).WithName("GetInspectionFindingHistory");

        group.MapGet("/{id}/evidence", EvidenceAsync).WithName("GetInspectionFindingEvidence");
        group.MapPost("/{id}/evidence", UploadEvidenceAsync).WithName("UploadInspectionFindingEvidence").DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxUploadRequestBytes), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxUploadRequestBytes });
        group.MapPost("/{id}/evidence/link", LinkEvidenceAsync).WithName("LinkInspectionFindingEvidence");
        group.MapPut("/{id}/evidence/{evidenceId}", UpdateEvidenceAsync).WithName("UpdateInspectionFindingEvidence");
        group.MapDelete("/{id}/evidence/{evidenceId}", DeleteEvidenceAsync).WithName("DeleteInspectionFindingEvidence");

        group.MapPost("/{id}/corrective-action", AddActionAsync).WithName("AddInspectionFindingCorrectiveAction");
        group.MapPut("/{id}/corrective-action", UpdateActionAsync).WithName("UpdateInspectionFindingCorrectiveAction");
        group.MapDelete("/{id}/corrective-action", DeleteActionAsync).WithName("DeleteInspectionFindingCorrectiveAction");
        group.MapPost("/{id}/corrective-action/status", ActionStatusAsync).WithName("UpdateInspectionFindingActionStatus");
        group.MapPost("/{id}/remarks", RemarkAsync).WithName("AddInspectionFindingRemark");

        group.MapPost("/{id}/verify", VerifyAsync).WithName("VerifyInspectionFinding");
        group.MapPost("/bulk-update", BulkUpdateAsync).WithName("BulkUpdateInspectionFindings");
        group.MapPost("/bulk-verify", BulkVerifyAsync).WithName("BulkVerifyInspectionFindings");

        return routes;
    }

    // ================================================================ shared

    private static IMongoCollection<InspectionFindingEntity> Findings(IMongoDatabase database) =>
        database.GetCollection<InspectionFindingEntity>(InspectionFindingRepository.CollectionName);

    private static async Task<List<InspectionFindingEntity>> LiveAsync(IMongoDatabase database, CancellationToken ct)
    {
        var findings = await Findings(database).Find(f => f.IsDeleted != true).Limit(20_000).ToListAsync(ct);
        await InspectionLinks.FillFromInspectionsAsync(database, findings, ct);
        return findings;
    }

    private static DateTime Today(TimeProvider clock) => clock.GetUtcNow().UtcDateTime.Date;

    private static string Stamp(DateTime at) => at.ToString("yyyy-MM-ddTHH:mm:ss");

    private static string UserName(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.UserName ?? string.Empty;

    private static bool Given(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Trim().Equals("All", StringComparison.OrdinalIgnoreCase)
                                          && !value.Trim().StartsWith("All ", StringComparison.OrdinalIgnoreCase);

    private static List<string> Values(string? value) =>
        (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static double Percent(int part, int whole) => whole == 0 ? 0 : Math.Round(part * 100.0 / whole, 1);

    private static string Severity(InspectionFindingEntity f) => FindingRules.Severity(f.Severity)?.Level ?? f.Severity;

    private static string Priority(InspectionFindingEntity f) =>
        string.IsNullOrWhiteSpace(f.Priority) ? FindingRules.Severity(f.Severity)?.DefaultPriority ?? string.Empty : f.Priority;

    private static async Task<(InspectionFindingEntity? Finding, IResult? Error)> LoadAsync(string id, IInspectionFindingRepository repository, CancellationToken ct)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid inspection finding id." }));
        }

        var finding = await repository.GetByIdAsync(id, ct);
        return finding is null || finding.IsDeleted ? (null, Results.NotFound()) : (finding, null);
    }

    private static async Task<IResult> SaveAsync(InspectionFindingEntity finding, string user, DateTime now, IInspectionFindingRepository repository,
        IEventLogger eventLogger, CancellationToken ct)
    {
        finding.UpdatedAt = now;
        finding.UpdatedBy = string.IsNullOrWhiteSpace(user) ? finding.UpdatedBy : user;
        if (!await repository.UpdateAsync(finding.Id!, finding, ct))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(Entity, finding.FindingCode, finding.Title, EventAction.Updated, ct);
        return Results.Ok(InspectionFindingResponse.FromEntity(finding));
    }

    private static void Log(InspectionFindingEntity finding, DateTime at, string by, string text) =>
        finding.Activity.Add(new FindingActivity { At = Stamp(at), By = by, Text = text });

    // ================================================================ lists

    /// <summary>
    /// Every findings list. Filters (comma-separated values allowed):
    /// status — Open, In Progress, Pending Verification, Closed (Resolved), Cancelled, Overdue;
    /// defectStatus — Open, In Progress, Resolved (the Defects screen's grouping);
    /// severity — Critical, Major, Minor, Trivial; priority; actionStatus — Open (Initiated), In Progress, Completed, Verified, None;
    /// verification — pending, closed, history; hasEvidence, hasAction; owner, assignedTo, inspectionCode, assetCode, location;
    /// search on code, title, asset, location, inspection, observation and action.
    /// </summary>
    private static async Task<IResult> BoardAsync(string? search, string? status, string? defectStatus, string? severity, string? priority,
        string? actionStatus, string? verification, bool? hasEvidence, bool? hasAction, string? owner, string? assignedTo, string? inspectionCode,
        string? assetCode, string? location, string? sort, int? page, int? pageSize, IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        IEnumerable<InspectionFindingEntity> rows = await LiveAsync(database, ct);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            bool Has(string? value) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
            rows = rows.Where(f => Has(f.FindingCode) || Has(f.Title) || Has(f.AssetCode) || Has(f.AssetName) || Has(f.Location) || Has(f.InspectionCode)
                                   || Has(f.InspectionTitle) || Has(f.Observation) || Has(f.CorrectiveAction) || Has(f.AssignedTo) || Has(f.Owner));
        }

        if (Given(status))
        {
            var wanted = Values(status);
            rows = rows.Where(f => wanted.Any(w => Same(w, "Overdue") ? FindingRules.IsOverdue(f, today)
                : FindingRules.Status(w) == FindingStatuses.Closed ? FindingStatuses.IsClosed(f.Status)
                : FindingRules.Status(w) == FindingRules.Status(f.Status) && !FindingStatuses.IsClosed(f.Status)));
        }

        if (Given(defectStatus))
        {
            var wanted = Values(defectStatus);
            rows = rows.Where(f => wanted.Any(w => Same(w, FindingRules.DefectStatus(f)) || Same(w, "Closed") && FindingRules.DefectStatus(f) == "Resolved"));
        }

        if (Given(severity))
        {
            var wanted = Values(severity).Select(v => FindingRules.Severity(v)?.Level ?? v).ToList();
            rows = rows.Where(f => wanted.Any(w => Same(w, Severity(f))));
        }

        if (Given(priority))
        {
            var wanted = Values(priority);
            rows = rows.Where(f => wanted.Any(w => Same(w, Priority(f))));
        }

        if (Given(actionStatus))
        {
            var wanted = Values(actionStatus).Select(v => Same(v, "Open") ? FindingActionStatuses.Initiated : v).ToList();
            rows = rows.Where(f => wanted.Any(w => Same(w, "None") ? string.IsNullOrWhiteSpace(f.CorrectiveAction) : Same(w, FindingRules.ActionStatus(f))));
        }

        rows = verification?.Trim().ToLowerInvariant() switch
        {
            "pending" => rows.Where(f => FindingRules.Status(f.Status) == FindingStatuses.PendingVerification && !FindingStatuses.IsClosed(f.Status)),
            "closed" or "verified" => rows.Where(f => FindingStatuses.IsClosed(f.Status)),
            "history" => rows.Where(f => f.Verifications.Count > 0),
            _ => rows
        };

        if (hasEvidence is { } withEvidence) rows = rows.Where(f => FindingRules.AllEvidence(f).Count > 0 == withEvidence);
        if (hasAction is { } withAction) rows = rows.Where(f => !string.IsNullOrWhiteSpace(f.CorrectiveAction) == withAction);
        if (Given(owner)) rows = rows.Where(f => Same(f.Owner, owner));
        if (Given(assignedTo)) rows = rows.Where(f => Same(f.AssignedTo, assignedTo));
        if (Given(inspectionCode)) rows = rows.Where(f => Same(f.InspectionCode, inspectionCode));
        if (Given(assetCode)) rows = rows.Where(f => Same(f.AssetCode, assetCode));
        if (Given(location)) rows = rows.Where(f => Same(f.Location, location));

        rows = sort?.Trim().ToLowerInvariant() switch
        {
            "due" => rows.OrderBy(f => InspectionResults.ParseDate(f.DueDate) ?? DateTime.MaxValue).ThenBy(f => f.FindingCode),
            "severity" => rows.OrderByDescending(f => FindingRules.Severity(f.Severity)?.Rank ?? 0).ThenBy(f => f.FindingCode),
            "newest" => rows.OrderByDescending(f => f.CreatedAt),
            _ => rows.OrderBy(f => f.FindingCode)
        };

        var list = rows.ToList();
        var number = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 10, 1, 200);
        var items = list.Skip((number - 1) * size).Take(size).Select(InspectionFindingResponse.FromEntity).ToList();
        return Results.Ok(new ScreenPage<InspectionFindingResponse>(items, list.Count, number, size));
    }

    /// <summary>The Defects screen's By Inspection / By Asset / By Location tabs (by = inspection, asset or location).</summary>
    private static async Task<IResult> GroupsAsync(string? by, string? search, IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        var findings = await LiveAsync(database, ct);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            findings = findings.Where(f => $"{f.FindingCode} {f.Title} {f.AssetCode} {f.AssetName} {f.Location} {f.InspectionCode}"
                .Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        Func<InspectionFindingEntity, (string Key, string Label)> keyOf = by?.Trim().ToLowerInvariant() switch
        {
            "asset" => f => (f.AssetCode, string.IsNullOrWhiteSpace(f.AssetName) ? f.AssetCode : $"{f.AssetName} – {f.AssetCode}"),
            "location" => f => (f.Location, f.Location),
            "inspection" or null or "" => f => (f.InspectionCode, string.IsNullOrWhiteSpace(f.InspectionTitle) ? f.InspectionCode : $"{f.InspectionCode} ({f.InspectionTitle})"),
            _ => null!
        };
        if (keyOf is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["By"] = ["Group by inspection, asset or location"] });
        }

        var groups = findings
            .GroupBy(f => string.IsNullOrWhiteSpace(keyOf(f).Key) ? string.Empty : keyOf(f).Key.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new FindingGroup(
                g.Key.Length == 0 ? "(none)" : g.Key,
                g.Key.Length == 0 ? "Not linked" : keyOf(g.First()).Label,
                g.Count(),
                g.Count(FindingRules.IsOpen),
                g.Count(f => FindingRules.IsOverdue(f, today)),
                g.Count(f => Severity(f) == "Critical"),
                g.Count(f => Severity(f) == "Major"),
                g.OrderBy(f => f.FindingCode).Select(f => new FindingGroupItem(f.Id!, f.FindingCode, f.Title, Severity(f), Priority(f),
                    FindingRules.DisplayStatus(f, today), f.DueDate)).ToList()))
            .OrderByDescending(g => g.Open).ThenBy(g => g.Label)
            .ToList();
        return Results.Ok(groups);
    }

    /// <summary>Tiles of all five findings screens.</summary>
    private static async Task<IResult> SummaryAsync(IMongoDatabase database, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        var findings = await LiveAsync(database, ct);
        var total = findings.Count;

        var defects = new DefectTiles(
            total,
            findings.Count(f => FindingRules.DefectStatus(f) == FindingStatuses.Open),
            findings.Count(f => FindingRules.DefectStatus(f) == FindingStatuses.InProgress),
            findings.Count(f => FindingRules.Status(f.Status) == FindingStatuses.PendingVerification && !FindingStatuses.IsClosed(f.Status)),
            findings.Count(f => FindingStatuses.IsClosed(f.Status)),
            findings.Count(f => FindingRules.IsOverdue(f, today)));

        var evidence = findings.Select(FindingRules.AllEvidence).ToList();
        var files = evidence.SelectMany(e => e).ToList();
        var sized = files.Where(e => e.SizeBytes > 0).ToList();
        var withEvidence = evidence.Count(e => e.Count > 0);

        var actions = findings.Where(f => !string.IsNullOrWhiteSpace(f.CorrectiveAction)).Select(f => (Finding: f, Status: FindingRules.ActionStatus(f))).ToList();
        var done = actions.Where(a => a.Status is FindingActionStatuses.Completed or FindingActionStatuses.Verified).ToList();
        var closureDays = done.Where(a => a.Finding.ActionCompletedAt is not null && (a.Finding.ActionCreatedAt ?? a.Finding.CreatedAt) is not null)
            .Select(a => (a.Finding.ActionCompletedAt!.Value - (a.Finding.ActionCreatedAt ?? a.Finding.CreatedAt)!.Value).TotalDays).ToList();
        var onTime = done.Count(a => a.Finding.ActionCompletedAt is { } completed
                                     && InspectionResults.ParseDate(a.Finding.ActionTargetDate ?? a.Finding.DueDate) is { } target
                                     && completed.Date <= target.Date);

        var verifiedClosed = findings.Count(f => FindingStatuses.IsClosed(f.Status));
        var verificationDays = findings
            .Select(f => (Completed: f.ActionCompletedAt, Verified: f.Verifications.Where(v => v.Result == FindingVerificationResults.Verified).Select(v => (DateTime?)v.VerifiedAt).LastOrDefault()))
            .Where(x => x.Completed is not null && x.Verified is not null)
            .Select(x => (x.Verified!.Value - x.Completed!.Value).TotalDays).ToList();

        return Results.Ok(new FindingSummary(
            defects,
            BySeverity(findings),
            FindingRules.Priorities.OrderByDescending(p => p.Rank)
                .Select(p => new LevelCount(p.Priority, findings.Count(f => Same(Priority(f), p.Priority)), Percent(findings.Count(f => Same(Priority(f), p.Priority)), total))).ToList(),
            new EvidenceTiles(total, withEvidence, Percent(withEvidence, total), files.Count(e => e.MediaType == FindingEvidenceTypes.Photo),
                files.Count(e => e.MediaType == FindingEvidenceTypes.Video), sized.Count == 0 ? 0 : (long)sized.Average(e => e.SizeBytes), sized.Sum(e => e.SizeBytes)),
            new CorrectiveActionTiles(total, actions.Count,
                actions.Count(a => a.Status == FindingActionStatuses.Initiated),
                actions.Count(a => a.Status == FindingActionStatuses.InProgress),
                done.Count,
                closureDays.Count == 0 ? null : Math.Round(closureDays.Average(), 1),
                Percent(onTime, done.Count)),
            new VerificationTiles(total, done.Count + findings.Count(f => string.IsNullOrWhiteSpace(f.CorrectiveAction) && FindingRules.Status(f.Status) == FindingStatuses.PendingVerification),
                defects.PendingVerification, verifiedClosed, Percent(verifiedClosed, Math.Max(done.Count, verifiedClosed)),
                verificationDays.Count == 0 ? null : Math.Round(verificationDays.Average(), 1))));
    }

    private static List<LevelCount> BySeverity(List<InspectionFindingEntity> findings) =>
        FindingRules.Severities.OrderByDescending(s => s.Rank)
            .Select(s => new LevelCount(s.Level, findings.Count(f => Severity(f) == s.Level), Percent(findings.Count(f => Severity(f) == s.Level), findings.Count)))
            .ToList();

    /// <summary>The Severity Matrix and Priority Rules tabs: levels, rules (default priority, due in days), counts, severity × priority grid.</summary>
    private static async Task<IResult> SeverityMatrixAsync(IMongoDatabase database, CancellationToken ct)
    {
        var findings = await LiveAsync(database, ct);
        var cells = FindingRules.Severities.OrderByDescending(s => s.Rank)
            .SelectMany(s => FindingRules.Priorities.OrderByDescending(p => p.Rank)
                .Select(p => new MatrixCell(s.Level, p.Priority, findings.Count(f => Severity(f) == s.Level && Same(Priority(f), p.Priority)))))
            .ToList();
        return Results.Ok(new SeverityMatrix(FindingRules.Severities, FindingRules.Priorities, BySeverity(findings), cells));
    }

    private static async Task<IResult> FormOptionsAsync(IMongoDatabase database, CancellationToken ct)
    {
        var findings = await LiveAsync(database, ct);
        var inspections = await database.GetCollection<InspectionEntity>(InspectionRepository.CollectionName)
            .Find(i => i.IsDeleted != true).SortByDescending(i => i.InspectionCode).Limit(2000).ToListAsync(ct);
        var planInspectors = await database.GetCollection<InspectionPlanEntity>(InspectionPlanRepository.CollectionName)
            .Find(p => p.IsDeleted != true).Project(p => p.InspectorName).ToListAsync(ct);

        static List<string> Names(IEnumerable<string?> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v) && !v.Equals("Unassigned", StringComparison.OrdinalIgnoreCase)).Select(v => v!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList();

        var people = Names(findings.Select(f => f.Owner).Concat(findings.Select(f => f.AssignedTo)).Concat(inspections.Select(i => i.AssignedTo)).Concat(planInspectors));
        return Results.Ok(new FindingFormOptions(
            inspections.Select(i => new InspectionLinkOption(i.InspectionCode, i.Title, i.AssetCode, i.AssetName, i.Location)).ToList(),
            FindingRules.Severities,
            FindingRules.Priorities,
            people,
            people,
            FindingRules.ActionTypes,
            findings.Where(f => FindingRules.IsOpen(f) && string.IsNullOrWhiteSpace(f.CorrectiveAction)).OrderBy(f => f.FindingCode)
                .Select(f => new FindingOption(f.Id!, f.FindingCode, f.Title, Severity(f), f.AssetCode, f.AssetName, f.InspectionCode)).ToList(),
            [
                new ScreenOption(FindingVerificationResults.Verified, FindingRules.VerificationLabel(FindingVerificationResults.Verified)),
                new ScreenOption(FindingVerificationResults.NotVerified, FindingRules.VerificationLabel(FindingVerificationResults.NotVerified)),
                new ScreenOption(FindingVerificationResults.Partial, FindingRules.VerificationLabel(FindingVerificationResults.Partial))
            ],
            [.. FindingStatuses.All, "Overdue"],
            FindingRules.CaptureDevices,
            [.. FindingRules.PhotoExtensions, .. FindingRules.VideoExtensions],
            FindingRules.MaxEvidenceBytes));
    }

    /// <summary>Activity, action remarks and verifications, newest first.</summary>
    private static async Task<IResult> HistoryAsync(string id, IInspectionFindingRepository repository, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;

        var entries = finding.Activity.Select(a => new FindingHistoryEntry(a.At, a.By, "Activity", a.Text))
            .Concat(finding.ActionRemarks.Select(r => new FindingHistoryEntry(r.At, r.By, "Remark", r.Text)))
            .Concat(finding.Verifications.Select(v => new FindingHistoryEntry(Stamp(v.VerifiedAt), v.VerifiedBy, "Verification",
                string.IsNullOrWhiteSpace(v.Remarks) ? FindingRules.VerificationLabel(v.Result) : $"{FindingRules.VerificationLabel(v.Result)}: {v.Remarks}")))
            .OrderByDescending(e => InspectionResults.ParseDate(e.At) ?? DateTime.MinValue)
            .ToList();
        return Results.Ok(entries);
    }

    // ================================================================ evidence

    private static async Task<IResult> EvidenceAsync(string id, IInspectionFindingRepository repository, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        return finding is null ? error! : Results.Ok(FindingRules.AllEvidence(finding));
    }

    /// <summary>
    /// Multipart upload: one or more "files" (JPG, PNG, WEBP, MP4, MOV; at most 100 MB each, 10 per request) plus optional form fields
    /// stage (Finding / Verification), capturedAt, capturedBy, captureDevice, location, caption. Files are stored by the Media service.
    /// </summary>
    private static async Task<IResult> UploadEvidenceAsync(string id, HttpRequest request, IInspectionFindingRepository repository, IMediaUploadClient media,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        if (!request.HasFormContentType)
        {
            return Results.BadRequest(new { message = "Send the files as multipart/form-data (field \"files\")." });
        }

        var form = await request.ReadFormAsync(ct);
        var files = form.Files;
        var errors = new Dictionary<string, string[]>();
        if (files.Count == 0) errors["Files"] = ["Choose at least one file"];
        if (files.Count > MaxFilesPerUpload) errors["Files"] = [$"At most {MaxFilesPerUpload} files at a time"];
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!FindingRules.PhotoExtensions.Contains(extension) && !FindingRules.VideoExtensions.Contains(extension))
                errors[file.FileName] = ["Only JPG, PNG, WEBP, MP4 and MOV files are allowed"];
            else if (file.Length == 0) errors[file.FileName] = ["The file is empty"];
            else if (file.Length > FindingRules.MaxEvidenceBytes) errors[file.FileName] = ["Files are at most 100 MB"];
        }

        var capturedAt = DateTime.TryParse(form["capturedAt"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : (DateTime?)null;
        if (!string.IsNullOrWhiteSpace(form["capturedAt"]) && capturedAt is null) errors["CapturedAt"] = ["Captured on is a date and time"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var added = new List<FindingEvidence>();
        foreach (var file in files)
        {
            var stored = await media.UploadAsync(file, "inspection-findings", ct);
            if (stored.Url is null)
            {
                // Files stored before the failure stay attached; say which one failed.
                if (added.Count > 0) await SaveAsync(finding, user, now, repository, eventLogger, ct);
                return Results.Problem(stored.Error, statusCode: StatusCodes.Status502BadGateway, title: "Evidence upload failed");
            }

            var item = NewEvidence(finding, stored.Url, file.FileName, file.ContentType, file.Length, form["stage"], capturedAt, form["capturedBy"],
                form["captureDevice"], form["location"], form["caption"], user, now);
            finding.EvidenceItems.Add(item);
            added.Add(item);
        }

        Log(finding, now, user, $"{added.Count} evidence file(s) added: {string.Join(", ", added.Select(a => a.FileName))}.");
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    /// <summary>Attaches a file that is already stored (e.g. uploaded straight to the Media service by the app) by its URL.</summary>
    private static async Task<IResult> LinkEvidenceAsync(string id, EvidenceLinkRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Url)) errors["Url"] = ["Url is required"];
        var fileName = string.IsNullOrWhiteSpace(request.FileName) ? Path.GetFileName(request.Url ?? string.Empty) : request.FileName.Trim();
        if (request.SizeBytes is < 0 or > FindingRules.MaxEvidenceBytes) errors["SizeBytes"] = ["Files are at most 100 MB"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var item = NewEvidence(finding, request.Url!.Trim(), fileName, request.ContentType, request.SizeBytes ?? 0, request.Stage, request.CapturedAt,
            request.CapturedBy, request.CaptureDevice, request.Location, request.Caption, user, now);
        finding.EvidenceItems.Add(item);
        Log(finding, now, user, $"Evidence added: {item.FileName}.");
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    private static FindingEvidence NewEvidence(InspectionFindingEntity finding, string url, string fileName, string? contentType, long size, string? stage,
        DateTime? capturedAt, string? capturedBy, string? device, string? location, string? caption, string user, DateTime now) => new()
    {
        EvidenceId = Guid.NewGuid().ToString("N"),
        FileName = fileName,
        Url = url,
        ContentType = contentType ?? string.Empty,
        MediaType = FindingRules.MediaType(fileName, contentType),
        SizeBytes = size,
        Stage = Same(stage, FindingEvidenceTypes.VerificationStage) || Same(stage, "After Action") ? FindingEvidenceTypes.VerificationStage : FindingEvidenceTypes.FindingStage,
        CapturedAt = capturedAt ?? now,
        CapturedBy = string.IsNullOrWhiteSpace(capturedBy) ? user : capturedBy.Trim(),
        CaptureDevice = string.IsNullOrWhiteSpace(device) ? "Web" : device.Trim(),
        Location = !string.IsNullOrWhiteSpace(location) ? location.Trim() : !string.IsNullOrWhiteSpace(finding.Location) ? finding.Location : finding.AssetName,
        Caption = caption?.Trim() ?? string.Empty,
        UploadedAt = now,
        UploadedBy = user
    };

    private static async Task<IResult> UpdateEvidenceAsync(string id, string evidenceId, EvidenceUpdateRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        var item = finding.EvidenceItems.FirstOrDefault(e => e.EvidenceId == evidenceId);
        if (item is null)
        {
            return Results.NotFound(new { message = "No such evidence on this finding (older file-name-only evidence can only be removed)." });
        }

        item.Caption = request.Caption ?? item.Caption;
        item.CapturedAt = request.CapturedAt ?? item.CapturedAt;
        item.CapturedBy = request.CapturedBy ?? item.CapturedBy;
        item.CaptureDevice = request.CaptureDevice ?? item.CaptureDevice;
        item.Location = request.Location ?? item.Location;
        if (request.Stage is not null)
            item.Stage = Same(request.Stage, FindingEvidenceTypes.VerificationStage) ? FindingEvidenceTypes.VerificationStage : FindingEvidenceTypes.FindingStage;
        var now = clock.GetUtcNow().UtcDateTime;
        return await SaveAsync(finding, UserName(currentUser), now, repository, eventLogger, ct);
    }

    /// <summary>Detaches the evidence from the finding (the Media service keeps the stored file; it has no delete).</summary>
    private static async Task<IResult> DeleteEvidenceAsync(string id, string evidenceId, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        var removed = finding.EvidenceItems.RemoveAll(e => e.EvidenceId == evidenceId) + finding.Evidence.RemoveAll(name => name == evidenceId);
        if (removed == 0) return Results.NotFound();

        foreach (var verification in finding.Verifications) verification.EvidenceIds.Remove(evidenceId);
        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        Log(finding, now, user, "Evidence removed.");
        await SaveAsync(finding, user, now, repository, eventLogger, ct);
        return Results.NoContent();
    }

    // ================================================================ corrective action

    private static Dictionary<string, string[]> ValidateAction(CorrectiveActionRequest request, bool create)
    {
        var errors = new Dictionary<string, string[]>();
        if (create && string.IsNullOrWhiteSpace(request.Description)) errors["Description"] = ["Action description is required"];
        if (request.Description?.Length > 4000) errors["Description"] = ["Action description is at most 4000 characters"];
        if (!string.IsNullOrWhiteSpace(request.TargetDate) && InspectionResults.ParseDate(request.TargetDate) is null) errors["TargetDate"] = ["Target date is a date (yyyy-MM-dd)"];
        if (!string.IsNullOrWhiteSpace(request.Priority) && FindingRules.Priority(request.Priority) is null)
            errors["Priority"] = [$"Priority is one of {string.Join(", ", FindingRules.Priorities.Select(p => p.Priority))}"];
        return errors;
    }

    private static void ApplyAction(InspectionFindingEntity finding, CorrectiveActionRequest request)
    {
        finding.CorrectiveAction = request.Description?.Trim() ?? finding.CorrectiveAction;
        if (request.AssignedTo is not null) finding.AssignedTo = Same(request.AssignedTo, "Unassigned") ? string.Empty : request.AssignedTo.Trim();
        finding.ActionType = FindingRules.ActionType(request.ActionType) ?? finding.ActionType;
        finding.ActionTargetDate = request.TargetDate ?? finding.ActionTargetDate;
        finding.ActionPriority = FindingRules.Priority(request.Priority) ?? finding.ActionPriority;
        finding.WorkOrder = request.WorkOrder ?? finding.WorkOrder;
    }

    /// <summary>Add Corrective Action: a finding gets one action; closed findings can't get one.</summary>
    private static async Task<IResult> AddActionAsync(string id, CorrectiveActionRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        var errors = ValidateAction(request, create: true);
        if (errors.Count > 0) return Results.ValidationProblem(errors);
        if (!string.IsNullOrWhiteSpace(finding.CorrectiveAction))
            return Results.Conflict(new { message = $"{finding.FindingCode} already has a corrective action; edit it instead." });
        if (!FindingRules.IsOpen(finding))
            return Results.Conflict(new { message = $"{finding.FindingCode} is {finding.Status}; reopen it before adding an action." });

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        ApplyAction(finding, request);
        finding.ActionStatus = FindingActionStatuses.Initiated;
        finding.ActionCreatedAt = now;
        finding.ActionStartedAt = finding.ActionCompletedAt = null;
        if (string.IsNullOrWhiteSpace(finding.ActionPriority)) finding.ActionPriority = Priority(finding);
        if (string.IsNullOrWhiteSpace(finding.ActionTargetDate)) finding.ActionTargetDate = finding.DueDate;
        Log(finding, now, user, $"Corrective action added{(string.IsNullOrWhiteSpace(finding.AssignedTo) ? "" : $" and assigned to {finding.AssignedTo}")}.");
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    private static async Task<IResult> UpdateActionAsync(string id, CorrectiveActionRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction)) return Results.NotFound(new { message = "This finding has no corrective action yet." });
        var errors = ValidateAction(request, create: false);
        if (request.Description is not null && string.IsNullOrWhiteSpace(request.Description)) errors["Description"] = ["Action description can't be empty"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var before = finding.AssignedTo;
        ApplyAction(finding, request);
        if (string.IsNullOrWhiteSpace(finding.ActionStatus)) finding.ActionStatus = FindingRules.ActionStatus(finding);
        Log(finding, now, user, before != finding.AssignedTo ? $"Corrective action updated; assigned to {(finding.AssignedTo.Length == 0 ? "nobody" : finding.AssignedTo)}." : "Corrective action updated.");
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    /// <summary>Removes an action that isn't completed yet.</summary>
    private static async Task<IResult> DeleteActionAsync(string id, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction)) return Results.NotFound();
        if (FindingRules.ActionStatus(finding) == FindingActionStatuses.Verified)
            return Results.Conflict(new { message = "A verified action can't be removed; it is the record of how the finding was closed." });
        if (FindingRules.ActionStatus(finding) == FindingActionStatuses.Completed)
            return Results.Conflict(new { message = "A completed action can't be removed; verify it, or set it back to Open first." });

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        finding.CorrectiveAction = finding.ActionType = finding.ActionPriority = finding.ActionStatus = string.Empty;
        finding.ActionTargetDate = null;
        finding.ActionCreatedAt = finding.ActionStartedAt = finding.ActionCompletedAt = null;
        if (FindingRules.Status(finding.Status) == FindingStatuses.InProgress) finding.Status = FindingStatuses.Open;
        Log(finding, now, user, "Corrective action removed.");
        await SaveAsync(finding, user, now, repository, eventLogger, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Update Status: In Progress (work started; finding In Progress) or Completed (finding goes to Pending Verification);
    /// Open puts the action back to Initiated. Verified is set by verification only.
    /// </summary>
    private static async Task<IResult> ActionStatusAsync(string id, ActionStatusRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        if (string.IsNullOrWhiteSpace(finding.CorrectiveAction)) return Results.Conflict(new { message = "Add a corrective action first." });
        if (!FindingRules.IsOpen(finding)) return Results.Conflict(new { message = $"{finding.FindingCode} is closed." });

        var target = request.Status?.Trim() switch
        {
            var s when Same(s, "In Progress") || Same(s, "InProgress") || Same(s, "Started") => FindingActionStatuses.InProgress,
            var s when Same(s, "Completed") || Same(s, "Complete") || Same(s, "Done") => FindingActionStatuses.Completed,
            var s when Same(s, "Open") || Same(s, "Initiated") => FindingActionStatuses.Initiated,
            _ => null
        };
        if (target is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status is Open, In Progress or Completed (verification closes it)"] });

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var current = FindingRules.ActionStatus(finding);
        if (current == target) return Results.Conflict(new { message = $"The action is already {FindingRules.ActionStatusLabel(target)}." });

        finding.ActionStatus = target;
        finding.ActionCreatedAt ??= finding.CreatedAt ?? now;
        switch (target)
        {
            case FindingActionStatuses.InProgress:
                finding.ActionStartedAt ??= now;
                finding.ActionCompletedAt = null;
                finding.Status = FindingStatuses.InProgress;
                break;
            case FindingActionStatuses.Completed:
                finding.ActionStartedAt ??= now;
                finding.ActionCompletedAt = now;
                finding.Status = FindingStatuses.PendingVerification;
                break;
            default:
                finding.ActionStartedAt = finding.ActionCompletedAt = null;
                finding.Status = FindingStatuses.Open;
                break;
        }

        if (!string.IsNullOrWhiteSpace(request.Remarks)) finding.ActionRemarks.Add(new FindingActivity { At = Stamp(now), By = user, Text = request.Remarks.Trim() });
        Log(finding, now, user, $"Corrective action {FindingRules.ActionStatusLabel(target).ToLowerInvariant()}.");
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    private static async Task<IResult> RemarkAsync(string id, RemarkRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 2000)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Text"] = ["Write a remark of at most 2000 characters"] });

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        finding.ActionRemarks.Add(new FindingActivity { At = Stamp(now), By = user, Text = request.Text.Trim() });
        return await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    // ================================================================ verification

    /// <summary>
    /// Verification of a completed action (finding Pending Verification): Verified closes the finding; Not Verified reopens it
    /// (action back to Open); Partially Verified sends it back to In Progress for more action.
    /// </summary>
    private static async Task<IResult> VerifyAsync(string id, VerifyFindingRequest request, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var (finding, error) = await LoadAsync(id, repository, ct);
        if (finding is null) return error!;
        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var (result, problem) = Verify(finding, request.Result, request.VerifiedBy, request.VerifiedAt, request.Remarks, request.EvidenceIds, user, now);
        return result is null ? problem! : await SaveAsync(finding, user, now, repository, eventLogger, ct);
    }

    private static (string? Result, IResult? Problem) Verify(InspectionFindingEntity finding, string? resultText, string? verifiedBy, DateTime? verifiedAt,
        string? remarks, List<string>? evidenceIds, string user, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();
        var result = FindingRules.VerificationResult(resultText);
        if (result is null) errors["Result"] = ["Choose Verified – Close Finding, Not Verified – Reopen or Partially Verified – More Action"];
        if (string.IsNullOrWhiteSpace(verifiedBy)) errors["VerifiedBy"] = ["Verified by is required"];
        if (verifiedAt is null) errors["VerifiedAt"] = ["Verification date & time is required"];
        else if (verifiedAt.Value.ToUniversalTime() > now.AddMinutes(5)) errors["VerifiedAt"] = ["Verification can't be in the future"];
        if (remarks?.Length > 4000) errors["Remarks"] = ["Remarks are at most 4000 characters"];
        var known = FindingRules.AllEvidence(finding).Select(e => e.EvidenceId).ToHashSet();
        var unknown = (evidenceIds ?? []).Where(e => !known.Contains(e)).ToList();
        if (unknown.Count > 0) errors["EvidenceIds"] = [$"Not evidence of this finding: {string.Join(", ", unknown)} (upload it first)"];
        if (errors.Count > 0) return (null, Results.ValidationProblem(errors));

        var actionStatus = FindingRules.ActionStatus(finding);
        if (!FindingRules.IsOpen(finding)) return (null, Results.Conflict(new { message = $"{finding.FindingCode} is already closed." }));
        if (actionStatus != FindingActionStatuses.Completed && FindingRules.Status(finding.Status) != FindingStatuses.PendingVerification)
            return (null, Results.Conflict(new { message = $"{finding.FindingCode} isn't pending verification: complete its corrective action first." }));

        var at = verifiedAt!.Value.ToUniversalTime();
        finding.Verifications.Add(new FindingVerification
        {
            Result = result!,
            VerifiedBy = verifiedBy!.Trim(),
            VerifiedAt = at,
            Remarks = remarks?.Trim() ?? string.Empty,
            EvidenceIds = evidenceIds ?? [],
            RecordedAt = now,
            RecordedBy = user
        });
        foreach (var item in finding.EvidenceItems.Where(e => evidenceIds?.Contains(e.EvidenceId) == true)) item.Stage = FindingEvidenceTypes.VerificationStage;

        switch (result)
        {
            case FindingVerificationResults.Verified:
                finding.ActionStatus = string.IsNullOrWhiteSpace(finding.CorrectiveAction) ? finding.ActionStatus : FindingActionStatuses.Verified;
                finding.Status = FindingStatuses.Closed;
                finding.ClosedAt = at;
                break;
            case FindingVerificationResults.NotVerified:
                finding.ActionStatus = string.IsNullOrWhiteSpace(finding.CorrectiveAction) ? finding.ActionStatus : FindingActionStatuses.Initiated;
                finding.ActionStartedAt = finding.ActionCompletedAt = null;
                finding.Status = FindingStatuses.Open;
                break;
            default:
                finding.ActionStatus = string.IsNullOrWhiteSpace(finding.CorrectiveAction) ? finding.ActionStatus : FindingActionStatuses.InProgress;
                finding.ActionCompletedAt = null;
                finding.Status = FindingStatuses.InProgress;
                break;
        }

        Log(finding, now, user, $"{FindingRules.VerificationLabel(result!)} by {verifiedBy!.Trim()}.");
        return (result, null);
    }

    // ================================================================ bulk

    private static async Task<List<(string Key, InspectionFindingEntity? Finding)>> ResolveIdsAsync(List<string> ids, IMongoDatabase database, CancellationToken ct)
    {
        var keys = ids.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct().ToList();
        var objectIds = keys.Where(MongoObjectId.IsValid).ToList();
        var f = Builders<InspectionFindingEntity>.Filter;
        var found = await Findings(database)
            .Find(f.Ne(x => x.IsDeleted, true) & (f.In(x => x.Id, objectIds) | f.In(x => x.FindingCode, keys)))
            .ToListAsync(ct);
        return keys.Select(k => (k, found.FirstOrDefault(x => x.Id == k || x.FindingCode == k))).ToList();
    }

    /// <summary>Bulk Update: status, owner, assignee, priority, due date and action target date on many findings at once.</summary>
    private static async Task<IResult> BulkUpdateAsync(BulkFindingUpdateRequest request, IMongoDatabase database, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Ids is not { Count: > 0 }) errors["Ids"] = ["Choose at least one finding"];
        else if (request.Ids.Count > MaxBulk) errors["Ids"] = [$"At most {MaxBulk} findings at a time"];
        if (request is { Status: null, Owner: null, AssignedTo: null, Priority: null, DueDate: null, ActionTargetDate: null }) errors["Changes"] = ["Nothing to change"];
        if (request.Status is { } status && !FindingStatuses.All.Contains(FindingRules.Status(status)))
            errors["Status"] = [$"Status is one of {string.Join(", ", FindingStatuses.All)}"];
        if (request.Priority is { } priority && FindingRules.Priority(priority) is null) errors["Priority"] = ["Unknown priority"];
        if (request.DueDate is { Length: > 0 } due && InspectionResults.ParseDate(due) is null) errors["DueDate"] = ["Due date is a date (yyyy-MM-dd)"];
        if (request.ActionTargetDate is { Length: > 0 } target && InspectionResults.ParseDate(target) is null) errors["ActionTargetDate"] = ["Target date is a date (yyyy-MM-dd)"];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var results = new List<BulkItemResult>();
        foreach (var (key, finding) in await ResolveIdsAsync(request.Ids!, database, ct))
        {
            if (finding is null)
            {
                results.Add(new BulkItemResult(key, false, "Not found", null));
                continue;
            }

            if (request.Status is { } newStatus)
            {
                var canonical = FindingRules.Status(newStatus);
                if (canonical == FindingStatuses.Closed && FindingRules.IsOpen(finding))
                {
                    results.Add(new BulkItemResult(key, false, "Close findings through verification", null));
                    continue;
                }

                finding.Status = canonical;
            }

            finding.Owner = request.Owner ?? finding.Owner;
            if (request.AssignedTo is not null) finding.AssignedTo = Same(request.AssignedTo, "Unassigned") ? string.Empty : request.AssignedTo.Trim();
            finding.Priority = FindingRules.Priority(request.Priority) ?? finding.Priority;
            finding.DueDate = request.DueDate ?? finding.DueDate;
            finding.ActionTargetDate = request.ActionTargetDate ?? finding.ActionTargetDate;
            Log(finding, now, user, "Updated in bulk.");
            var saved = await SaveAsync(finding, user, now, repository, eventLogger, ct);
            results.Add(saved is IStatusCodeHttpResult { StatusCode: 200 }
                ? new BulkItemResult(key, true, null, InspectionFindingResponse.FromEntity(finding))
                : new BulkItemResult(key, false, "Not saved", null));
        }

        return Results.Ok(results);
    }

    /// <summary>Bulk Verify: the same verification on many pending findings; each is checked on its own.</summary>
    private static async Task<IResult> BulkVerifyAsync(BulkVerifyRequest request, IMongoDatabase database, IInspectionFindingRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, TimeProvider clock, CancellationToken ct)
    {
        if (request.Ids is not { Count: > 0 } || request.Ids.Count > MaxBulk)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = [$"Choose 1 to {MaxBulk} findings"] });

        var now = clock.GetUtcNow().UtcDateTime;
        var user = UserName(currentUser);
        var results = new List<BulkItemResult>();
        foreach (var (key, finding) in await ResolveIdsAsync(request.Ids, database, ct))
        {
            if (finding is null)
            {
                results.Add(new BulkItemResult(key, false, "Not found", null));
                continue;
            }

            var (result, problem) = Verify(finding, request.Result, request.VerifiedBy, request.VerifiedAt, request.Remarks, null, user, now);
            if (result is null)
            {
                // Field errors are the same for every finding: report them once.
                if (problem is ProblemHttpResult) return problem;
                results.Add(new BulkItemResult(key, false, Message(problem), null));
                continue;
            }

            await SaveAsync(finding, user, now, repository, eventLogger, ct);
            results.Add(new BulkItemResult(key, true, null, InspectionFindingResponse.FromEntity(finding)));
        }

        return Results.Ok(results);
    }

    private static string Message(IResult? result) =>
        result is IValueHttpResult { Value: { } value } ? value.GetType().GetProperty("message")?.GetValue(value)?.ToString() ?? "Not verified" : "Not verified";
}
