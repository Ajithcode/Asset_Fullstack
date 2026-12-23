using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Incidents;

/// <summary>The Create Incident / Defect / Issue form. On update, fields left out keep their value; the type can't change.</summary>
/// <param name="AssignedTo">User name, user id or email of an active user.</param>
/// <param name="Status">On update: Open, In Progress, Pending Action, Resolved (then to be verified in Closure) or Cancelled; Closed comes from Closure.</param>
/// <param name="SourceModule">The module raising it (e.g. "Maintenance") with its record id / number, when raised by a module.</param>
public sealed record SaveIssueRecordRequest(
    string? Type, string? Category, string? Title, string? Priority, string? AssignedTo, string? Asset = null, string? AssetId = null,
    string? Location = null, string? LocationId = null, string? Description = null, string? Status = null, string? SourceModule = null,
    string? SourceId = null, string? SourceNumber = null);

public sealed record ReasonRequest(string? Reason);

public sealed record IssueRecordSummary(
    string Id, string Number, string Type, string Category, string Title, string Priority, string Status, string Stage, IssuePerson AssignedTo,
    string? Asset, string? Location, IssuePerson ReportedBy, DateTime? CreatedAt, DateTime? DueAt, string? SlaStatus, DateTime? UpdatedAt,
    DateTime? ResolvedAt, int EscalationLevel, int ReopenCount)
{
    public static IssueRecordSummary From(IssueRecord r, DateTime now, IssueExceptionEngineSettings settings) => new(
        r.Id, r.Number, r.Type, r.Category, r.Title, r.Priority, r.Status ?? IssueStatus.Open, r.Stage, r.AssignedTo, r.Asset, r.Location, r.ReportedBy,
        r.CreatedAt, r.DueAt, IssueTimes.SlaStatus(r, now, settings), r.UpdatedAt ?? r.CreatedAt,
        r.ResolvedAt ?? r.Closure?.ResolvedAt, r.EscalationLevel, r.ReopenCount);
}

public sealed record IssueRecordResponse(
    IssueRecordSummary Record, string? Description, string? AssetId, string? LocationId, string? SourceModule, string? SourceId, string? SourceNumber,
    IssueClosure? Closure, DateTime? ClosedAt, string? ClosedBy, IReadOnlyList<IssueHistoryEntry> History, IssueInvestigation? Investigation,
    IssueRootCause? RootCause, IReadOnlyList<IssueCapa> Capas, bool CanWork, IReadOnlyList<IssueAttachment> Attachments);

public sealed record IssueRecordCards(int TotalRecords, int Open, int InProgress, int Overdue, int Resolved, int Closed, int Cancelled, int PendingAction);

/// <summary>
/// Incident / Defect / Issue: log, track and resolve operational incidents, asset defects and general issues. Any
/// signed-in user (or a module with its service token) can report one; working on it needs Edit or being its assignee.
/// </summary>
public static class IssueRecordEndpoints
{
    public const string EntityName = "IssueRecord";

    private static readonly string[] EditableStatuses = [IssueStatus.Open, IssueStatus.InProgress, IssueStatus.PendingAction, IssueStatus.Resolved, IssueStatus.Cancelled];

    public static RouteGroupBuilder MapIssueRecordEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/issue-exception-engine/records").WithTags("Issue & Exception Engine · Incident / Defect / Issue");
        group.MapGet("", SearchAsync).WithName("GetIssueRecords");
        group.MapGet("/summary", CardsAsync).WithName("GetIssueRecordSummary");
        group.MapGet("/options", OptionsAsync).WithName("GetIssueRecordOptions");
        group.MapGet("/lookup", LookupAsync).WithName("LookupIssueRecords");
        group.MapGet("/people", PeopleAsync).WithName("GetIssuePeople");
        group.MapGet("/{id}", GetAsync).WithName("GetIssueRecord");
        group.MapPost("", CreateAsync).WithName("CreateIssueRecord");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIssueRecord");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIssueRecord");
        group.MapPost("/{id}/reopen", ReopenAsync).WithName("ReopenIssueRecord");
        group.MapPost("/{id}/attachments", AddAttachmentAsync).WithName("AddIssueRecordAttachment");
        group.MapDelete("/{id}/attachments/{attachmentId}", RemoveAttachmentAsync).WithName("RemoveIssueRecordAttachment");
        return group;
    }

    internal static Task<IResult> OptionsAsync(
        HttpContext context, IssueRecordRepository records, IssueLocations locations, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Types = IssueTypes.All,
            Categories = settings.Categories.Union(await records.CategoriesAsync(caller.ClientId, cancellationToken), StringComparer.OrdinalIgnoreCase),
            Priorities = IssuePriorities.All,
            Statuses = IssueStatus.All,
            EditableStatuses,
            Stages = IssueStages.All,
            settings.ResolutionHours,
            Locations = (await locations.NamesAsync(caller.ClientId, cancellationToken)).Union(await records.LocationsAsync(caller.ClientId, cancellationToken), StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase),
            Escalation = IssueNotifier.Matrix(settings),
            settings.InvestigationTypes,
            settings.InvestigationPhases,
            InvestigationStatuses = IssueInvestigationStatus.All,
            RootCauseStatuses = IssueRootCauseStatus.All,
            CapaTypes = IssueCapaTypes.All,
            CapaStatuses = IssueCapaStatus.All,
            settings.VerificationMethods,
            settings.ObservationDays
        }));

    /// <param name="type">Incident, Defect or Issue (the tabs); none = All Records.</param>
    internal static Task<IResult> SearchAsync(
        string? type, string? category, string? priority, string? status, string? stage, string? assignedTo, string? search, int? page, int? pageSize,
        HttpContext context, IssueRecordRepository records, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size) = IssuePage<IssueRecordSummary>.Normalize(page, pageSize);
            var statuses = string.IsNullOrWhiteSpace(status) ? null : IssueStatus.All.Where(s => s.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(status.Trim()).ToList();
            var (found, total) = await records.PageAsync(
                new IssueRecordQuery(caller.ClientId, type, category, priority, statuses, stage, assignedTo, search), number, size, cancellationToken);
            var now = IssueTimes.Now();
            return Results.Ok(new IssuePage<IssueRecordSummary>(found.Select(r => IssueRecordSummary.From(r, now, settings)).ToList(), total, number, size));
        });

    internal static Task<IResult> CardsAsync(
        string? type, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var counts = await records.CountByStatusAsync(caller.ClientId, type, cancellationToken);
            int Count(string status) => counts.GetValueOrDefault(status);
            return Results.Ok(new IssueRecordCards(
                counts.Values.Sum(), Count(IssueStatus.Open), Count(IssueStatus.InProgress),
                (int)await records.CountOverdueAsync(caller.ClientId, type, DateTime.UtcNow, cancellationToken),
                Count(IssueStatus.Resolved), Count(IssueStatus.Closed), Count(IssueStatus.Cancelled),
                Count(IssueStatus.PendingAction)));
        });

    /// <summary>"Record" dropdowns of Investigation, RCA and CAPA: active records as "ISS-100254 – Duplicate attendance record".</summary>
    internal static Task<IResult> LookupAsync(
        string? search, string? type, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await records.SearchAsync(new IssueRecordQuery(caller.ClientId, Type: type, Search: search, ActiveOnly: true), 50, cancellationToken))
                .Select(r => new { r.Id, r.Number, r.Title, r.Type, r.Priority, r.Status, r.Stage, Label = $"{r.Number} – {r.Title}" })));

    /// <summary>"Select person" / "Select owner": active users.</summary>
    internal static Task<IResult> PeopleAsync(
        string? search, HttpContext context, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
            Results.Ok((await users.SearchAsync(search, 200, cancellationToken)).Select(u => new { u.Key, Name = u.Name ?? u.UserName ?? u.Key, u.Email, u.Role })));

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await records.FindAsync(id, caller.ClientId, cancellationToken) is { } record
                ? Results.Ok(await ResponseAsync(record, investigations, rootCauses, capas, settings, caller, cancellationToken))
                : Results.NotFound());

    internal static Task<IResult> CreateAsync(
        SaveIssueRecordRequest request, HttpContext context, IssueRecordRepository records, IssueNumbers numbers, IssuePeople people,
        IssueExceptionEngineSettings settings, IssueNotifier notifier, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = IssueTimes.Now();
            var record = new IssueRecord
            {
                Status = IssueStatus.Open, Stage = IssueStages.Reported, ReportedBy = IssuePeople.Of(caller), ClientId = caller.ClientId,
                TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(record, request, true, people, settings, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            record.DueAt = IssueTimes.DueAt(now, record.Priority, settings);
            record.EscalationLevel = 1;
            record.Number = await numbers.RecordAsync(record.Type, caller.ClientId, cancellationToken);
            IssueHistory.Add(record, caller, now, "Reported", $"{record.Type} reported, assigned to {record.AssignedTo}");
            record = await records.CreateAsync(record, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title}", EventAction.Created, cancellationToken);
            await notifier.AssignedAsync(record, caller, now, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/records/{record.Id}", IssueRecordSummary.From(record, now, settings));
        });

    internal static Task<IResult> UpdateAsync(
        string id, SaveIssueRecordRequest request, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        IssueRootCauseRepository rootCauses, IssueCapaRepository capas, IssuePeople people, IssueExceptionEngineSettings settings,
        IssueNotifier notifier, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await records.FindAsync(id, caller.ClientId, cancellationToken) is not { } record)
            {
                return Results.NotFound();
            }

            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            var read = record.UpdatedAt;
            var before = (record.Priority, record.AssignedTo.Key, record.Status);
            if (await ApplyAsync(record, request, false, people, settings, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            var now = IssueTimes.Now();
            if (record.Priority != before.Priority && record.CreatedAt is { } opened)
            {
                record.DueAt = IssueTimes.DueAt(opened, record.Priority, settings);
                record.EscalationLevel = Math.Min(record.EscalationLevel, 1);  // a new target: its warnings start over
            }

            if (record.Status != before.Status)
            {
                record.ResolvedAt = record.Status == IssueStatus.Resolved ? now : null;
                if (record.Status == IssueStatus.Resolved) (record.Closure ??= new IssueClosure()).ResolvedBy ??= caller.Actor.Name;  // to be verified there
                else record.Closure?.Restart();
            }

            if (record.AssignedTo.Key != before.Key) IssueHistory.Add(record, caller, now, "Reassigned", $"Assigned to {record.AssignedTo}");
            if (record.Priority != before.Priority) IssueHistory.Add(record, caller, now, "Priority changed", $"{before.Priority} → {record.Priority}");
            if (record.Status != before.Status) IssueHistory.Add(record, caller, now, record.Status == IssueStatus.Cancelled ? "Cancelled" : "Status changed", record.Status);
            IssueHistory.Add(record, caller, now, "Updated");
            record.UpdatedAt = now;
            record.UpdatedBy = caller.Actor.Name;
            if (!await records.ReplaceIfUnchangedAsync(record, read, cancellationToken))
            {
                return Results.Conflict(new { message = $"{record.Number} was changed by someone else; reload and try again." });
            }

            var reference = IssueRecordRef.Of(record);
            await investigations.SyncRecordAsync(reference, cancellationToken);
            await rootCauses.SyncRecordAsync(reference, cancellationToken);
            await capas.SyncRecordAsync(reference, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title}", EventAction.Updated, cancellationToken);
            if (record.AssignedTo.Key != before.Key) await notifier.AssignedAsync(record, caller, now, cancellationToken);
            return Results.Ok(IssueRecordSummary.From(record, now, settings));
        });

    /// <summary>Removes a record logged by mistake: only before any investigation, RCA or CAPA (otherwise cancel it).</summary>
    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await records.FindAsync(id, caller.ClientId, cancellationToken) is not { } record)
            {
                return Results.NotFound();
            }

            if (record.Status == IssueStatus.Closed)
            {
                return Results.Conflict(new { message = $"{record.Number} is closed and kept for the record." });
            }

            if ((await investigations.ForRecordAsync(record.Id, cancellationToken)).Count > 0
                || await rootCauses.ForRecordAsync(record.Id, cancellationToken) is not null
                || (await capas.ForRecordAsync(record.Id, cancellationToken)).Count > 0)
            {
                return Results.Conflict(new { message = $"{record.Number} has investigation, RCA or CAPA work. Set it Cancelled instead." });
            }

            record.IsDeleted = true;
            record.UpdatedAt = IssueTimes.Now();
            record.UpdatedBy = caller.Actor.Name;
            await records.UpdateAsync(record.Id, record, cancellationToken);
            await eventLogger.LogAsync(EntityName, record.Id, $"{record.Number} {record.Title}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Takes a resolved, closed or cancelled record up again (closure approval starts over).</summary>
    internal static Task<IResult> ReopenAsync(
        string id, ReasonRequest? request, HttpContext context, IssueRecordRepository records, IssueExceptionEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await records.FindAsync(id, caller.ClientId, cancellationToken) is not { } record)
            {
                return Results.NotFound();
            }

            IssueAccess.RequireWork(caller, record);
            if (IssueStatus.IsActive(record.Status) && record.Status != IssueStatus.Resolved)
            {
                return Results.Conflict(new { message = $"{record.Number} is still {record.Status}." });
            }

            if (string.IsNullOrWhiteSpace(request?.Reason))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Say why it is reopened"] });
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            record.Status = IssueStatus.InProgress;
            record.Stage = record.Closure is null ? record.Stage == IssueStages.Closed ? IssueStages.Reported : record.Stage : IssueStages.Closure;
            record.ClosedAt = null;
            record.ClosedBy = null;
            record.ResolvedAt = null;
            record.ReopenCount++;
            record.Closure?.Restart();
            IssueHistory.Add(record, caller, now, "Reopened", request.Reason.Trim());
            record.UpdatedAt = now;
            record.UpdatedBy = caller.Actor.Name;
            if (!await records.ReplaceIfUnchangedAsync(record, read, cancellationToken))
            {
                return Results.Conflict(new { message = $"{record.Number} was changed by someone else; reload and try again." });
            }

            await eventLogger.LogWithReasonAsync(EntityName, record.Id, $"{record.Number} {record.Title}", "Reopened", request.Reason.Trim(), cancellationToken: cancellationToken);
            return Results.Ok(IssueRecordSummary.From(record, now, settings));
        });

    /// <summary>A photo or document of the record: from those who work on it, or the person who reported it.</summary>
    internal static Task<IResult> AddAttachmentAsync(
        string id, AddIssueAttachmentRequest request, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(id, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, record.ReportedBy);
            IssueAccess.RequireActive(record);
            if (record.Attachments.Count >= IssueAttachments.MaxPerRecord)
            {
                return Results.Conflict(new { message = $"A record keeps at most {IssueAttachments.MaxPerRecord} files." });
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            var attachment = IssueAttachments.Create(request, caller, now);
            record.Attachments.Add(attachment);
            IssueHistory.Add(record, caller, now, "File attached", attachment.FileName);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/records/{record.Id}/attachments/{attachment.Id}", attachment);
        });

    internal static Task<IResult> RemoveAttachmentAsync(
        string id, string attachmentId, HttpContext context, IssueRecordRepository records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(id, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record);
            IssueAccess.RequireActive(record);
            if (record.Attachments.FirstOrDefault(a => a.Id == attachmentId) is not { } attachment)
            {
                return Results.NotFound();
            }

            var now = IssueTimes.Now();
            var read = record.UpdatedAt;
            record.Attachments.Remove(attachment);
            IssueHistory.Add(record, caller, now, "File removed", attachment.FileName);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            return Results.NoContent();
        });

    public static async Task<IssueRecordResponse> ResponseAsync(
        IssueRecord record, IssueInvestigationRepository investigations, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssueExceptionEngineSettings settings, PlatformCaller caller, CancellationToken cancellationToken) =>
        new(IssueRecordSummary.From(record, IssueTimes.Now(), settings), record.Description, record.AssetId, record.LocationId, record.SourceModule,
            record.SourceId, record.SourceNumber, record.Closure, record.ClosedAt, record.ClosedBy, record.History,
            (await investigations.ForRecordAsync(record.Id, cancellationToken)).FirstOrDefault(), await rootCauses.ForRecordAsync(record.Id, cancellationToken),
            await capas.ForRecordAsync(record.Id, cancellationToken), IssueAccess.CanWork(caller, record), record.Attachments);

    /// <summary>Checks the request and copies it onto the record; returns the problems by field.</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        IssueRecord record, SaveIssueRecordRequest request, bool isNew, IssuePeople people, IssueExceptionEngineSettings settings, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var type = isNew || request.Type is not null ? IssueText.OneOf(request.Type, IssueTypes.All, "Type", "Type", true, errors) : record.Type;
        if (!isNew && type is not null && type != record.Type) errors["Type"] = ["The type can't change: it is part of the number. Cancel this one and log a new one."];
        var category = isNew || request.Category is not null ? IssueText.Clean(request.Category, 100, "Category", "Category", true, errors) : record.Category;
        if (category is not null)
            category = settings.Categories.FirstOrDefault(c => c.Equals(category, StringComparison.OrdinalIgnoreCase)) ?? category;
        var title = isNew || request.Title is not null ? IssueText.Clean(request.Title, 200, "Title", "Title / Summary", true, errors) : record.Title;
        var priority = isNew || request.Priority is not null ? IssueText.OneOf(request.Priority, IssuePriorities.All, "Priority", "Priority", true, errors) : record.Priority;
        var assignee = isNew || request.AssignedTo is not null
            ? await people.ResolveAsync(request.AssignedTo, "AssignedTo", "Assigned To", errors, cancellationToken)
            : record.AssignedTo;
        var description = IssueText.Clean(request.Description, 4000, "Description", "Description", false, errors);
        var asset = IssueText.Clean(request.Asset, 200, "Asset", "Asset", false, errors);
        var location = IssueText.Clean(request.Location, 200, "Location", "Location", false, errors);
        var status = request.Status is null || isNew ? record.Status : IssueText.OneOf(request.Status, EditableStatuses, "Status", "Status", true, errors);
        if (errors.Count > 0)
        {
            return errors;
        }

        record.Type = type!;
        record.Category = category!;
        record.Title = title!;
        record.Priority = priority!;
        record.AssignedTo = assignee!;
        if (isNew || request.Description is not null) record.Description = description;
        if (isNew || request.Asset is not null) record.Asset = asset;
        if (isNew || request.AssetId is not null) record.AssetId = string.IsNullOrWhiteSpace(request.AssetId) ? null : request.AssetId.Trim();
        if (isNew || request.Location is not null) record.Location = location;
        if (isNew || request.LocationId is not null) record.LocationId = string.IsNullOrWhiteSpace(request.LocationId) ? null : request.LocationId.Trim();
        if (isNew)
        {
            record.SourceModule = string.IsNullOrWhiteSpace(request.SourceModule) ? null : request.SourceModule.Trim();
            record.SourceId = string.IsNullOrWhiteSpace(request.SourceId) ? null : request.SourceId.Trim();
            record.SourceNumber = string.IsNullOrWhiteSpace(request.SourceNumber) ? null : request.SourceNumber.Trim();
        }

        record.Status = status;
        return errors;
    }
}
