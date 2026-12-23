using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.CorrectivePreventive;

/// <summary>The Create CAPA form (and later edits). On update, fields left out keep their value; the record can't change.</summary>
/// <param name="RelatedRecord">Record id or number; or give <see cref="RootCause"/> (RCA id or number) and its record is used.</param>
/// <param name="CapaType">Corrective or Preventive.</param>
/// <param name="Owner">An active user.</param>
/// <param name="DueDate">Date, meaning until the end of that day (or date and time, UTC); on create it can't be in the past.</param>
/// <param name="Status">Open, In Progress, Completed, Verified or Cancelled (update only).</param>
public sealed record SaveIssueCapaRequest(
    string? RelatedRecord, string? Title, string? CapaType, string? Priority, string? Owner, DateTime? DueDate, string? Description = null,
    string? RootCause = null, string? Status = null, string? CompletionNotes = null);

public sealed record CompleteIssueCapaRequest(string? Notes);

/// <param name="Owner">An active user; none = the CAPA's owner.</param>
public sealed record AddIssueCapaTaskRequest(string? Label, string? Owner = null);

public sealed record SetIssueCapaTaskRequest(bool Done);

public sealed record IssueCapaSummary(
    string Id, string Number, IssueRecordRef Record, string? RootCauseId, string? RootCauseNumber, string Title, string CapaType, string Priority,
    IssuePerson Owner, string Status, DateTime DueDate, bool Overdue, DateTime? CompletedAt, DateTime? UpdatedAt)
{
    public static IssueCapaSummary From(IssueCapa c, DateTime now) => new(
        c.Id, c.Number, c.Record, c.RootCauseId, c.RootCauseNumber, c.Title, c.CapaType, c.Priority, c.Owner, c.Status ?? IssueCapaStatus.Open, c.DueDate,
        !IssueCapaStatus.IsDone(c.Status) && c.DueDate < now, c.CompletedAt, c.UpdatedAt ?? c.CreatedAt);
}

public sealed record IssueCapaResponse(IssueCapaSummary Capa, string? Description, string? CompletionNotes, string? CompletedBy, IReadOnlyList<IssueCapaTask> Tasks);

public sealed record IssueCapaCards(int TotalCapas, int Open, int InProgress, int Overdue, int DueThisWeek, int Completed);

/// <summary>
/// Corrective &amp; Preventive Action (CAPA): corrective actions fix the current issue, preventive ones stop it coming
/// back. A record can have many; closing the record needs them done (IssueExceptionEngine:RequireCapasDone).
/// </summary>
public static class IssueCapaEndpoints
{
    private const string EntityName = "IssueCapa";

    public static RouteGroupBuilder MapIssueCapaEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/issue-exception-engine/capas").WithTags("Issue & Exception Engine · Corrective & Preventive Action");
        group.MapGet("", SearchAsync).WithName("GetIssueCapas");
        group.MapGet("/summary", CardsAsync).WithName("GetIssueCapaSummary");
        group.MapGet("/options", () => Results.Ok(new { CapaTypes = IssueCapaTypes.All, Priorities = IssuePriorities.All, Statuses = IssueCapaStatus.All }))
            .WithName("GetIssueCapaOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIssueCapa");
        group.MapPost("", CreateAsync).WithName("CreateIssueCapa");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIssueCapa");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIssueCapa");
        group.MapPost("/{id}/complete", CompleteAsync).WithName("CompleteIssueCapa");
        group.MapPost("/{id}/tasks", AddTaskAsync).WithName("AddIssueCapaTask");
        group.MapPut("/{id}/tasks/{taskId}", SetTaskAsync).WithName("SetIssueCapaTask");
        group.MapDelete("/{id}/tasks/{taskId}", RemoveTaskAsync).WithName("RemoveIssueCapaTask");
        return group;
    }

    /// <param name="type">Corrective or Preventive.</param>
    /// <param name="record">Only this record's CAPAs (id).</param>
    internal static Task<IResult> SearchAsync(
        string? type, string? priority, string? status, string? owner, string? record, bool? overdue, string? search, int? page, int? pageSize,
        HttpContext context, IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = IssueTimes.Now();
            var (number, size) = IssuePage<IssueCapaSummary>.Normalize(page, pageSize);
            var (found, total) = await capas.PageAsync(
                new IssueCapaQuery(caller.ClientId, type, priority, status, owner, record, search, overdue == true, now), number, size, cancellationToken);
            return Results.Ok(new IssuePage<IssueCapaSummary>(found.Select(c => IssueCapaSummary.From(c, now)).ToList(), total, number, size));
        });

    internal static Task<IResult> CardsAsync(
        HttpContext context, IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = IssueTimes.Now();
            var all = await capas.StatusesAsync(caller.ClientId, cancellationToken);
            var pending = all.Where(c => !IssueCapaStatus.IsDone(c.Status)).ToList();
            return Results.Ok(new IssueCapaCards(
                all.Count, all.Count(c => c.Status == IssueCapaStatus.Open), all.Count(c => c.Status == IssueCapaStatus.InProgress),
                pending.Count(c => c.DueDate < now), pending.Count(c => c.DueDate >= now && c.DueDate < now.Date.AddDays(8)),
                all.Count(c => c.Status is IssueCapaStatus.Completed or IssueCapaStatus.Verified)));
        });

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await capas.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } capa ? Results.Ok(Response(capa)) : Results.NotFound());

    internal static Task<IResult> CreateAsync(
        SaveIssueCapaRequest request, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssuePeople people, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            IssueRootCause? rca = null;
            if (!string.IsNullOrWhiteSpace(request.RootCause))
            {
                rca = await FindRootCauseAsync(request.RootCause, rootCauses, caller, cancellationToken)
                      ?? throw PlatformException.NotFound($"RCA {request.RootCause.Trim()} doesn't exist.");
            }

            var record = await IssueRecordStore.RequireAsync(request.RelatedRecord ?? rca?.Record.RecordId, records, caller, cancellationToken);
            if (rca is not null && rca.Record.RecordId != record.Id)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["RootCause"] = [$"{rca.Number} belongs to {rca.Record.Number}, not {record.Number}"] });
            }

            IssueAccess.RequireActive(record);
            IssueAccess.RequireWork(caller, record);
            rca ??= await rootCauses.ForRecordAsync(record.Id, cancellationToken);
            var now = IssueTimes.Now();
            var capa = new IssueCapa
            {
                Record = IssueRecordRef.Of(record), RootCauseId = rca?.Id, RootCauseNumber = rca?.Number, Status = IssueCapaStatus.Open,
                ClientId = record.ClientId, TenantId = record.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(capa, request, true, people, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            // CAPA-100478, then CAPA-100478-2 …; a number taken by a concurrent create is skipped.
            var suffix = IssueNumbers.Suffix(record.Number);
            for (var attempt = 0; ; attempt++)
            {
                var count = await capas.CountForRecordAsync(record.Id, cancellationToken) + attempt;
                capa.Number = count == 0 ? $"CAPA-{suffix}" : $"CAPA-{suffix}-{count + 1}";
                try
                {
                    capa = await capas.CreateAsync(capa, cancellationToken);
                    break;
                }
                catch (Exception exception) when (IssueRecordStore.IsDuplicateKey(exception) && attempt < 5)
                {
                    capa.Id = null!;
                }
            }

            var read = record.UpdatedAt;
            IssueRecordStore.Advance(record, IssueStages.Capa);
            IssueHistory.Add(record, caller, now, "CAPA created", $"{capa.Number} ({capa.CapaType}) {capa.Title}, owner {capa.Owner}, due {capa.DueDate:dd MMM yyyy}");
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, capa.Id, $"{capa.Number} {capa.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/capas/{capa.Id}", Response(capa));
        });

    internal static Task<IResult> UpdateAsync(
        string id, SaveIssueCapaRequest request, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssuePeople people, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await capas.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } capa)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(capa.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, capa.Owner);
            IssueAccess.RequireActive(record);
            if (!string.IsNullOrWhiteSpace(request.RootCause))
            {
                var rca = await FindRootCauseAsync(request.RootCause, rootCauses, caller, cancellationToken);
                if (rca is null || rca.Record.RecordId != record.Id)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["RootCause"] = [$"Choose the RCA of {record.Number}"] });
                }

                (capa.RootCauseId, capa.RootCauseNumber) = (rca.Id, rca.Number);
            }

            var now = IssueTimes.Now();
            var before = capa.Status;
            if (await ApplyAsync(capa, request, false, people, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (capa.Status != before && capa.Status is IssueCapaStatus.Completed or IssueCapaStatus.Verified && capa.CompletedBy is null) capa.CompletedBy = caller.Actor.Name;
            capa.UpdatedAt = now;
            capa.UpdatedBy = caller.Actor.Name;
            await capas.UpdateAsync(capa.Id, capa, cancellationToken);
            if (capa.Status != before)
            {
                var read = record.UpdatedAt;
                IssueHistory.Add(record, caller, now, $"CAPA {capa.Status!.ToLowerInvariant()}", capa.Number);
                await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, capa.Id, $"{capa.Number} {capa.Title}", EventAction.Updated, cancellationToken);
            return Results.Ok(Response(capa));
        });

    internal static Task<IResult> CompleteAsync(
        string id, CompleteIssueCapaRequest? request, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, IssuePeople people, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        UpdateAsync(id, new SaveIssueCapaRequest(null, null, null, null, null, null, Status: IssueCapaStatus.Completed, CompletionNotes: request?.Notes),
            context, records, rootCauses, capas, people, currentUser, access, eventLogger, cancellationToken);

    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, IssueRecordRepository records, IssueCapaRepository capas, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await capas.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } capa)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(capa.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, capa.Owner);
            IssueAccess.RequireActive(record);
            var now = IssueTimes.Now();
            capa.IsDeleted = true;
            capa.UpdatedAt = now;
            capa.UpdatedBy = caller.Actor.Name;
            await capas.UpdateAsync(capa.Id, capa, cancellationToken);
            var read = record.UpdatedAt;
            IssueHistory.Add(record, caller, now, "CAPA deleted", capa.Number);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, capa.Id, $"{capa.Number} {capa.Title}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    // ----- Actions & Tasks: each change is made on its own, so two people ticking tasks don't undo one another -----

    public const int MaxTasks = 50;

    internal static Task<IResult> AddTaskAsync(
        string id, AddIssueCapaTaskRequest request, HttpContext context, IssueRecordRepository records, IssueCapaRepository capas, IssuePeople people,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        TaskAsync(id, null, context, records, capas, currentUser, access, cancellationToken, async (caller, capa, _, now) =>
        {
            var errors = new Dictionary<string, string[]>();
            var label = IssueText.Clean(request.Label, 300, "Label", "Task", true, errors);
            var owner = string.IsNullOrWhiteSpace(request.Owner) ? capa.Owner : await people.ResolveAsync(request.Owner, "Owner", "Owner", errors, cancellationToken);
            if (errors.Count > 0) return (Results.ValidationProblem(errors), null);
            var task = new IssueCapaTask { Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), Label = label!, Owner = owner! };
            return await capas.AddTaskAsync(capa.Id, task, MaxTasks, now, caller.Actor.Name, cancellationToken)
                ? (null, $"Task \"{label}\" added")
                : (Results.Conflict(new { message = $"A CAPA has at most {MaxTasks} tasks." }), null);
        });

    /// <summary>Ticks a task off (or on again): also its own owner may.</summary>
    internal static Task<IResult> SetTaskAsync(
        string id, string taskId, SetIssueCapaTaskRequest request, HttpContext context, IssueRecordRepository records, IssueCapaRepository capas,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        TaskAsync(id, taskId, context, records, capas, currentUser, access, cancellationToken, async (caller, capa, task, now) =>
            (null, await capas.SetTaskDoneAsync(capa.Id, taskId, request.Done, now, caller.Actor.Name, cancellationToken)
                ? $"Task \"{task!.Label}\" {(request.Done ? "completed" : "reopened")}" : null));

    internal static Task<IResult> RemoveTaskAsync(
        string id, string taskId, HttpContext context, IssueRecordRepository records, IssueCapaRepository capas, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        TaskAsync(id, taskId, context, records, capas, currentUser, access, cancellationToken, async (caller, capa, task, now) =>
            (null, await capas.RemoveTaskAsync(capa.Id, taskId, now, caller.Actor.Name, cancellationToken) ? $"Task \"{task!.Label}\" removed" : null), ownerMay: false);

    /// <summary>Checks who and what, runs <paramref name="change"/> and writes what was done (if anything) to the record's history.</summary>
    private static Task<IResult> TaskAsync(
        string id, string? taskId, HttpContext context, IssueRecordRepository records, IssueCapaRepository capas, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken,
        Func<PlatformCaller, IssueCapa, IssueCapaTask?, DateTime, Task<(IResult? Refused, string? Done)>> change, bool ownerMay = true) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var capa = await capas.GetVisibleAsync(id, caller.ClientId, cancellationToken);
            var task = capa?.Tasks.FirstOrDefault(t => t.Id == taskId);
            if (capa is null || (taskId is not null && task is null))
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(capa.Record.RecordId, records, caller, cancellationToken);
            if (!(ownerMay && IssueAccess.Is(caller, task?.Owner))) IssueAccess.RequireWork(caller, record, capa.Owner);
            IssueAccess.RequireActive(record);
            if (capa.Status is IssueCapaStatus.Verified or IssueCapaStatus.Cancelled) throw PlatformException.Conflict($"{capa.Number} is {capa.Status.ToLowerInvariant()}.");
            var now = IssueTimes.Now();
            var (refused, done) = await change(caller, capa, task, now);
            if (refused is not null) return refused;
            if (done is not null)
            {
                await records.AddHistoryAsync(record.Id, new IssueHistoryEntry { At = now, By = caller.Actor.Name, Action = done, Note = capa.Number }, cancellationToken);
            }

            return await capas.GetVisibleAsync(capa.Id, caller.ClientId, cancellationToken) is { } saved ? Results.Ok(Response(saved)) : Results.NotFound();
        });

    private static async Task<IssueRootCause?> FindRootCauseAsync(string idOrNumber, IssueRootCauseRepository rootCauses, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var value = idOrNumber.Trim();
        if (await rootCauses.GetVisibleAsync(value, caller.ClientId, cancellationToken) is { } byId) return byId;
        var (found, _) = await rootCauses.PageAsync(caller.ClientId, null, null, null, value, 1, 5, cancellationToken);
        return found.FirstOrDefault(r => r.Number.Equals(value, StringComparison.OrdinalIgnoreCase));
    }

    private static IssueCapaResponse Response(IssueCapa c) => new(IssueCapaSummary.From(c, DateTime.UtcNow), c.Description, c.CompletionNotes, c.CompletedBy, c.Tasks);

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        IssueCapa capa, SaveIssueCapaRequest request, bool isNew, IssuePeople people, DateTime now, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var title = isNew || request.Title is not null ? IssueText.Clean(request.Title, 200, "Title", "Title / Summary", true, errors) : capa.Title;
        var type = isNew || request.CapaType is not null ? IssueText.OneOf(request.CapaType, IssueCapaTypes.All, "CapaType", "CAPA Type", true, errors) : capa.CapaType;
        var priority = isNew || request.Priority is not null ? IssueText.OneOf(request.Priority, IssuePriorities.All, "Priority", "Priority", true, errors) : capa.Priority;
        var owner = isNew || request.Owner is not null ? await people.ResolveAsync(request.Owner, "Owner", "Owner", errors, cancellationToken) : capa.Owner;
        var due = request.DueDate is { } given ? DateTime.SpecifyKind(given, given.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : given.Kind).ToUniversalTime() : (DateTime?)null;
        if (due is { TimeOfDay.Ticks: 0 } day) due = day.AddDays(1).AddMilliseconds(-1);
        if (isNew && due is null) errors["DueDate"] = ["Due Date is required"];
        else if (isNew && due < now.Date) errors["DueDate"] = ["Due Date can't be in the past"];
        var description = IssueText.Clean(request.Description, 4000, "Description", "Description", false, errors);
        var notes = IssueText.Clean(request.CompletionNotes, 4000, "CompletionNotes", "Completion notes", false, errors);
        var status = isNew || request.Status is null ? capa.Status : IssueText.OneOf(request.Status, IssueCapaStatus.All, "Status", "Status", true, errors);
        if (errors.Count > 0)
        {
            return errors;
        }

        capa.Title = title!;
        capa.CapaType = type!;
        capa.Priority = priority!;
        capa.Owner = owner!;
        if (due is { } dueDate) capa.DueDate = dueDate;
        if (isNew || request.Description is not null) capa.Description = description;
        if (request.CompletionNotes is not null) capa.CompletionNotes = notes;
        capa.Status = status;
        capa.CompletedAt = status is IssueCapaStatus.Completed or IssueCapaStatus.Verified ? capa.CompletedAt ?? now : null;
        if (capa.CompletedAt is null) capa.CompletedBy = null;
        return errors;
    }
}
