using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.ReusableAcrossModules;

public sealed record SaveChecklistBindingRequest(
    string? Module, string? Context, string? AssetCategory, string? TemplateCode, bool? Mandatory, bool? MustPass, bool? Active, string? Notes);

public sealed record ChecklistBindingResponse(
    string Id, string Module, string Context, string? AssetCategory, string TemplateId, string TemplateCode, string? TemplateName,
    int? TemplateVersion, bool Mandatory, bool MustPass, bool Active, string? Notes)
{
    public static ChecklistBindingResponse From(ChecklistBinding b, ChecklistTemplate? template) => new(
        b.Id, b.Module, b.Context, b.AssetCategory, b.TemplateId, b.TemplateCode, template?.Name, template?.PublishedVersion, b.Mandatory, b.MustPass,
        b.Active, b.Notes);
}

/// <summary>Start by <see cref="TemplateCode"/>, or by <see cref="Module"/> + <see cref="Context"/> (+ asset category) through a link.</summary>
public sealed record StartChecklistRequest(
    string? TemplateCode, string? Module, string? Context, string? AssetCategory, string? RecordType, string? SourceId, string? SourceNumber,
    string? AssetId, string? AssetCode, string? Title, string? Link, string? AssignedTo, DateTime? DueAt, string? StartedFor);

public sealed record SaveChecklistAnswersRequest(List<ChecklistAnswer>? Answers, long? Revision);

public sealed record SubmitChecklistRequest(List<ChecklistAnswer>? Answers, string? Remarks, string? SignatureMediaId, long? Revision);

public sealed record CancelChecklistRequest(string? Reason);

public sealed record CompleteFollowUpRequest(string? Reference);

public sealed record ChecklistRunSummary(
    string Id, string Number, string TemplateCode, string TemplateName, int Version, string? SourceModule, string? Context, string? RecordType,
    string? SourceId, string? SourceNumber, string? AssetId, string? AssetCode, string? Title, string? AssignedTo, DateTime? DueAt, string Status,
    string? Result, double? Score, int Answered, int Total, int FailedCount, int CriticalFailedCount, int PendingFollowUps, string? StartedBy,
    DateTime StartedAt, DateTime? CompletedAt, long Revision)
{
    public static ChecklistRunSummary From(ChecklistRun r) => new(
        r.Id, r.Number, r.TemplateCode, r.TemplateName, r.Version, r.SourceModule, r.Context, r.RecordType, r.SourceId, r.SourceNumber, r.AssetId,
        r.AssetCode, r.Title, r.AssignedTo, r.DueAt, r.Status ?? ChecklistRunStatus.InProgress, r.Result, r.Score,
        r.Items.Count(i => i.Outcome is not null), r.Items.Count, r.Status == ChecklistRunStatus.Completed ? r.FailedCount : r.Items.Count(i => i.Outcome == ChecklistItemOutcomes.Fail),
        r.CriticalFailedCount, r.FollowUps.Count(f => f.Status == ChecklistFollowUpStatus.Pending), r.StartedBy, r.StartedAt, r.CompletedAt, r.Revision);
}

public sealed record ChecklistRunResponse(
    ChecklistRunSummary Checklist, ChecklistSettings Settings, string? Link, IReadOnlyList<ChecklistRunSection> Sections, ChecklistSignature? Signature,
    IReadOnlyList<ChecklistFollowUp> FollowUps, string? Remarks, string? CompletedBy, bool CanFill, bool Created)
{
    public static ChecklistRunResponse From(ChecklistRun r, bool canFill, bool created = false) => new(
        ChecklistRunSummary.From(r), r.Settings, r.Link,
        r.Items.GroupBy(i => (i.SectionKey, i.SectionTitle)).Select(g => new ChecklistRunSection(g.Key.SectionKey, g.Key.SectionTitle, g.ToList())).ToList(),
        r.Signature, r.FollowUps, r.Remarks, r.CompletedBy, canFill && r.Status == ChecklistRunStatus.InProgress, created);
}

public sealed record ChecklistRunSection(string Key, string Title, IReadOnlyList<ChecklistRunItem> Items);

/// <summary>
/// Reusable across modules: links that say which template each module uses at each point of its process, and the
/// checklists filled in for module records. Any module (a person or the module itself with a service token) starts a
/// checklist by template code or by its process point, and reads the result back by its record.
/// Links need the Shared Platform Services permission; filling in needs to be the starter, the assignee, or a manager.
/// </summary>
public static class ChecklistReuseEndpoints
{
    private const string BindingEntity = "ChecklistBinding";
    private const string RunEntity = "Checklist";

    public static void MapChecklistReuseEndpoints(this IEndpointRouteBuilder routes)
    {
        var links = routes.MapGroup("/api/checklist-engine/bindings").WithTags("Checklist Engine · Reusable across modules");
        links.MapGet("", SearchBindingsAsync).WithName("GetChecklistBindings");
        links.MapGet("/resolve", ResolveAsync).WithName("ResolveChecklistBinding");
        links.MapPost("", CreateBindingAsync).WithName("CreateChecklistBinding");
        links.MapPut("/{id}", UpdateBindingAsync).WithName("UpdateChecklistBinding");
        links.MapDelete("/{id}", DeleteBindingAsync).WithName("DeleteChecklistBinding");

        var checklists = routes.MapGroup("/api/checklist-engine/checklists").WithTags("Checklist Engine · Reusable across modules");
        checklists.MapGet("", SearchRunsAsync).WithName("GetChecklists");
        checklists.MapGet("/mine", MineAsync).WithName("GetMyChecklists");
        checklists.MapGet("/by-source", BySourceAsync).WithName("GetChecklistsBySource");
        checklists.MapGet("/follow-ups", FollowUpsAsync).WithName("GetChecklistFollowUps");
        checklists.MapGet("/{id}", GetRunAsync).WithName("GetChecklist");
        checklists.MapPost("", StartAsync).WithName("StartChecklist");
        checklists.MapPut("/{id}/answers", SaveAnswersAsync).WithName("SaveChecklistAnswers");
        checklists.MapPost("/{id}/submit", SubmitAsync).WithName("SubmitChecklist");
        checklists.MapPost("/{id}/cancel", CancelAsync).WithName("CancelChecklist");
        checklists.MapPost("/{id}/follow-ups/{itemKey}/done", CompleteFollowUpAsync).WithName("CompleteChecklistFollowUp");
    }

    // ----- Links: module + process point (+ asset category) → template -----

    private static Task<IResult> SearchBindingsAsync(
        string? module, string? context, string? templateCode, HttpContext context2, ChecklistBindingRepository bindings, ChecklistTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context2, currentUser, access, cancellationToken, async caller =>
        {
            var found = await bindings.SearchAsync(caller.ClientId, module, context, templateCode, cancellationToken);
            var byId = new Dictionary<string, ChecklistTemplate?>();
            var result = new List<ChecklistBindingResponse>();
            foreach (var binding in found)
            {
                if (!byId.TryGetValue(binding.TemplateId, out var template))
                {
                    byId[binding.TemplateId] = template = await templates.GetVisibleAsync(binding.TemplateId, caller.ClientId, cancellationToken);
                }

                result.Add(ChecklistBindingResponse.From(binding, template));
            }

            return Results.Ok(result);
        });

    /// <summary>Which checklist a module must use here (404 when none is linked).</summary>
    private static Task<IResult> ResolveAsync(
        string? module, string? context, string? assetCategory, HttpContext httpContext, ChecklistBindingRepository bindings, ChecklistTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(context))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Context"] = ["module and context are required"] });
            }

            return await bindings.ResolveAsync(module, context, assetCategory, caller.ClientId, cancellationToken) is { } binding
                ? Results.Ok(ChecklistBindingResponse.From(binding, await templates.GetVisibleAsync(binding.TemplateId, caller.ClientId, cancellationToken)))
                : Results.NotFound(new { message = $"No checklist is linked to {module} › {context}." });
        });

    private static Task<IResult> CreateBindingAsync(
        SaveChecklistBindingRequest request, HttpContext context, ChecklistBindingRepository bindings, ChecklistTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var binding = new ChecklistBinding
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            var (errors, template) = await ApplyBindingAsync(binding, request, bindings, templates, caller, null, cancellationToken);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            binding = await bindings.CreateAsync(binding, cancellationToken);
            await eventLogger.LogAsync(BindingEntity, binding.Id, Describe(binding), EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/bindings/{binding.Id}", ChecklistBindingResponse.From(binding, template));
        }, A360Actions.Create);

    private static Task<IResult> UpdateBindingAsync(
        string id, SaveChecklistBindingRequest request, HttpContext context, ChecklistBindingRepository bindings, ChecklistTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await bindings.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } binding || (binding.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var (errors, template) = await ApplyBindingAsync(binding, request, bindings, templates, caller, binding.Id, cancellationToken);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            binding.UpdatedAt = DateTime.UtcNow;
            binding.UpdatedBy = caller.Actor.Name;
            await bindings.UpdateAsync(binding.Id, binding, cancellationToken);
            await eventLogger.LogAsync(BindingEntity, binding.Id, Describe(binding), EventAction.Updated, cancellationToken);
            return Results.Ok(ChecklistBindingResponse.From(binding, template));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteBindingAsync(
        string id, HttpContext context, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await bindings.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } binding || (binding.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            binding.IsDeleted = true;
            binding.Active = false;
            binding.UpdatedAt = DateTime.UtcNow;
            binding.UpdatedBy = caller.Actor.Name;
            await bindings.UpdateAsync(binding.Id, binding, cancellationToken);
            await eventLogger.LogAsync(BindingEntity, binding.Id, Describe(binding), EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<(Dictionary<string, string[]> Errors, ChecklistTemplate? Template)> ApplyBindingAsync(
        ChecklistBinding binding, SaveChecklistBindingRequest request, ChecklistBindingRepository bindings, ChecklistTemplateRepository templates,
        PlatformCaller caller, string? exceptId, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Module) || request.Module.Length > 100) errors["Module"] = ["Module is required (at most 100 characters)"];
        if (string.IsNullOrWhiteSpace(request.Context) || request.Context.Length > 100) errors["Context"] = ["Context (the point in the module's process) is required"];
        ChecklistTemplate? template = null;
        if (string.IsNullOrWhiteSpace(request.TemplateCode))
        {
            errors["TemplateCode"] = ["TemplateCode is required"];
        }
        else if ((template = await templates.GetByCodeAsync(request.TemplateCode, caller.ClientId, cancellationToken)) is null)
        {
            errors["TemplateCode"] = [$"There is no template {request.TemplateCode.Trim()}"];
        }
        else if (template.Status == ChecklistTemplateStatus.Archived)
        {
            errors["TemplateCode"] = [$"Template {template.Code} is archived"];
        }
        else if (!string.IsNullOrWhiteSpace(request.Module) && template.Modules.Count > 0
                 && !template.Modules.Contains(request.Module.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["TemplateCode"] = [$"Template {template.Code} is meant for {string.Join(", ", template.Modules)}, not {request.Module.Trim()}"];
        }

        if (errors.Count > 0)
        {
            return (errors, template);
        }

        binding.Module = request.Module!.Trim();
        binding.Context = request.Context!.Trim();
        binding.AssetCategory = string.IsNullOrWhiteSpace(request.AssetCategory) ? null : request.AssetCategory.Trim();
        binding.TemplateId = template!.Id;
        binding.TemplateCode = template.Code;
        binding.Mandatory = request.Mandatory ?? binding.Mandatory;
        binding.MustPass = request.MustPass ?? binding.MustPass;
        binding.Active = request.Active ?? binding.Active;
        binding.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (await bindings.DuplicateAsync(binding, exceptId, cancellationToken))
        {
            errors["Context"] = [$"{binding.Module} › {binding.Context}" + (binding.AssetCategory is null ? "" : $" ({binding.AssetCategory})") + " already has a checklist linked"];
        }

        return (errors, template);
    }

    private static string Describe(ChecklistBinding b) =>
        $"{b.Module} › {b.Context}" + (b.AssetCategory is null ? "" : $" ({b.AssetCategory})") + $" → {b.TemplateCode}";

    // ----- Checklists filled in for module records -----

    private static Task<IResult> SearchRunsAsync(
        string? status, string? result, string? templateCode, string? module, string? context, string? assetId, string? search, int? limit,
        HttpContext httpContext, ChecklistRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await runs.SearchAsync(new ChecklistRunQuery(caller.ClientId, status, result, templateCode, module, context, null, assetId, search,
                Limit: limit ?? 200), cancellationToken)).Select(ChecklistRunSummary.From)), A360Actions.View);

    /// <summary>Checklists I started or that are assigned to me (in progress by default; status=any for all).</summary>
    private static Task<IResult> MineAsync(
        string? status, string? search, int? limit, HttpContext httpContext, ChecklistRunRepository runs, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            var wanted = string.Equals(status, "any", StringComparison.OrdinalIgnoreCase) ? null : status ?? ChecklistRunStatus.InProgress;
            return Results.Ok((await runs.SearchAsync(new ChecklistRunQuery(caller.ClientId, wanted, Search: search, ParticipantKeys: caller.Actor.Keys,
                Limit: limit ?? 200), cancellationToken)).Select(ChecklistRunSummary.From));
        });

    /// <summary>A module's record → its checklists, newest first (how a module reads the result).</summary>
    private static Task<IResult> BySourceAsync(
        string? module, string? sourceId, HttpContext httpContext, ChecklistRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(sourceId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["SourceId"] = ["module and sourceId are required"] });
            }

            var found = await runs.SearchAsync(new ChecklistRunQuery(caller.ClientId, SourceModule: module, SourceId: sourceId, Limit: 50), cancellationToken);
            if (!caller.Allows(A360Actions.View))
            {
                found = found.Where(r => ChecklistRunner.CanFill(r, caller.Actor, false)).ToList();
            }

            return Results.Ok(found.Select(ChecklistRunSummary.From));
        });

    /// <summary>Failed items still waiting for their follow-up (issue, work order, asset hold), for the module that handles them.</summary>
    private static Task<IResult> FollowUpsAsync(
        string? action, string? module, HttpContext httpContext, ChecklistRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            var found = await runs.SearchAsync(new ChecklistRunQuery(caller.ClientId, SourceModule: module, PendingFollowUpsOnly: true, Limit: 500), cancellationToken);
            return Results.Ok(found.SelectMany(r => r.FollowUps
                .Where(f => f.Status == ChecklistFollowUpStatus.Pending && (action is null || f.Action.Equals(action.Trim(), StringComparison.OrdinalIgnoreCase)))
                .Select(f => new
                {
                    ChecklistId = r.Id, r.Number, r.SourceModule, r.Context, r.SourceId, r.SourceNumber, r.AssetId, r.AssetCode,
                    f.ItemKey, f.ItemText, f.Action, f.Critical,
                    r.Items.FirstOrDefault(i => i.Key == f.ItemKey)?.Remarks, r.CompletedAt, r.CompletedBy
                })));
        }, A360Actions.View);

    private static Task<IResult> GetRunAsync(
        string id, HttpContext httpContext, ChecklistRunRepository runs, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (await runs.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } run)
            {
                return Results.NotFound();
            }

            var canFill = ChecklistRunner.CanFill(run, caller.Actor, caller.Allows(A360Actions.Edit));
            return canFill || caller.Allows(A360Actions.View) ? Results.Ok(ChecklistRunResponse.From(run, canFill)) : Results.NotFound();
        });

    private static Task<IResult> StartAsync(
        StartChecklistRequest request, HttpContext httpContext, ChecklistRunner runner, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (!caller.Actor.IsService && !string.IsNullOrWhiteSpace(request.StartedFor))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["StartedFor"] = ["Only another module may start a checklist for someone else"] });
            }

            if (request.Title?.Length > 300)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Title"] = ["Title is at most 300 characters"] });
            }

            var result = await runner.StartAsync(new StartChecklistCommand(
                request.TemplateCode, request.Module, request.Context, request.AssetCategory, request.RecordType, request.SourceId, request.SourceNumber,
                request.AssetId, request.AssetCode, request.Title, request.Link, request.AssignedTo, request.DueAt, request.StartedFor, caller.ClientId,
                caller.TenantId), caller.Actor, cancellationToken);
            if (result.Created)
            {
                await eventLogger.LogAsync(RunEntity, result.Run.Id, $"{result.Run.Number} {result.Run.TemplateName}", EventAction.Created, cancellationToken);
            }

            var response = ChecklistRunResponse.From(result.Run, ChecklistRunner.CanFill(result.Run, caller.Actor, caller.Allows(A360Actions.Edit)), result.Created);
            return result.Created ? Results.Created($"/api/checklist-engine/checklists/{result.Run.Id}", response) : Results.Ok(response);
        });

    private static Task<IResult> SaveAnswersAsync(
        string id, SaveChecklistAnswersRequest request, HttpContext httpContext, ChecklistRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (request.Answers is not { Count: > 0 })
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Answers"] = ["Send at least one answer"] });
            }

            var canManage = caller.Allows(A360Actions.Edit);
            var run = await runner.SaveAnswersAsync(id, request.Answers, request.Revision, caller.Actor, canManage, caller.ClientId, cancellationToken);
            return Results.Ok(ChecklistRunResponse.From(run, true));
        });

    private static Task<IResult> SubmitAsync(
        string id, SubmitChecklistRequest? request, HttpContext httpContext, ChecklistRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            var result = await runner.SubmitAsync(id, request?.Answers, request?.Remarks, request?.SignatureMediaId, request?.Revision, caller.Actor,
                caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            if (result.Run is not { } run)
            {
                return Results.UnprocessableEntity(new { message = "The checklist isn't complete yet.", problems = result.Problems });
            }

            await eventLogger.LogDetailedAsync(RunEntity, run.Id, $"{run.Number} {run.TemplateName}", "Completed",
                $"Result: {run.Result}, score {run.Score:0.#}%, {run.FailedCount} failed ({run.CriticalFailedCount} critical)", cancellationToken);
            return Results.Ok(ChecklistRunResponse.From(run, false));
        });

    private static Task<IResult> CancelAsync(
        string id, CancelChecklistRequest? request, HttpContext httpContext, ChecklistRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Reason))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Say why the checklist is cancelled"] });
            }

            var run = await runner.CancelAsync(id, request.Reason.Trim(), caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogWithReasonAsync(RunEntity, run.Id, $"{run.Number} {run.TemplateName}", EventAction.Cancelled, request.Reason.Trim(),
                cancellationToken: cancellationToken);
            return Results.Ok(ChecklistRunResponse.From(run, false));
        });

    private static Task<IResult> CompleteFollowUpAsync(
        string id, string itemKey, CompleteFollowUpRequest? request, HttpContext httpContext, ChecklistRunner runner, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(httpContext, currentUser, access, cancellationToken, async caller =>
            Results.Ok(ChecklistRunResponse.From(
                await runner.CompleteFollowUpAsync(id, itemKey, request?.Reference, caller.Actor, caller.ClientId, cancellationToken), false)),
            A360Actions.Edit);
}
