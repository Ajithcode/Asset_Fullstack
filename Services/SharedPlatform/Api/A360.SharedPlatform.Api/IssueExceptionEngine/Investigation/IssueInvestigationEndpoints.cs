using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Investigation;

/// <summary>The Start Investigation form (and later edits). On update, fields left out keep their value; the record can't change.</summary>
/// <param name="Record">Record id or number (ISS-100254).</param>
/// <param name="Owner">Investigation Owner: an active user.</param>
/// <param name="CurrentPhase">Evidence Collection, Data Analysis, Hypothesis Testing or Review.</param>
/// <param name="Preliminary">The Preliminary Analysis panel, as a whole.</param>
/// <param name="Status">Investigation, In Progress, Awaiting Input, Analysis, Audit, Completed or Cancelled.</param>
public sealed record SaveIssueInvestigationRequest(
    string? Record, string? Owner, string? InvestigationType, string? Severity, string? Notes = null, string? Findings = null, string? Status = null,
    string? CurrentPhase = null, DateTime? StartedAt = null, IssuePreliminary? Preliminary = null);

public sealed record IssueInvestigationSummary(
    string Id, string Number, IssueRecordRef Record, IssuePerson Owner, string InvestigationType, string Severity, string Status, int EvidenceCount,
    DateTime StartedAt, DateTime? CompletedAt, DateTime? UpdatedAt)
{
    public static IssueInvestigationSummary From(IssueInvestigation i) => new(
        i.Id, i.Number, i.Record, i.Owner, i.InvestigationType, i.Severity, i.Status ?? IssueInvestigationStatus.Investigation, i.Evidence.Count, i.StartedAt,
        i.CompletedAt, i.UpdatedAt ?? i.CreatedAt);
}

public sealed record IssueInvestigationResponse(IssueInvestigationSummary Investigation, string? Notes, string? Findings, IReadOnlyList<IssueAttachment> Evidence,
    string? CurrentPhase, IssuePreliminary? Preliminary);

public sealed record IssueInvestigationCards(int UnderInvestigation, int InProgress, int AwaitingInput, int Analysis, int Completed, int Total);

/// <summary>
/// Investigation: who looks into a record, what kind of investigation, how severe, notes, findings and evidence.
/// One open investigation per record; starting one puts the record In Progress at the Investigation stage.
/// </summary>
public static class IssueInvestigationEndpoints
{
    private const string EntityName = "IssueInvestigation";

    public static RouteGroupBuilder MapIssueInvestigationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/issue-exception-engine/investigations").WithTags("Issue & Exception Engine · Investigation");
        group.MapGet("", SearchAsync).WithName("GetIssueInvestigations");
        group.MapGet("/summary", CardsAsync).WithName("GetIssueInvestigationSummary");
        group.MapGet("/options", (IssueExceptionEngineSettings settings) => Results.Ok(new
        {
            settings.InvestigationTypes, settings.InvestigationPhases, Severities = IssuePriorities.All, Statuses = IssueInvestigationStatus.All, RecordTypes = IssueTypes.All
        })).WithName("GetIssueInvestigationOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIssueInvestigation");
        group.MapPost("", CreateAsync).WithName("StartIssueInvestigation");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIssueInvestigation");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIssueInvestigation");
        group.MapPost("/{id}/evidence", AddEvidenceAsync).WithName("AddIssueInvestigationEvidence");
        group.MapDelete("/{id}/evidence/{evidenceId}", RemoveEvidenceAsync).WithName("RemoveIssueInvestigationEvidence");
        return group;
    }

    /// <param name="type">The record's type (Incident, Defect, Issue).</param>
    /// <param name="priority">The record's priority.</param>
    internal static Task<IResult> SearchAsync(
        string? type, string? priority, string? status, string? owner, string? search, int? page, int? pageSize, HttpContext context,
        IssueInvestigationRepository investigations, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size) = IssuePage<IssueInvestigationSummary>.Normalize(page, pageSize);
            var (found, total) = await investigations.PageAsync(caller.ClientId, type, priority, status, owner, search, number, size, cancellationToken);
            return Results.Ok(new IssuePage<IssueInvestigationSummary>(found.Select(IssueInvestigationSummary.From).ToList(), total, number, size));
        });

    internal static Task<IResult> CardsAsync(
        HttpContext context, IssueInvestigationRepository investigations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var counts = await investigations.CountByStatusAsync(caller.ClientId, cancellationToken);
            int Count(string status) => counts.GetValueOrDefault(status);
            return Results.Ok(new IssueInvestigationCards(
                counts.Where(c => IssueInvestigationStatus.IsOpen(c.Key)).Sum(c => c.Value), Count(IssueInvestigationStatus.InProgress),
                Count(IssueInvestigationStatus.AwaitingInput), Count(IssueInvestigationStatus.Analysis), Count(IssueInvestigationStatus.Completed),
                counts.Values.Sum()));
        });

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, IssueInvestigationRepository investigations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await investigations.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } investigation ? Results.Ok(Response(investigation)) : Results.NotFound());

    internal static Task<IResult> CreateAsync(
        SaveIssueInvestigationRequest request, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        IssuePeople people, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(request.Record, records, caller, cancellationToken);
            IssueAccess.RequireActive(record);
            IssueAccess.RequireWork(caller, record);
            var earlier = await investigations.ForRecordAsync(record.Id, cancellationToken);
            if (earlier.FirstOrDefault(i => i.IsOpen) is { } open)
            {
                return Results.Conflict(new { message = $"{record.Number} is already being investigated ({open.Number}); update that investigation." });
            }

            var now = IssueTimes.Now();
            var suffix = IssueNumbers.Suffix(record.Number);
            var investigation = new IssueInvestigation
            {
                Number = earlier.Count == 0 ? $"INV-{suffix}" : $"INV-{suffix}-{earlier.Count + 1}", Record = IssueRecordRef.Of(record),
                Status = IssueInvestigationStatus.Investigation, StartedAt = now, ClientId = record.ClientId, TenantId = record.TenantId,
                CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(investigation, request, true, people, settings, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            try
            {
                investigation = await investigations.CreateAsync(investigation, cancellationToken);
            }
            catch (Exception exception) when (IssueRecordStore.IsDuplicateKey(exception))
            {
                return Results.Conflict(new { message = $"{record.Number} is already being investigated." });
            }

            var read = record.UpdatedAt;
            IssueRecordStore.Advance(record, IssueStages.Investigation);
            IssueHistory.Add(record, caller, now, "Investigation started", $"{investigation.Number} by {investigation.Owner} ({investigation.InvestigationType})");
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, investigation.Id, $"{investigation.Number} {record.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/investigations/{investigation.Id}", Response(investigation));
        });

    internal static Task<IResult> UpdateAsync(
        string id, SaveIssueInvestigationRequest request, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        IssuePeople people, IssueExceptionEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await investigations.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } investigation)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(investigation.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, investigation.Owner);
            IssueAccess.RequireActive(record);
            if (request.Record is { } asked && !string.IsNullOrWhiteSpace(asked) && !asked.Trim().Equals(record.Id) && !asked.Trim().Equals(record.Number, StringComparison.OrdinalIgnoreCase))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Record"] = ["An investigation stays with its record; start a new one for the other record"] });
            }

            var now = IssueTimes.Now();
            var before = investigation.Status;
            if (await ApplyAsync(investigation, request, false, people, settings, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            investigation.UpdatedAt = now;
            investigation.UpdatedBy = caller.Actor.Name;
            try
            {
                await investigations.UpdateAsync(investigation.Id, investigation, cancellationToken);
            }
            catch (Exception exception) when (IssueRecordStore.IsDuplicateKey(exception))
            {
                return Results.Conflict(new { message = $"{record.Number} already has another open investigation." });
            }

            if (investigation.Status != before)
            {
                var read = record.UpdatedAt;
                IssueHistory.Add(record, caller, now, $"Investigation {investigation.Status!.ToLowerInvariant()}", investigation.Number);
                await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, investigation.Id, $"{investigation.Number} {record.Title}", EventAction.Updated, cancellationToken);
            return Results.Ok(Response(investigation));
        });

    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await investigations.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } investigation)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(investigation.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, investigation.Owner);
            IssueAccess.RequireActive(record);
            var now = IssueTimes.Now();
            investigation.IsDeleted = true;
            investigation.IsOpen = false;
            investigation.UpdatedAt = now;
            investigation.UpdatedBy = caller.Actor.Name;
            await investigations.UpdateAsync(investigation.Id, investigation, cancellationToken);
            var read = record.UpdatedAt;
            IssueHistory.Add(record, caller, now, "Investigation deleted", investigation.Number);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, investigation.Id, $"{investigation.Number} {record.Title}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    internal static Task<IResult> AddEvidenceAsync(
        string id, AddIssueAttachmentRequest request, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await investigations.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } investigation)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(investigation.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, investigation.Owner);
            if (investigation.Evidence.Count >= IssueAttachments.MaxPerRecord)
            {
                return Results.Conflict(new { message = $"An investigation keeps at most {IssueAttachments.MaxPerRecord} files." });
            }

            var now = IssueTimes.Now();
            var evidence = IssueAttachments.Create(request, caller, now);
            investigation.Evidence.Add(evidence);
            investigation.UpdatedAt = now;
            investigation.UpdatedBy = caller.Actor.Name;
            await investigations.UpdateAsync(investigation.Id, investigation, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/investigations/{investigation.Id}/evidence/{evidence.Id}", evidence);
        });

    internal static Task<IResult> RemoveEvidenceAsync(
        string id, string evidenceId, HttpContext context, IssueRecordRepository records, IssueInvestigationRepository investigations,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await investigations.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } investigation
                || investigation.Evidence.FirstOrDefault(e => e.Id == evidenceId) is not { } evidence)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(investigation.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, investigation.Owner);
            investigation.Evidence.Remove(evidence);
            investigation.UpdatedAt = IssueTimes.Now();
            investigation.UpdatedBy = caller.Actor.Name;
            await investigations.UpdateAsync(investigation.Id, investigation, cancellationToken);
            return Results.NoContent();
        });

    private static IssueInvestigationResponse Response(IssueInvestigation i) => new(IssueInvestigationSummary.From(i), i.Notes, i.Findings, i.Evidence, i.CurrentPhase, i.Preliminary);

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        IssueInvestigation investigation, SaveIssueInvestigationRequest request, bool isNew, IssuePeople people, IssueExceptionEngineSettings settings,
        DateTime now, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var owner = isNew || request.Owner is not null
            ? await people.ResolveAsync(request.Owner, "Owner", "Investigation Owner", errors, cancellationToken)
            : investigation.Owner;
        var type = isNew || request.InvestigationType is not null
            ? IssueText.OneOf(request.InvestigationType, settings.InvestigationTypes, "InvestigationType", "Investigation Type", true, errors)
            : investigation.InvestigationType;
        var severity = isNew || request.Severity is not null
            ? IssueText.OneOf(request.Severity, IssuePriorities.All, "Severity", "Severity", true, errors)
            : investigation.Severity;
        var notes = IssueText.Clean(request.Notes, 4000, "Notes", "Investigation Notes", false, errors);
        var findings = IssueText.Clean(request.Findings, 8000, "Findings", "Findings", false, errors);
        var status = request.Status is null ? investigation.Status : IssueText.OneOf(request.Status, IssueInvestigationStatus.All, "Status", "Status", true, errors);
        var phase = request.CurrentPhase is null
            ? isNew ? settings.InvestigationPhases.FirstOrDefault() : investigation.CurrentPhase
            : IssueText.OneOf(request.CurrentPhase, settings.InvestigationPhases, "CurrentPhase", "Current Phase", false, errors);
        var started = request.StartedAt is { } given ? DateTime.SpecifyKind(given, given.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : given.Kind).ToUniversalTime() : investigation.StartedAt;
        if (started > now.AddMinutes(5)) errors["StartedAt"] = ["Start Time can't be in the future"];
        IssuePreliminary? preliminary = null;
        if (request.Preliminary is { } p)
        {
            string? Part(string? value, int max, string label) => IssueText.Clean(value, max, "Preliminary", label, false, errors);
            preliminary = new IssuePreliminary
            {
                OperatingState = Part(p.OperatingState, 100, "Latest Operating State"), FaultCode = Part(p.FaultCode, 100, "Last Fault Code"),
                Temperature = Part(p.Temperature, 100, "Temperature"), Pressure = Part(p.Pressure, 100, "Pressure"), RunHours = Part(p.RunHours, 100, "Run Hours"),
                Observation = Part(p.Observation, 1000, "Observation")
            };
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        investigation.CurrentPhase = phase;
        investigation.StartedAt = started;
        if (preliminary is not null) investigation.Preliminary = preliminary;
        investigation.Owner = owner!;
        investigation.InvestigationType = type!;
        investigation.Severity = severity!;
        if (isNew || request.Notes is not null) investigation.Notes = notes;
        if (isNew || request.Findings is not null) investigation.Findings = findings;
        investigation.Status = status;
        investigation.IsOpen = IssueInvestigationStatus.IsOpen(status);
        investigation.CompletedAt = investigation.IsOpen ? null : investigation.CompletedAt ?? now;
        return errors;
    }
}
