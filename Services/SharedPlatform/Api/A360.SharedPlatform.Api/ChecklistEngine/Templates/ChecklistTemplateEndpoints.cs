using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.Templates;

/// <summary>The Create Template form plus the builder's content (<see cref="Draft"/>). On update, the newer fields left out keep their value.</summary>
/// <param name="ApplicableTo">Asset, Location … (required on create).</param>
/// <param name="Version">Version label of the draft, e.g. "v1.0" (default v1.0); the next publish gets it.</param>
/// <param name="Status">Draft, Active (publish now: the draft needs items) or Inactive (no new checklists).</param>
/// <param name="Frequency">SLA / Frequency: Daily, Weekly …</param>
/// <param name="NumberOfItems">Items planned (1–500), shown until the draft has items.</param>
public sealed record SaveChecklistTemplateRequest(
    string? Code, string? Name, string? Description, string? Category, List<string>? Modules, List<string>? AssetCategories, ChecklistTemplateContent? Draft,
    string? ApplicableTo = null, string? Version = null, string? Status = null, string? Frequency = null, int? NumberOfItems = null, List<string>? Tags = null);

/// <param name="Version">Label of the new version, e.g. "v2.0"; none: the draft's label.</param>
public sealed record PublishChecklistTemplateRequest(string? Notes, string? Version = null);

public sealed record CloneChecklistTemplateRequest(string? Code, string? Name);

/// <param name="Status">Stored status: Draft, Published or Archived.</param>
/// <param name="DisplayStatus">As the screens show it: Draft, Active or Inactive.</param>
/// <param name="ItemCount">Items on the draft, or the planned number while it has none.</param>
/// <param name="Version">The live version's label, or the draft's while nothing is published.</param>
/// <param name="DraftVersion">The label the next publish gets.</param>
/// <param name="Assignments">Active module links using the template.</param>
public sealed record ChecklistTemplateSummary(
    string Id, string Code, string Name, string? Description, string? Category, IReadOnlyList<string> Modules, IReadOnlyList<string> AssetCategories,
    string Status, int? PublishedVersion, int LatestVersion, bool HasUnpublishedChanges, int SectionCount, int ItemCount, DateTime? UpdatedAt, string? UpdatedBy,
    string DisplayStatus, string? ApplicableTo, string? Frequency, string Version, string DraftVersion, int? PlannedItemCount, IReadOnlyList<string> Tags,
    int Assignments, DateTime? CreatedAt, string? CreatedBy)
{
    public static ChecklistTemplateSummary From(ChecklistTemplate t) => From(t, 0);

    public static ChecklistTemplateSummary From(ChecklistTemplate t, int assignments) => new(
        t.Id, t.Code, t.Name, t.Description, t.Category, t.Modules, t.AssetCategories, t.Status ?? ChecklistTemplateStatus.Draft, t.PublishedVersion,
        t.LatestVersion, t.HasUnpublishedChanges, t.Draft.Sections.Count, ChecklistTemplateFigures.ItemCount(t), t.UpdatedAt ?? t.CreatedAt, t.UpdatedBy,
        ChecklistTemplateStatus.ScreenName(t.Status), t.ApplicableTo, t.Frequency, t.PublishedVersionLabel ?? ChecklistTemplateFigures.DraftLabel(t),
        ChecklistTemplateFigures.DraftLabel(t), t.PlannedItemCount, t.Tags, assignments, t.CreatedAt, t.CreatedBy);
}

/// <param name="InUse">Active module links (assignments) to templates.</param>
public sealed record ChecklistTemplateCards(
    int TotalTemplates, int ActiveTemplates, int DraftTemplates, int InactiveTemplates, int InUse, int TotalItems, int Categories);

public static class ChecklistTemplateFigures
{
    public const string FirstVersion = "v1.0";

    public static int ItemCount(ChecklistTemplate t)
    {
        var count = t.Draft.Sections.Sum(s => s.Items.Count);
        return count > 0 ? count : t.PlannedItemCount ?? 0;
    }

    public static string DraftLabel(ChecklistTemplate t) => t.VersionLabel ?? (t.LatestVersion == 0 ? FirstVersion : $"v{t.LatestVersion + 1}.0");

    /// <summary>"1.0" / "V1.0" → "v1.0"; null when it isn't a version (digits and dots, at most three parts).</summary>
    public static string? NormalizeLabel(string? label)
    {
        var value = label?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        return System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{1,4}(\.\d{1,4}){0,2}$") ? $"v{value}" : null;
    }

    /// <summary>"v1.0" → "v1.1", "v2" → "v2.1".</summary>
    public static string NextMinor(string label)
    {
        var parts = label.TrimStart('v').Split('.').Select(int.Parse).ToList();
        if (parts.Count == 1) parts.Add(0);
        parts[^1]++;
        return "v" + string.Join('.', parts);
    }
}

public sealed record ChecklistTemplateResponse(
    ChecklistTemplateSummary Template, ChecklistTemplateContent Draft, DateTime? PublishedAt, string? PublishedBy,
    IReadOnlyList<ChecklistTemplateIssue> Issues, IReadOnlyList<string> OutdatedLibraryItems);

public sealed record ChecklistTemplateVersionResponse(
    string Id, string TemplateId, string Code, string Name, int Version, ChecklistTemplateContent Content, string? Notes, string? PublishedBy,
    DateTime PublishedAt, bool Live, string Label);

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
        group.MapGet("/options", OptionsAsync).WithName("GetChecklistTemplateOptions");
        group.MapGet("/summary", CardsAsync).WithName("GetChecklistTemplateSummary");
        group.MapGet("/next-code", (HttpContext context, ChecklistNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
                CancellationToken cancellationToken) =>
            PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
                Results.Ok(new { Code = await numbers.NextTemplateCodeAsync(caller.ClientId, cancellationToken) })))
            .WithName("GetNextChecklistTemplateCode");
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

    private static Task<IResult> OptionsAsync(
        HttpContext context, ChecklistCategoryRepository categories, ChecklistEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Categories = (await categories.SearchAsync(caller.ClientId, ChecklistCategoryStatus.Active, null, cancellationToken)).Select(c => c.Name),
            ApplicableTo = settings.ApplicableTo,
            Frequencies = settings.Frequencies,
            Modules = settings.Modules,
            Statuses = ChecklistTemplateStatus.ScreenStatuses,
            StoredStatuses = new[] { ChecklistTemplateStatus.Draft, ChecklistTemplateStatus.Published, ChecklistTemplateStatus.Archived },
            DefaultVersion = ChecklistTemplateFigures.FirstVersion,
            MaxItems = ChecklistTemplateContentRules.MaxItems,
            ScoringMethods = ChecklistScoringMethods.All,
            ResponseTypes = ChecklistResponseTypes.All,
            FailureActions = ChecklistFailureActions.All
        }));

    /// <param name="status">Draft, Active, Inactive (or Published, Archived).</param>
    private static Task<IResult> SearchAsync(
        string? module, string? category, string? assetCategory, string? applicableTo, string? status, string? search, HttpContext context,
        ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stored = status is null ? null : ChecklistTemplateStatus.Stored(status) ?? status;
            var found = await templates.SearchAsync(caller.ClientId, module, category, assetCategory, stored, search, cancellationToken);
            if (!string.IsNullOrWhiteSpace(applicableTo))
                found = found.Where(t => applicableTo.Trim().Equals(t.ApplicableTo, StringComparison.OrdinalIgnoreCase)).ToList();
            var assignments = await bindings.ActiveCountsByTemplateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(found.Select(t => ChecklistTemplateSummary.From(t, assignments.GetValueOrDefault(t.Id))));
        });

    /// <summary>The cards on top of Checklist Templates.</summary>
    private static Task<IResult> CardsAsync(
        HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ChecklistCategoryRepository categories,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await templates.AllVisibleAsync(caller.ClientId, cancellationToken);
            var ids = all.Select(t => t.Id).ToHashSet();
            var assignments = await bindings.ActiveCountsByTemplateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new ChecklistTemplateCards(
                all.Count,
                all.Count(t => t.Status == ChecklistTemplateStatus.Published),
                all.Count(t => (t.Status ?? ChecklistTemplateStatus.Draft) == ChecklistTemplateStatus.Draft),
                all.Count(t => t.Status == ChecklistTemplateStatus.Archived),
                assignments.Where(a => ids.Contains(a.Key)).Sum(a => a.Value),
                all.Sum(ChecklistTemplateFigures.ItemCount),
                (await categories.SearchAsync(caller.ClientId, ChecklistCategoryStatus.Active, null, cancellationToken)).Count));
        });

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
        SaveChecklistTemplateRequest request, HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions,
        ChecklistItemRepository library, ChecklistCategoryRepository categories, ChecklistEngineSettings settings, ChecklistNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var template = new ChecklistTemplate
            {
                Status = ChecklistTemplateStatus.Draft, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name, DraftUpdatedAt = now,
                Draft = new ChecklistTemplateContent { Sections = [new ChecklistSection { Key = "s1", Title = "General" }] }
            };
            if (await ApplyAsync(template, request, new TemplateApplyContext(templates, versions, library, categories, settings, caller, true), cancellationToken)
                is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            var target = TargetStatus(template, request.Status, out var statusError);
            var blocker = target == ChecklistTemplateStatus.Published ? PublishBlockers(template) : null;
            if ((statusError ?? blocker) is { } problem)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [problem] });
            }

            template.Code ??= await numbers.TemplateAsync(caller.ClientId, cancellationToken);
            if (target == ChecklistTemplateStatus.Archived) template.Status = target;
            template = await templates.CreateAsync(template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            if (target == ChecklistTemplateStatus.Published && await PublishCoreAsync(template, null, templates, versions, caller, eventLogger, cancellationToken) is { } failed)
            {
                return failed;
            }

            return Results.Created($"/api/checklist-engine/templates/{template.Id}", await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveChecklistTemplateRequest request, HttpContext context, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions,
        ChecklistItemRepository library, ChecklistCategoryRepository categories, ChecklistEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(template, request, new TemplateApplyContext(templates, versions, library, categories, settings, caller, false), cancellationToken)
                is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            // Active on a template never published publishes it; on one published before it only makes it live again.
            var target = TargetStatus(template, request.Status, out var statusError);
            var publish = target == ChecklistTemplateStatus.Published && template.PublishedVersion is null;
            var blocker = publish ? PublishBlockers(template) : null;
            if ((statusError ?? blocker) is { } problem)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [problem] });
            }

            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            if (request.Draft is not null)
            {
                template.DraftUpdatedAt = template.UpdatedAt;
            }

            if (!publish) template.Status = target;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            if (publish && await PublishCoreAsync(template, null, templates, versions, caller, eventLogger, cancellationToken) is { } failed)
            {
                return failed;
            }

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

            if (!string.IsNullOrWhiteSpace(request?.Version))
            {
                if (ChecklistTemplateFigures.NormalizeLabel(request.Version) is not { } label)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["Version"] = ["Version is like v1.0"] });
                }

                template.VersionLabel = label;
            }

            var issues = ChecklistTemplateContentRules.Validate(template.Draft);
            if (issues.Any(i => i.Severity == ChecklistTemplateIssue.Error))
            {
                return Results.UnprocessableEntity(new { message = "Fix the errors before publishing.", issues });
            }

            if (await PublishCoreAsync(template, request?.Notes, templates, versions, caller, eventLogger, cancellationToken) is { } failed)
            {
                return failed;
            }

            return Results.Ok(await ResponseAsync(template, library, caller, cancellationToken));
        }, A360Actions.Edit);

    /// <summary>Why the draft can't be published (made Active) yet; null when it can.</summary>
    private static string? PublishBlockers(ChecklistTemplate template) =>
        ChecklistTemplateContentRules.Validate(template.Draft).Where(i => i.Severity == ChecklistTemplateIssue.Error).Select(i => i.Message).FirstOrDefault()
            is { } first
            ? $"The template can't be Active yet: {first} Save it as Draft and add its items first."
            : null;

    /// <summary>
    /// The stored status a Status value asks for (Draft / Active / Inactive or the stored names); the current one when none is given.
    /// A template that has been published can't go back to Draft.
    /// </summary>
    public static string TargetStatus(ChecklistTemplate template, string? requested, out string? error)
    {
        error = null;
        var current = template.Status ?? ChecklistTemplateStatus.Draft;
        if (string.IsNullOrWhiteSpace(requested)) return current;
        if (ChecklistTemplateStatus.Stored(requested) is not { } target)
        {
            error = "Status is Draft, Active or Inactive";
            return current;
        }

        if (target == ChecklistTemplateStatus.Draft && template.PublishedVersion is not null)
        {
            error = "A template that has been published can't go back to Draft; set it Inactive instead (its draft can still be edited)";
            return current;
        }

        return target;
    }

    /// <summary>Saves the draft as the next version (labelled with the draft's version label) and makes it live. Returns an error result, or null.</summary>
    private static async Task<IResult?> PublishCoreAsync(
        ChecklistTemplate template, string? notes, ChecklistTemplateRepository templates, ChecklistTemplateVersionRepository versions, PlatformCaller caller,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var label = ChecklistTemplateFigures.DraftLabel(template);
        if ((await versions.ListAsync(template.Id, cancellationToken)).Any(v => label.Equals(v.Label, StringComparison.OrdinalIgnoreCase)))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Version"] = [$"{label} is already published; give the draft a new version"] });
        }

        var now = DateTime.UtcNow;
        var version = new ChecklistTemplateVersion
        {
            TemplateId = template.Id, Code = template.Code, Name = template.Name, Version = template.LatestVersion + 1, Label = label,
            Content = ChecklistTemplateContentRules.Copy(template.Draft), Notes = notes?.Trim(), PublishedBy = caller.Actor.Name, PublishedAt = now,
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
        template.PublishedVersionLabel = label;
        template.VersionLabel = ChecklistTemplateFigures.NextMinor(label);
        template.PublishedAt = now;
        template.PublishedBy = caller.Actor.Name;
        template.Status = ChecklistTemplateStatus.Published;
        template.UpdatedAt = now;
        template.UpdatedBy = caller.Actor.Name;
        await templates.UpdateAsync(template.Id, template, cancellationToken);
        await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} {label}", "Published", cancellationToken);
        return null;
    }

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
                ApplicableTo = source.ApplicableTo, Frequency = source.Frequency, Tags = [.. source.Tags], PlannedItemCount = source.PlannedItemCount,
                VersionLabel = ChecklistTemplateFigures.FirstVersion,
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

    /// <summary>What <see cref="ApplyAsync"/> needs besides the template and the request.</summary>
    public sealed record TemplateApplyContext(
        ChecklistTemplateRepository Templates, ChecklistTemplateVersionRepository Versions, ChecklistItemRepository Library,
        ChecklistCategoryRepository Categories, ChecklistEngineSettings Settings, PlatformCaller Caller, bool IsNew);

    /// <summary>Checks the request and copies it onto the template (status aside); returns the problems, by field.</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        ChecklistTemplate template, SaveChecklistTemplateRequest request, TemplateApplyContext apply, CancellationToken cancellationToken)
    {
        var (templates, library, caller) = (apply.Templates, apply.Library, apply.Caller);
        var errors = new Dictionary<string, string[]>();
        var category = request.Category is null && !apply.IsNew
            ? template.Category
            : await ChecklistCategoryRules.ResolveAsync(request.Category, template.Category, apply.IsNew, apply.Categories, caller.ClientId, errors, cancellationToken);
        var applicableTo = Pick(request.ApplicableTo, template.ApplicableTo, apply.Settings.ApplicableTo, "ApplicableTo", "Applicable To", apply.IsNew, errors);
        var frequency = Pick(request.Frequency, template.Frequency, apply.Settings.Frequencies, "Frequency", "SLA / Frequency", false, errors);
        var label = template.VersionLabel;
        if (request.Version is not null)
        {
            label = ChecklistTemplateFigures.NormalizeLabel(request.Version);
            if (label is null)
                errors["Version"] = ["Version is like v1.0"];
            else if (template.LatestVersion > 0
                     && (await apply.Versions.ListAsync(template.Id, cancellationToken)).Any(v => label.Equals(v.Label, StringComparison.OrdinalIgnoreCase)))
                errors["Version"] = [$"{label} is already published; give the draft a new version"];
        }

        if (request.NumberOfItems is < 1 or > ChecklistTemplateContentRules.MaxItems)
            errors["NumberOfItems"] = [$"Number of Items is 1–{ChecklistTemplateContentRules.MaxItems}"];
        if (request.Modules is not null && List(request.Modules).FirstOrDefault(m => !apply.Settings.Modules.Contains(m, StringComparer.OrdinalIgnoreCase)) is { } unknownModule)
            errors["Modules"] = [$"{unknownModule} isn't a module; choose from {string.Join(", ", apply.Settings.Modules)}"];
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
        template.Category = category;
        template.ApplicableTo = applicableTo;
        template.Frequency = frequency;
        template.VersionLabel = label ?? (apply.IsNew ? ChecklistTemplateFigures.FirstVersion : null);
        template.PlannedItemCount = request.NumberOfItems ?? template.PlannedItemCount;
        template.Modules = request.Modules is null && !apply.IsNew ? template.Modules : CanonicalModules(request.Modules, apply.Settings);
        template.AssetCategories = request.AssetCategories is null && !apply.IsNew ? template.AssetCategories : List(request.AssetCategories);
        template.Tags = request.Tags is null && !apply.IsNew ? template.Tags : List(request.Tags);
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
        new(v.Id, v.TemplateId, v.Code, v.Name, v.Version, v.Content, v.Notes, v.PublishedBy, v.PublishedAt, live == v.Version, v.Label ?? $"v{v.Version}.0");

    /// <summary>A value from a configured list, spelled as listed; the current value when none is given on update.</summary>
    private static string? Pick(
        string? requested, string? current, IReadOnlyList<string> allowed, string field, string label, bool required, Dictionary<string, string[]> errors)
    {
        var value = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
        if (value is null)
        {
            if (required) errors[field] = [$"{label} is required"];
            return requested is null ? current : null;
        }

        if (allowed.FirstOrDefault(a => a.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } known) return known;
        if (value.Equals(current, StringComparison.OrdinalIgnoreCase)) return current;
        errors[field] = [$"{label} must be one of {string.Join(", ", allowed)}"];
        return null;
    }

    /// <summary>Module names spelled as configured.</summary>
    public static List<string> CanonicalModules(List<string>? modules, ChecklistEngineSettings settings) =>
        List(modules).Select(m => settings.Modules.FirstOrDefault(k => k.Equals(m, StringComparison.OrdinalIgnoreCase)) ?? m).ToList();

    public static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
