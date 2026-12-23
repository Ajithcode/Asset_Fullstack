using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Closure;

/// <summary>
/// The Resolution &amp; Verification form. The resolution summary is required; the three verification fields are given
/// together (then the record is Resolved and waits for approval), or all left empty.
/// </summary>
/// <param name="VerifiedBy">An active user.</param>
public sealed record SaveIssueClosureRequest(
    string? ResolutionSummary, string? VerificationMethod = null, string? VerifiedBy = null, DateTime? VerificationDate = null, string? ClosureRemarks = null);

/// <param name="Role">What the caller signs off as (Asset Owner …); none = every sign-off still open.</param>
public sealed record IssueClosureDecisionRequest(string? Comment, string? Role = null);

public sealed record IssueSignOffState(string Role, string State, string? By, DateTime? At);

/// <param name="CapaStatus">None, Open, In Progress or Completed (all done).</param>
/// <param name="ResolutionStatus">Not Started, Under Validation or Resolved.</param>
/// <param name="ClosureStep">Resolution, Verify, Approve, Close or Closed: the next step.</param>
public sealed record IssueClosureRow(
    IssueRecordSummary Record, string CapaStatus, string ResolutionStatus, string? ApprovalStatus, string ClosureStep);

public sealed record IssueClosureStepState(string Step, string State);

/// <param name="TotalClosureTime">From opening to closing (or until now), e.g. "3 h 47 min".</param>
public sealed record IssueClosureFigures(DateTime? OpenedOn, DateTime? ClosedOn, string TotalClosureTime, string? SlaStatus, DateTime? DueAt);

/// <param name="Blockers">Why it can't be closed yet (empty = it can).</param>
public sealed record IssueClosureResponse(
    IssueRecordSummary Record, IssueClosure? Closure, IReadOnlyList<IssueClosureStepState> Workflow, IssueClosureFigures Summary,
    IReadOnlyList<IssueCapaSummary> Capas, IReadOnlyList<string> Blockers, IReadOnlyList<IssueHistoryEntry> History, DateTime? ClosedAt, string? ClosedBy,
    IReadOnlyList<IssueSignOffState> SignOffs);

public sealed record IssueClosureCards(int ToClose, int AwaitingVerification, int AwaitingApproval, int ReadyToClose, int Closed, int ClosedWithinSla);

/// <summary>
/// Closure: Resolution → Verify (field / test evidence) → Approve (owner / manager) → Close (updates the record).
/// Closing needs the verification, the approval (IssueExceptionEngine:RequireClosureApproval), every CAPA done
/// (RequireCapasDone), no open investigation and a completed RCA when there is one.
/// </summary>
public static class IssueClosureEndpoints
{
    private const string EntityName = IssueRecordEndpoints.EntityName;

    public const string CapaNone = "None";

    public static RouteGroupBuilder MapIssueClosureEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/issue-exception-engine/closures").WithTags("Issue & Exception Engine · Closure");
        group.MapGet("", SearchAsync).WithName("GetIssueClosures");
        group.MapGet("/summary", CardsAsync).WithName("GetIssueClosureSummary");
        group.MapGet("/options", (IssueExceptionEngineSettings settings) => Results.Ok(new
        {
            settings.VerificationMethods, Steps = IssueClosureSteps.All, Views = new[] { "To Close", "Closed", "All" }, settings.RequireClosureApproval,
            settings.RequireCapasDone, ApprovalRoles = settings.SignOffRoles
        })).WithName("GetIssueClosureOptions");
        group.MapGet("/{recordId}", GetAsync).WithName("GetIssueClosure");
        group.MapPut("/{recordId}", SaveAsync).WithName("SaveIssueClosure");
        group.MapDelete("/{recordId}", ClearAsync).WithName("ClearIssueClosure");
        group.MapPost("/{recordId}/approve", (string recordId, IssueClosureDecisionRequest? request, HttpContext context, IssueRecordRepository records,
                IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssueExceptionEngineSettings settings,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            DecideAsync(recordId, true, request, context, records, investigations, rootCauses, capas, settings, currentUser, access, eventLogger, cancellationToken))
            .WithName("ApproveIssueClosure");
        group.MapPost("/{recordId}/reject", (string recordId, IssueClosureDecisionRequest? request, HttpContext context, IssueRecordRepository records,
                IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssueExceptionEngineSettings settings,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            DecideAsync(recordId, false, request, context, records, investigations, rootCauses, capas, settings, currentUser, access, eventLogger, cancellationToken))
            .WithName("RejectIssueClosure");
        group.MapPost("/{recordId}/close", CloseAsync).WithName("CloseIssueRecord");
        group.MapPost("/{recordId}/attachments", AddAttachmentAsync).WithName("AddIssueClosureAttachment");
        group.MapDelete("/{recordId}/attachments/{attachmentId}", RemoveAttachmentAsync).WithName("RemoveIssueClosureAttachment");
        return group;
    }

    /// <param name="view">To Close (default): resolved or with closure details, not closed; Closed; All (every active or closed record).</param>
    internal static Task<IResult> SearchAsync(
        string? view, string? type, string? priority, string? search, int? page, int? pageSize, HttpContext context, IssueRecordRepository records,
        IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size) = IssuePage<IssueClosureRow>.Normalize(page, pageSize);
            var normalized = view?.Replace(" ", "").ToLowerInvariant();
            var query = normalized switch
            {
                "closed" => new IssueRecordQuery(caller.ClientId, type, null, priority, [IssueStatus.Closed], Search: search),
                "all" => new IssueRecordQuery(caller.ClientId, type, null, priority, [IssueStatus.Open, IssueStatus.InProgress, IssueStatus.PendingAction, IssueStatus.Resolved, IssueStatus.Closed], Search: search),
                _ => new IssueRecordQuery(caller.ClientId, type, null, priority, Search: search, ToClose: true)
            };
            var (found, total) = await records.PageAsync(query, number, size, cancellationToken);
            var capaStatuses = await capas.StatusesByRecordAsync(found.Select(r => r.Id), cancellationToken);
            var now = IssueTimes.Now();
            return Results.Ok(new IssuePage<IssueClosureRow>(
                found.Select(r => Row(r, capaStatuses.GetValueOrDefault(r.Id) ?? [], now, settings)).ToList(), total, number, size));
        });

    internal static Task<IResult> CardsAsync(
        HttpContext context, IssueRecordRepository records, IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = IssueTimes.Now();
            var toClose = await records.SearchAsync(new IssueRecordQuery(caller.ClientId, ToClose: true), 2000, cancellationToken);
            var closed = await records.SearchAsync(new IssueRecordQuery(caller.ClientId, Statuses: [IssueStatus.Closed]), 2000, cancellationToken);
            var capaStatuses = await capas.StatusesByRecordAsync(toClose.Select(r => r.Id), cancellationToken);
            var rows = toClose.Select(r => Row(r, capaStatuses.GetValueOrDefault(r.Id) ?? [], now, settings)).ToList();
            return Results.Ok(new IssueClosureCards(
                rows.Count, rows.Count(r => r.ClosureStep == IssueClosureSteps.Verify), rows.Count(r => r.ClosureStep == IssueClosureSteps.Approve),
                rows.Count(r => r.ClosureStep == IssueClosureSteps.Close), closed.Count,
                closed.Count(r => IssueTimes.SlaStatus(r, now, settings) == IssueTimes.WithinSla)));
        });

    internal static Task<IResult> GetAsync(
        string recordId, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            return Results.Ok(await ResponseAsync(record, investigations, rootCauses, capas, settings, cancellationToken));
        });

    /// <summary>Saves resolution &amp; verification (the Save button).</summary>
    internal static Task<IResult> SaveAsync(
        string recordId, SaveIssueClosureRequest request, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssuePeople people, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            if (await ApplyAsync(record, request, people, settings, caller, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title} (closure)", A360.Domain.Entities.EventAction.Updated, cancellationToken);
            return Results.Ok(await ResponseAsync(record, investigations, rootCauses, capas, settings, cancellationToken));
        });

    /// <summary>Removes the closure details of a record not closed yet: it goes back to In Progress.</summary>
    internal static Task<IResult> ClearAsync(
        string recordId, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            if (record.Closure is null)
            {
                return Results.NotFound();
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            record.Closure = null;
            record.ResolvedAt = null;
            record.Status = IssueStatus.InProgress;
            record.Stage = (await capas.ForRecordAsync(record.Id, cancellationToken)).Count > 0 ? IssueStages.Capa
                : await rootCauses.ForRecordAsync(record.Id, cancellationToken) is not null ? IssueStages.RootCause
                : (await investigations.ForRecordAsync(record.Id, cancellationToken)).Count > 0 ? IssueStages.Investigation
                : IssueStages.Reported;
            IssueHistory.Add(record, caller, now, "Closure details removed");
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title} (closure removed)", A360.Domain.Entities.EventAction.Updated, cancellationToken);
            return Results.NoContent();
        });

    /// <summary>Approve (or reject) a verified resolution: needs Approve or Edit permission. Rejecting sends it back to verification.</summary>
    internal static Task<IResult> DecideAsync(
        string recordId, bool approve, IssueClosureDecisionRequest? request, HttpContext context, IssueRecordRepository records,
        IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssueExceptionEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (!caller.Allows(A360Actions.Approve) && !caller.Allows(A360Actions.Edit))
            {
                return PlatformAccess.Forbidden("Approving a closure needs the Approve permission of Shared Platform Services.");
            }

            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireActive(record);
            if (record.Closure is not { VerifiedBy: not null } closure)
            {
                return Results.Conflict(new { message = $"{record.Number} hasn't been verified yet." });
            }

            var comment = string.IsNullOrWhiteSpace(request?.Comment) ? null : request.Comment.Trim();
            if (!approve && comment is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Comment"] = ["Say why the closure is rejected"] });
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            var decision = approve ? IssueApprovalStatus.Approved : IssueApprovalStatus.Rejected;
            var role = string.IsNullOrWhiteSpace(request?.Role) ? null : request.Role.Trim();
            var open = settings.SignOffRoles.Where(r => closure.SignOffs.All(s => s.Role != r)).ToList();
            if (role is not null)
            {
                role = settings.SignOffRoles.FirstOrDefault(r => r.Equals(role, StringComparison.OrdinalIgnoreCase));
                if (role is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Role"] = [$"Role must be one of {string.Join(", ", settings.SignOffRoles)}"] });
            }

            if (approve && (role is null ? closure.ApprovalStatus == IssueApprovalStatus.Approved : !open.Contains(role)))
            {
                return Results.Conflict(new { message = $"{record.Number} is already approved{(role is null ? "" : $" as {role}")}." });
            }

            closure.Approvals.Add(new IssueClosureApproval { Decision = decision, By = caller.Actor.Name, At = now, Role = role, Comment = comment });
            if (approve)
            {
                closure.SignOffs.AddRange((role is null ? open : [role]).Select(r => new IssueClosureSignOff { Role = r, By = caller.Actor.Name, At = now }));
                if (settings.SignOffRoles.Any(r => closure.SignOffs.All(s => s.Role != r))) decision = IssueApprovalStatus.Pending;
            }

            closure.ApprovalStatus = decision;
            if (!approve)
            {
                // Back to verification: the resolution must be checked again.
                closure.ResolutionStatus = IssueResolutionStatus.UnderValidation;
                closure.VerifiedBy = null;
                closure.VerificationDate = null;
                closure.ResolvedAt = null;
                closure.SignOffs.Clear();
                record.ResolvedAt = null;
                record.Status = IssueStatus.InProgress;
            }

            IssueHistory.Add(record, caller, now, approve ? "Closure approved" : "Closure rejected", string.Join(": ", new[] { role, comment }.Where(t => t is not null)) is { Length: > 0 } note ? note : null);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            if (approve) await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title}", "Closure approved", cancellationToken);
            else await eventLogger.LogWithReasonAsync(EntityName, record.Id, $"{record.Number} {record.Title}", "Closure rejected", comment, cancellationToken: cancellationToken);
            return Results.Ok(await ResponseAsync(record, investigations, rootCauses, capas, settings, cancellationToken));
        });

    internal static Task<IResult> CloseAsync(
        string recordId, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            if (await BlockersAsync(record, investigations, rootCauses, capas, settings, cancellationToken) is { Count: > 0 } blockers)
            {
                return Results.UnprocessableEntity(new { message = $"{record.Number} can't be closed yet.", blockers });
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            record.Status = IssueStatus.Closed;
            record.Stage = IssueStages.Closed;
            record.ResolvedAt ??= record.Closure?.ResolvedAt ?? now;
            record.ClosedAt = now;
            record.ClosedBy = caller.Actor.Name;
            IssueHistory.Add(record, caller, now, "Closed", record.Closure?.ClosureRemarks);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title}", "Closed", cancellationToken);
            return Results.Ok(await ResponseAsync(record, investigations, rootCauses, capas, settings, cancellationToken));
        });

    internal static Task<IResult> AddAttachmentAsync(
        string recordId, AddIssueAttachmentRequest request, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            var closure = record.Closure ??= new IssueClosure();
            if (closure.Attachments.Count >= IssueAttachments.MaxPerRecord)
            {
                return Results.Conflict(new { message = $"A closure keeps at most {IssueAttachments.MaxPerRecord} files." });
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            var attachment = IssueAttachments.Create(request, caller, now);
            closure.Attachments.Add(attachment);
            IssueHistory.Add(record, caller, now, "Evidence attached", attachment.FileName);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/closures/{record.Id}/attachments/{attachment.Id}", attachment);
        });

    internal static Task<IResult> RemoveAttachmentAsync(
        string recordId, string attachmentId, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(recordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            if (record.Closure?.Attachments.FirstOrDefault(a => a.Id == attachmentId) is not { } attachment)
            {
                return Results.NotFound();
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            record.Closure.Attachments.Remove(attachment);
            IssueHistory.Add(record, caller, now, "Evidence removed", attachment.FileName);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            return Results.NoContent();
        });

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        IssueRecord record, SaveIssueClosureRequest request, IssuePeople people, IssueExceptionEngineSettings settings, PlatformCaller caller, DateTime now,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var summary = IssueText.Clean(request.ResolutionSummary, 4000, "ResolutionSummary", "Resolution Summary", true, errors);
        var remarks = IssueText.Clean(request.ClosureRemarks, 2000, "ClosureRemarks", "Closure Remarks", false, errors);
        var verifying = !string.IsNullOrWhiteSpace(request.VerificationMethod) || !string.IsNullOrWhiteSpace(request.VerifiedBy) || request.VerificationDate is not null;
        string? method = null;
        IssuePerson? verifier = null;
        DateTime? date = null;
        if (verifying)
        {
            method = IssueText.OneOf(request.VerificationMethod, settings.VerificationMethods, "VerificationMethod", "Verification Method", true, errors);
            // Who verified it stays valid when that person has left since.
            verifier = record.Closure?.VerifiedBy is { } known && known.Key.Equals(request.VerifiedBy?.Trim(), StringComparison.OrdinalIgnoreCase) ? known
                : await people.ResolveAsync(request.VerifiedBy, "VerifiedBy", "Verified By", errors, cancellationToken);
            if (request.VerificationDate is not { } given) errors["VerificationDate"] = ["Verification Date is required"];
            else
            {
                date = DateTime.SpecifyKind(given, given.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : given.Kind).ToUniversalTime();
                if (date > now.AddMinutes(5)) errors["VerificationDate"] = ["Verification Date can't be in the future"];
                else if (record.CreatedAt is { } opened && date < opened.AddMinutes(-1)) errors["VerificationDate"] = ["Verification Date is before the record was opened"];
            }
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        var first = record.Closure is null;
        var closure = record.Closure ??= new IssueClosure();
        var changed = closure.ResolutionSummary != summary || closure.VerificationMethod != method || closure.VerifiedBy?.Key != verifier?.Key
                      || closure.VerificationDate != date;
        closure.ResolutionSummary = summary;
        closure.ClosureRemarks = remarks;
        closure.VerificationMethod = method;
        closure.VerifiedBy = verifier;
        closure.VerificationDate = date;
        closure.ResolvedBy ??= caller.Actor.Name;
        if (verifier is not null)
        {
            closure.ResolutionStatus = IssueResolutionStatus.Resolved;
            closure.ResolvedAt ??= date;
            record.ResolvedAt ??= date;
            if (changed) closure.SignOffs.Clear();
            // A changed resolution needs approving again.
            if (changed || closure.ApprovalStatus is null or IssueApprovalStatus.Rejected)
                closure.ApprovalStatus = settings.RequireClosureApproval ? IssueApprovalStatus.Pending : IssueApprovalStatus.Approved;
            record.Status = IssueStatus.Resolved;
        }
        else
        {
            closure.ResolutionStatus = IssueResolutionStatus.UnderValidation;
            closure.ResolvedAt = null;
            closure.ApprovalStatus = null;
            closure.SignOffs.Clear();
            record.ResolvedAt = null;
            record.Status = IssueStatus.InProgress;
        }

        record.Stage = IssueStages.Advance(record.Stage, IssueStages.Closure);
        IssueHistory.Add(record, caller, now, first ? "Resolution recorded" : "Resolution updated",
            verifier is null ? null : $"Verified by {verifier} ({method}) on {date:dd MMM yyyy HH:mm}");
        return errors;
    }

    /// <summary>Why the record can't be closed yet.</summary>
    public static async Task<List<string>> BlockersAsync(
        IssueRecord record, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssueExceptionEngineSettings settings, CancellationToken cancellationToken) =>
        Blockers(record, await investigations.ForRecordAsync(record.Id, cancellationToken), await rootCauses.ForRecordAsync(record.Id, cancellationToken),
            await capas.ForRecordAsync(record.Id, cancellationToken), settings);

    public static List<string> Blockers(
        IssueRecord record, IEnumerable<IssueInvestigation> investigations, IssueRootCause? rootCause, IEnumerable<IssueCapa> capas, IssueExceptionEngineSettings settings)
    {
        var blockers = new List<string>();
        if (record.Closure?.ResolutionSummary is null) blockers.Add("Write the resolution summary.");
        else if (record.Closure.VerifiedBy is null) blockers.Add("Verify the resolution (method, verifier and date).");
        else if (settings.RequireClosureApproval && record.Closure.ApprovalStatus != IssueApprovalStatus.Approved)
            blockers.Add(record.Closure.ApprovalStatus == IssueApprovalStatus.Rejected ? "The closure was rejected; verify it again." : $"The closure is waiting for approval by {string.Join(", ", SignOffs(record.Closure, settings).Where(s => s.State != IssueApprovalStatus.Approved).Select(s => s.Role))}.");
        if (investigations.FirstOrDefault(i => i.IsOpen) is { } open)
            blockers.Add($"Investigation {open.Number} is still {open.Status?.ToLowerInvariant()}.");
        if (rootCause is { Status: not IssueRootCauseStatus.Completed } rca)
            blockers.Add($"{rca.Number} isn't completed.");
        if (settings.RequireCapasDone && capas.Where(c => !IssueCapaStatus.IsDone(c.Status)).ToList() is { Count: > 0 } pending)
            blockers.Add($"CAPA {string.Join(", ", pending.Select(c => c.Number))} not completed.");
        return blockers;
    }

    /// <summary>Every sign-off the closure needs, and who gave it. One approved before roles were asked counts for all.</summary>
    public static IReadOnlyList<IssueSignOffState> SignOffs(IssueClosure? closure, IssueExceptionEngineSettings settings) =>
        settings.SignOffRoles.Select(role =>
        {
            if (closure?.SignOffs.FirstOrDefault(s => s.Role == role) is { } signed) return new IssueSignOffState(role, IssueApprovalStatus.Approved, signed.By, signed.At);
            var earlier = closure is { ApprovalStatus: IssueApprovalStatus.Approved } ? closure.Approvals.LastOrDefault(a => a.Decision == IssueApprovalStatus.Approved) : null;
            return new IssueSignOffState(role, earlier is null ? IssueApprovalStatus.Pending : IssueApprovalStatus.Approved, earlier?.By, earlier?.At);
        }).ToList();

    public static IssueClosureRow Row(IssueRecord record, IReadOnlyCollection<string> capaStatuses, DateTime now, IssueExceptionEngineSettings settings) => new(
        IssueRecordSummary.From(record, now, settings), CapaStatusOf(capaStatuses),
        record.Closure?.ResolutionStatus ?? "Not Started", record.Closure?.ApprovalStatus, NextStep(record, settings));

    public static string CapaStatusOf(IReadOnlyCollection<string> statuses) =>
        statuses.Count == 0 ? CapaNone
        : statuses.All(IssueCapaStatus.IsDone) ? IssueCapaStatus.Completed
        : statuses.Any(s => s is IssueCapaStatus.InProgress or IssueCapaStatus.Completed or IssueCapaStatus.Verified) ? IssueCapaStatus.InProgress
        : IssueCapaStatus.Open;

    /// <summary>The closure step waiting to be done ("Closed" once closed).</summary>
    public static string NextStep(IssueRecord record, IssueExceptionEngineSettings settings) =>
        record.Status == IssueStatus.Closed ? IssueStatus.Closed
        : record.Closure?.ResolutionSummary is null ? IssueClosureSteps.Resolution
        : record.Closure.VerifiedBy is null ? IssueClosureSteps.Verify
        : settings.RequireClosureApproval && record.Closure.ApprovalStatus != IssueApprovalStatus.Approved ? IssueClosureSteps.Approve
        : IssueClosureSteps.Close;

    private static async Task<IssueClosureResponse> ResponseAsync(
        IssueRecord record, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssueExceptionEngineSettings settings, CancellationToken cancellationToken)
    {
        var now = IssueTimes.Now();
        var next = NextStep(record, settings);
        var position = next == IssueStatus.Closed ? IssueClosureSteps.All.Length : Array.IndexOf(IssueClosureSteps.All, next);
        var workflow = IssueClosureSteps.All
            .Where(step => step != IssueClosureSteps.Approve || settings.RequireClosureApproval)
            .Select(step => new IssueClosureStepState(step, Array.IndexOf(IssueClosureSteps.All, step) is var i && i < position ? "Completed" : i == position ? "Current" : "Pending"))
            .ToList();
        var opened = record.CreatedAt;
        var end = record.ClosedAt ?? now;
        var recordCapas = await capas.ForRecordAsync(record.Id, cancellationToken);
        return new IssueClosureResponse(
            IssueRecordSummary.From(record, now, settings), record.Closure, workflow,
            new IssueClosureFigures(opened, record.ClosedAt, opened is { } start ? IssueTimes.Duration(end - start) : "", IssueTimes.SlaStatus(record, now, settings), record.DueAt),
            recordCapas.Select(c => IssueCapaSummary.From(c, now)).ToList(),
            IssueStatus.IsActive(record.Status) ? await BlockersAsync(record, investigations, rootCauses, capas, settings, cancellationToken) : [],
            record.History, record.ClosedAt, record.ClosedBy, SignOffs(record.Closure, settings));
    }
}
