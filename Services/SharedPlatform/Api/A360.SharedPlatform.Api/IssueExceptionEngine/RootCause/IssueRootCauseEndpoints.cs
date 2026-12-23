using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.RootCause;

public sealed record IssueFishboneBranchRequest(string? Category, List<string>? Causes);

public sealed record IssueWhyRequest(string? Question, string? Answer);

/// <summary>The New RCA form plus the RCA Analysis, 5 Whys and Contributing Factors tabs. On update, fields left out keep their value.</summary>
/// <param name="RelatedRecord">Record id or number.</param>
/// <param name="Owner">RCA Owner: an active user.</param>
/// <param name="Whys">The 5 whys as question and answer (instead of <see cref="FiveWhys"/>).</param>
/// <param name="Status">Open, In Progress (default), Under Review or Completed.</param>
public sealed record SaveIssueRootCauseRequest(
    string? RelatedRecord, string? Owner, string? Status, string? RootCause, List<string>? FiveWhys = null, List<IssueFishboneBranchRequest>? Fishbone = null,
    List<string>? ContributingFactors = null, List<IssueWhyRequest>? Whys = null, string? Downtime = null, string? ProductionImpact = null, string? RecurrenceRisk = null);

public sealed record IssueRootCauseSummary(
    string Id, string Number, IssueRecordRef Record, IssuePerson Owner, string Status, string RootCause, DateTime? CreatedAt, DateTime? CompletedAt,
    DateTime? UpdatedAt)
{
    public static IssueRootCauseSummary From(IssueRootCause r) => new(
        r.Id, r.Number, r.Record, r.Owner, r.Status ?? IssueRootCauseStatus.InProgress, r.RootCauseText, r.CreatedAt, r.CompletedAt, r.UpdatedAt ?? r.CreatedAt);
}

/// <param name="Capas">CAPAs raised from this RCA.</param>
public sealed record IssueRootCauseResponse(
    IssueRootCauseSummary RootCause, IReadOnlyList<string> FiveWhys, IReadOnlyList<IssueFishboneBranch> Fishbone, IReadOnlyList<string> ContributingFactors,
    IReadOnlyList<IssueCapa> Capas, IReadOnlyList<IssueWhy> Whys, string? Downtime, string? ProductionImpact, string? RecurrenceRisk);

public sealed record IssueRootCauseCards(int TotalRcas, int Completed, int InProgress, int UnderReview, int Open);

/// <summary>
/// Root Cause (RCA): the underlying cause of a record, with the 5 whys, cause &amp; effect (fishbone) and contributing
/// factors. One RCA per record; creating it moves the record to the Root Cause stage.
/// </summary>
public static class IssueRootCauseEndpoints
{
    private const string EntityName = "IssueRootCause";

    public static RouteGroupBuilder MapIssueRootCauseEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/issue-exception-engine/root-causes").WithTags("Issue & Exception Engine · Root Cause (RCA)");
        group.MapGet("", SearchAsync).WithName("GetIssueRootCauses");
        group.MapGet("/summary", CardsAsync).WithName("GetIssueRootCauseSummary");
        group.MapGet("/options", () => Results.Ok(new
        {
            Statuses = IssueRootCauseStatus.All, FishboneCategories = IssueFishboneCategories.All, RecordTypes = IssueTypes.All, Priorities = IssuePriorities.All
        })).WithName("GetIssueRootCauseOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetIssueRootCause");
        group.MapPost("", CreateAsync).WithName("CreateIssueRootCause");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIssueRootCause");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIssueRootCause");
        return group;
    }

    internal static Task<IResult> SearchAsync(
        string? type, string? priority, string? status, string? search, int? page, int? pageSize, HttpContext context, IssueRootCauseRepository rootCauses,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (number, size) = IssuePage<IssueRootCauseSummary>.Normalize(page, pageSize);
            var (found, total) = await rootCauses.PageAsync(caller.ClientId, type, priority, status, search, number, size, cancellationToken);
            return Results.Ok(new IssuePage<IssueRootCauseSummary>(found.Select(IssueRootCauseSummary.From).ToList(), total, number, size));
        });

    internal static Task<IResult> CardsAsync(
        HttpContext context, IssueRootCauseRepository rootCauses, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var counts = await rootCauses.CountByStatusAsync(caller.ClientId, cancellationToken);
            int Count(string status) => counts.GetValueOrDefault(status);
            return Results.Ok(new IssueRootCauseCards(counts.Values.Sum(), Count(IssueRootCauseStatus.Completed), Count(IssueRootCauseStatus.InProgress),
                Count(IssueRootCauseStatus.UnderReview), Count(IssueRootCauseStatus.Open)));
        });

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, IssueRootCauseRepository rootCauses, IssueCapaRepository capas, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await rootCauses.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } rca
                ? Results.Ok(await ResponseAsync(rca, capas, cancellationToken))
                : Results.NotFound());

    internal static Task<IResult> CreateAsync(
        SaveIssueRootCauseRequest request, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        IssuePeople people, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = await IssueRecordStore.RequireAsync(request.RelatedRecord, records, caller, cancellationToken);
            IssueAccess.RequireActive(record);
            IssueAccess.RequireWork(caller, record);
            if (await rootCauses.ForRecordAsync(record.Id, cancellationToken) is { } existing)
            {
                return Results.Conflict(new { message = $"{record.Number} already has {existing.Number}; update it instead." });
            }

            var now = IssueTimes.Now();
            var rca = new IssueRootCause
            {
                Number = $"RCA-{IssueNumbers.Suffix(record.Number)}", Record = IssueRecordRef.Of(record), Status = IssueRootCauseStatus.InProgress,
                ClientId = record.ClientId, TenantId = record.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(rca, request, true, people, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            try
            {
                rca = await rootCauses.CreateAsync(rca, cancellationToken);
            }
            catch (Exception exception) when (IssueRecordStore.IsDuplicateKey(exception))
            {
                return Results.Conflict(new { message = $"{record.Number} already has an RCA." });
            }

            var read = record.UpdatedAt;
            IssueRecordStore.Advance(record, IssueStages.RootCause);
            IssueHistory.Add(record, caller, now, "RCA created", $"{rca.Number} by {rca.Owner}");
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, rca.Id, $"{rca.Number} {record.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/issue-exception-engine/root-causes/{rca.Id}", await ResponseAsync(rca, capas, cancellationToken));
        });

    internal static Task<IResult> UpdateAsync(
        string id, SaveIssueRootCauseRequest request, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses,
        IssueCapaRepository capas, IssuePeople people, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rootCauses.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rca)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(rca.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, rca.Owner);
            IssueAccess.RequireActive(record);
            var now = IssueTimes.Now();
            var before = rca.Status;
            if (await ApplyAsync(rca, request, false, people, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            rca.UpdatedAt = now;
            rca.UpdatedBy = caller.Actor.Name;
            await rootCauses.UpdateAsync(rca.Id, rca, cancellationToken);
            if (rca.Status != before)
            {
                var read = record.UpdatedAt;
                IssueHistory.Add(record, caller, now, $"RCA {rca.Status!.ToLowerInvariant()}", rca.Number);
                await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, rca.Id, $"{rca.Number} {record.Title}", EventAction.Updated, cancellationToken);
            return Results.Ok(await ResponseAsync(rca, capas, cancellationToken));
        });

    /// <summary>Deletes the RCA; CAPAs raised from it stay with the record (their RCA link is dropped).</summary>
    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, IssueRecordRepository records, IssueRootCauseRepository rootCauses, IssueCapaRepository capas,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rootCauses.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rca)
            {
                return Results.NotFound();
            }

            var record = await IssueRecordStore.RequireAsync(rca.Record.RecordId, records, caller, cancellationToken);
            IssueAccess.RequireWork(caller, record, rca.Owner);
            IssueAccess.RequireActive(record);
            var now = IssueTimes.Now();
            rca.IsDeleted = true;
            rca.UpdatedAt = now;
            rca.UpdatedBy = caller.Actor.Name;
            await rootCauses.UpdateAsync(rca.Id, rca, cancellationToken);
            await capas.UnlinkRootCauseAsync(rca.Id, cancellationToken);
            var read = record.UpdatedAt;
            IssueHistory.Add(record, caller, now, "RCA deleted", rca.Number);
            await IssueRecordStore.SaveAsync(record, read, caller, now, records, cancellationToken);
            await eventLogger.LogAsync(EntityName, rca.Id, $"{rca.Number} {record.Title}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static async Task<IssueRootCauseResponse> ResponseAsync(IssueRootCause rca, IssueCapaRepository capas, CancellationToken cancellationToken) =>
        new(IssueRootCauseSummary.From(rca), rca.FiveWhys, rca.Fishbone, rca.ContributingFactors,
            (await capas.ForRecordAsync(rca.Record.RecordId, cancellationToken)).Where(c => c.RootCauseId == rca.Id).ToList(),
            rca.Whys, rca.Downtime, rca.ProductionImpact, rca.RecurrenceRisk);

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        IssueRootCause rca, SaveIssueRootCauseRequest request, bool isNew, IssuePeople people, DateTime now, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var owner = isNew || request.Owner is not null ? await people.ResolveAsync(request.Owner, "Owner", "RCA Owner", errors, cancellationToken) : rca.Owner;
        var status = request.Status is null ? rca.Status : IssueText.OneOf(request.Status, IssueRootCauseStatus.All, "Status", "Status", true, errors);
        var text = isNew || request.RootCause is not null ? IssueText.Clean(request.RootCause, 4000, "RootCause", "Root Cause", true, errors) : rca.RootCauseText;
        List<IssueFishboneBranch>? fishbone = null;
        if (request.Fishbone is not null)
        {
            fishbone = [];
            foreach (var branch in request.Fishbone)
            {
                var category = IssueFishboneCategories.All.FirstOrDefault(c => c.Equals(branch.Category?.Trim(), StringComparison.OrdinalIgnoreCase)
                                                                               || c.StartsWith((branch.Category?.Trim() ?? "?") + " ", StringComparison.OrdinalIgnoreCase));
                if (category is null)
                {
                    errors["Fishbone"] = [$"Fishbone categories are {string.Join(", ", IssueFishboneCategories.All)}"];
                    break;
                }

                if (fishbone.FirstOrDefault(b => b.Category == category) is { } same) same.Causes.AddRange(IssueText.Lines(branch.Causes, 20, 300));
                else fishbone.Add(new IssueFishboneBranch { Category = category, Causes = IssueText.Lines(branch.Causes, 20, 300) });
            }
        }

        var whys = request.Whys?.Where(w => !string.IsNullOrWhiteSpace(w.Question) || !string.IsNullOrWhiteSpace(w.Answer)).Take(10)
            .Select(w => new IssueWhy { Question = w.Question?.Trim() ?? "", Answer = w.Answer?.Trim() ?? "" }).ToList();
        if (whys?.Any(w => w.Question.Length == 0 || w.Answer.Length == 0) == true) errors["Whys"] = ["Every why needs a question and an answer"];
        else if (whys?.Any(w => w.Question.Length > 500 || w.Answer.Length > 500) == true) errors["Whys"] = ["A question and an answer are at most 500 characters each"];
        var downtime = IssueText.Clean(request.Downtime, 100, "Downtime", "Downtime", false, errors);
        var impact = IssueText.Clean(request.ProductionImpact, 200, "ProductionImpact", "Production Impact", false, errors);
        var risk = IssueText.Clean(request.RecurrenceRisk, 100, "RecurrenceRisk", "Recurrence Risk", false, errors);
        if (errors.Count > 0)
        {
            return errors;
        }

        if (request.Downtime is not null) rca.Downtime = downtime;
        if (request.ProductionImpact is not null) rca.ProductionImpact = impact;
        if (request.RecurrenceRisk is not null) rca.RecurrenceRisk = risk;
        rca.Owner = owner!;
        rca.Status = status;
        rca.RootCauseText = text!;
        if (whys is not null)
        {
            rca.Whys = whys;
            rca.FiveWhys = whys.Select(w => $"{w.Question} {w.Answer}").ToList();
        }
        else if (isNew || request.FiveWhys is not null)
        {
            rca.FiveWhys = IssueText.Lines(request.FiveWhys, 10, 500);
            rca.Whys = [];
        }
        if (fishbone is not null) rca.Fishbone = fishbone.Where(b => b.Causes.Count > 0).ToList();
        if (isNew || request.ContributingFactors is not null) rca.ContributingFactors = IssueText.Lines(request.ContributingFactors, 30, 300);
        rca.CompletedAt = rca.Status == IssueRootCauseStatus.Completed ? rca.CompletedAt ?? now : null;
        return errors;
    }
}
