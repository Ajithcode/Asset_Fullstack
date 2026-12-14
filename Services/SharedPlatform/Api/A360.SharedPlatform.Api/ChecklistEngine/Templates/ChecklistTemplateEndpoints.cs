using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.Templates;

public sealed record SaveChecklistTemplateRequest(
    string? Code, string? Name, string? Description, string? Category, List<string>? Modules, List<string>? AssetCategories, ChecklistTemplateContent? Draft);

public sealed record PublishChecklistTemplateRequest(string? Notes);

public sealed record CloneChecklistTemplateRequest(string? Code, string? Name);

public sealed record ChecklistTemplateSummary(
    string Id, string Code, string Name, string? Description, string? Category, IReadOnlyList<string> Modules, IReadOnlyList<string> AssetCategories,
    string Status, int? PublishedVersion, int LatestVersion, bool HasUnpublishedChanges, int SectionCount, int ItemCount, DateTime? UpdatedAt, string? UpdatedBy)
{
    public static ChecklistTemplateSummary From(ChecklistTemplate t) => new(
        t.Id, t.Code, t.Name, t.Description, t.Category, t.Modules, t.AssetCategories, t.Status ?? ChecklistTemplateStatus.Draft, t.PublishedVersion,
        t.LatestVersion, t.HasUnpublishedChanges, t.Draft.Sections.Count, t.Draft.Sections.Sum(s => s.Items.Count), t.UpdatedAt, t.UpdatedBy);
}

public sealed record ChecklistTemplateResponse(
    ChecklistTemplateSummary Template, ChecklistTemplateContent Draft, DateTime? PublishedAt, string? PublishedBy,
    IReadOnlyList<ChecklistTemplateIssue> Issues, IReadOnlyList<string> OutdatedLibraryItems);

public sealed record ChecklistTemplateVersionResponse(
    string Id, string TemplateId, string Code, string Name, int Version, ChecklistTemplateContent Content, string? Notes, string? PublishedBy,
    DateTime PublishedAt, bool Live);

/// <summary>
/// Templates: sections of checklist items (from the library or written here) and scoring rules. Editing changes the
/// draft only; publishing makes a numbered version that new checklists use. Reading needs sign-in; changes need the
/// Shared Platform Services permission.
/// </summary>
public static class ChecklistTemplateEndpoints
{
    private const string EntityName = "ChecklistTemplate";

    public static RouteGroupBuilder MapChecklistTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/checklist-engine/templates").WithTags("Checklist Engine · Templates");
        group.MapGet("", SearchAsync).WithName("GetChecklistTemplates");
        group.MapGet("/options", () => Results.Ok(new
        {
            ScoringMethods = ChecklistScoringMethods.All,
            Statuses = new[] { ChecklistTemplateStatus.Draft, ChecklistTemplateStatus.Published, ChecklistTemplateStatus.Archived },
            ResponseTypes = ChecklistResponseTypes.All,
            FailureActions = ChecklistFailureActions.All
        })).WithName("GetChecklistTemplateOptions");
        group.MapPost("/validate", ValidateContentAsync).WithName("ValidateChecklistTemplateContent");
        group.MapGet("/{id}", GetAsync).WithName("GetChecklistTemplate");
        group.MapGet("/{id}/versions", VersionsAsync).WithName("GetChecklistTemplateVersions");
        group.MapGet("/{id}/versions/{version:int}", VersionAsync).WithName("GetChecklistTemplateVersion");
        group.MapPost("", CreateAsync).WithName("CreateChecklistTemplate");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateChecklistTemplate");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteChecklistTemplate");
        group.MapPost("/{id}/validate", ValidateAsync).WithName("ValidateChecklistTemplate");
        group.MapPost("/{id}/refresh-items", RefreshItemsAsync).WithName("RefreshChecklistTemplateItems");
        group.MapPost("/{id}/publish", PublishAsync).WithName("PublishChecklistTemplate");
        group.MapPost("/{id}/archive", (string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            SetStatusAsync(id, ChecklistTemplateStatus.Archived, "Archived", context, templates, library, currentUser, access, eventLogger, cancellationToken))
            .WithName("ArchiveChecklistTemplate");
        group.MapPost("/{id}/unarchive", (string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
                ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            SetStatusAsync(id, null, "Unarchived", context, templates, library, currentUser, access, eventLogger, cancellationToken))
            .WithName("UnarchiveChecklistTemplate");
        group.MapPost("/{id}/clone", CloneAsync).WithName("CloneChecklistTemplate");
        return group;
    }

    private static Task<IResult> SearchAsync(
        string? module, string? category, string? assetCategory, string? status, string? search, HttpContext context, ChecklistTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await templates.SearchAsync(caller.ClientId, module, category, assetCategory, status, search, cancellationToken)).Select(ChecklistTemplateSummary.From)));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(await ResponseAsync(template, library, caller, cancellationToken))
                : Results.NotFound());

    private static Task<IResult> ValidateContentAsync(
        ChecklistTemplateContent? content, HttpContext context, ChecklistItemRepository library, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            content ??= new ChecklistTemplateContent();
            var problems = await ChecklistTemplateContentRules.ComposeAsync(content, library, caller.ClientId, false, cancellationToken);
            return Results.Ok(problems.Select(p => new ChecklistTemplateIssue(ChecklistTemplateIssue.Error, null, p))
                .Concat(ChecklistTemplateContentRules.Validate(content)));
        });

    private static Task<IResult> VersionsAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok((await versions.ListAsync(template.Id, cancellationToken)).Select(v => VersionResponse(v, template.PublishedVersion)))
                : Results.NotFound());

    private static Task<IResult> VersionAsync(
        string id, int version, HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
            && await versions.GetAsync(template.Id, version, cancellationToken) is { } found
                ? Results.Ok(VersionResponse(found, template.PublishedVersion))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveChecklistTemplateRequest request, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
        ChecklistNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var template = new ChecklistTemplate
            {
                Status = ChecklistTemplateStatus.Draft, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name, DraftUpdatedAt = now,
                Draft = new ChecklistTemplateContent { Sections = [new ChecklistSection { Key = "s1", Title = "General" }] }
            };
            if (await ApplyAsync(template, request, templates, library, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.Code ??= await numbers.TemplateAsync(caller.ClientId, cancellationToken);
            template = await templates.CreateAsync(template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/templates/{template.Id}", await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveChecklistTemplateRequest request, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(template, request, templates, library, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            if (request.Draft is not null)
            {
                template.DraftUpdatedAt = template.UpdatedAt;
            }

            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ChecklistRunRepository runs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            var linked = await bindings.CountForTemplateAsync(template.Id, cancellationToken);
            var open = await runs.CountOpenForTemplateAsync(template.Id, cancellationToken);
            if (linked + open > 0)
            {
                return Results.Conflict(new
                {
                    message = $"{template.Code} is linked to {linked} module point(s) and has {open} checklist(s) in progress. Archive it instead: no new checklists start, open ones finish."
                });
            }

            template.IsDeleted = true;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> ValidateAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(ChecklistTemplateContentRules.Validate(template.Draft))
                : Results.NotFound());

    /// <summary>Copies the library's current definitions into the draft (items from the library only).</summary>
    private static Task<IResult> RefreshItemsAsync(
        string id, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await ChecklistTemplateContentRules.ComposeAsync(template.Draft, library, caller.ClientId, true, cancellationToken) is { Count: > 0 } problems)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Draft"] = [.. problems] });
            }

            template.UpdatedAt = template.DraftUpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} (items refreshed)", EventAction.Updated, cancellationToken);
            return Results.Ok(await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Edit);

    private static Task<IResult> PublishAsync(
        string id, PublishChecklistTemplateRequest? request, HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions,
        ChecklistItemRepository library, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            var issues = ChecklistTemplateContentRules.Validate(template.Draft);
            if (issues.Any(i => i.Severity == ChecklistTemplateIssue.Error))
            {
                return Results.UnprocessableEntity(new { message = "Fix the errors before publishing.", issues });
            }

            var now = DateTime.UtcNow;
            var version = new ChecklistTemplateVersion
            {
                TemplateId = template.Id, Code = template.Code, Name = template.Name, Version = template.LatestVersion + 1,
                Content = ChecklistTemplateContentRules.Copy(template.Draft), Notes = request?.Notes?.Trim(), PublishedBy = caller.Actor.Name, PublishedAt = now,
                ClientId = template.ClientId, TenantId = template.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, Status = "Published"
            };
            try
            {
                await versions.CreateAsync(version, cancellationToken);
            }
            catch (MongoDB.Driver.MongoWriteException exception) when (exception.WriteError.Category == MongoDB.Driver.ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = "Someone published this template at the same moment; reload and try again." });
            }

            template.LatestVersion = version.Version;
            template.PublishedVersion = version.Version;
            template.PublishedAt = now;
            template.PublishedBy = caller.Actor.Name;
            template.Status = ChecklistTemplateStatus.Published;
            template.UpdatedAt = now;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} v{version.Version}", "Published", cancellationToken);
            return Results.Ok(await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Edit);

    /// <param name="status">Null: back to Published when a version exists, else Draft.</param>
    private static Task<IResult> SetStatusAsync(
        string id, string? status, string action, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            template.Status = status ?? (template.PublishedVersion is null ? ChecklistTemplateStatus.Draft : ChecklistTemplateStatus.Published);
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", action, cancellationToken);
            return Results.Ok(await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Edit);

    private static Task<IResult> CloneAsync(
        string id, CloneChecklistTemplateRequest? request, HttpContext context, ChecklistTemplateRepository templates, ChecklistItemRepository library,
        ChecklistNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } source)
            {
                return Results.NotFound();
            }

            var now = DateTime.UtcNow;
            var copy = new ChecklistTemplate
            {
                Name = string.IsNullOrWhiteSpace(request?.Name) ? $"{source.Name} (copy)" : request.Name.Trim(),
                Description = source.Description, Category = source.Category, Modules = [.. source.Modules], AssetCategories = [.. source.AssetCategories],
                Draft = ChecklistTemplateContentRules.Copy(source.Draft), Status = ChecklistTemplateStatus.Draft, ClientId = caller.ClientId,
                TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name, DraftUpdatedAt = now
            };
            if (!string.IsNullOrWhiteSpace(request?.Code))
            {
                if (await templates.CodeTakenAsync(request.Code, caller.ClientId, null, cancellationToken))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["Code"] = [$"Code {request.Code.Trim()} is already used"] });
                }

                copy.Code = request.Code.Trim();
            }
            else
            {
                copy.Code = await numbers.TemplateAsync(caller.ClientId, cancellationToken);
            }

            copy = await templates.CreateAsync(copy, cancellationToken);
            await eventLogger.LogAsync(EntityName, copy.Id, $"{copy.Code} {copy.Name} (from {source.Code})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/templates/{copy.Id}", await ResponseAsync(copy, library, caller, cancellationToken));
        }, A360Actions.Create);

    private static async Task<ChecklistTemplate?> OwnAsync(string id, ChecklistTemplateRepository templates, PlatformCaller caller, CancellationToken cancellationToken) =>
        await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template && (template.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? template
            : null;

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        ChecklistTemplate template, SaveChecklistTemplateRequest request, ChecklistTemplateRepository templates, ChecklistItemRepository library,
        PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors["Name"] = ["Name is required (at most 150 characters)"];
        if (request.Description?.Length > 2000) errors["Description"] = ["Description is at most 2000 characters"];
        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            errors["Code"] = ["Code is at most 30 letters, digits, '-' or '_'"];
        else if (code is not null && template.LatestVersion > 0 && !code.Equals(template.Code, StringComparison.OrdinalIgnoreCase))
            errors["Code"] = ["The code can't change once the template has been published"];
        else if (code is not null && !code.Equals(template.Code, StringComparison.OrdinalIgnoreCase)
                 && await templates.CodeTakenAsync(code, caller.ClientId, template.Id, cancellationToken))
            errors["Code"] = [$"Code {code} is already used"];
        if (request.Draft is { } draft)
        {
            if (draft.Sections?.Sum(s => s.Items?.Count ?? 0) > ChecklistTemplateContentRules.MaxItems)
                errors["Draft"] = [$"At most {ChecklistTemplateContentRules.MaxItems} items"];
            else if (await ChecklistTemplateContentRules.ComposeAsync(draft, library, caller.ClientId, false, cancellationToken) is { Count: > 0 } problems)
                errors["Draft"] = [.. problems];
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        template.Code = code ?? template.Code;
        template.Name = request.Name!.Trim();
        template.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        template.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        template.Modules = List(request.Modules);
        template.AssetCategories = List(request.AssetCategories);
        if (request.Draft is not null)
        {
            template.Draft = request.Draft;
        }

        return errors;
    }

    private static async Task<ChecklistTemplateResponse> ResponseAsync(
        ChecklistTemplate template, ChecklistItemRepository library, PlatformCaller caller, CancellationToken cancellationToken)
    {
        // Library items changed since they were copied in: "refresh-items" brings them up to date.
        var copies = template.Draft.AllItems().Where(x => x.Item.LibraryItemId is not null).ToList();
        var current = (await library.GetManyAsync(copies.Select(x => x.Item.LibraryItemId!), caller.ClientId, cancellationToken)).ToDictionary(i => i.Id);
        var outdated = copies
            .Where(x => current.TryGetValue(x.Item.LibraryItemId!, out var source) && source.Revision != x.Item.LibraryRevision)
            .Select(x => x.Item.Key).ToList();
        return new ChecklistTemplateResponse(
            ChecklistTemplateSummary.From(template), template.Draft, template.PublishedAt, template.PublishedBy,
            ChecklistTemplateContentRules.Validate(template.Draft), outdated);
    }

    private static ChecklistTemplateVersionResponse VersionResponse(ChecklistTemplateVersion v, int? live) =>
        new(v.Id, v.TemplateId, v.Code, v.Name, v.Version, v.Content, v.Notes, v.PublishedBy, v.PublishedAt, live == v.Version);

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
