using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NotificationEngine.Templates;

/// <summary>A template's version as the Version History tab lists it; Subject and Message are the Templates screen's fields.</summary>
public sealed record NotificationTemplateVersionResponse(
    string TemplateId, string Code, int Version, string Note, string? ChangedBy, DateTime? ChangedAt, string Name, string? Subject, string? Message)
{
    public static NotificationTemplateVersionResponse From(NotificationTemplateVersion v)
    {
        var (_, subject, message) = NotificationTemplates.ScreenFields(new NotificationTemplate { Email = v.Email, Sms = v.Sms, InApp = v.InApp });
        return new NotificationTemplateVersionResponse(v.TemplateId, v.Code, v.Version, v.Note, v.CreatedBy, v.CreatedAt, v.Name, subject, message);
    }
}

public sealed record SaveNotificationTemplateCategoryRequest(string? Name, string? Description);

/// <summary>Keeps what a template said at each version.</summary>
public static class NotificationTemplateVersions
{
    public static NotificationTemplateVersion Of(NotificationTemplate t, string note, string? by, DateTime? at) => new()
    {
        TemplateId = t.Id, Code = t.Code, Version = t.Revision, Note = note, Name = t.Name, Category = t.Category, Email = t.Email, Sms = t.Sms, InApp = t.InApp,
        ClientId = t.ClientId, TenantId = t.TenantId, CreatedBy = by, CreatedAt = at
    };

    /// <summary>What a save changed: null when nothing a version keeps did (e.g. only the status).</summary>
    public static string? Difference(NotificationTemplateVersion before, NotificationTemplate after)
    {
        static string Text(NotificationEmailContent? e, NotificationSmsContent? s, NotificationInAppContent? i) =>
            string.Join("\u0001", e?.Subject, e?.Body, s?.Subject, s?.Text, i?.Title, i?.Message, e is null, s is null, i is null);
        return Text(before.Email, before.Sms, before.InApp) != Text(after.Email, after.Sms, after.InApp) ? "Content updated"
            : before.Name != after.Name || before.Category != after.Category ? "Details edited" : null;
    }
}

/// <summary>The categories templates are filed under: the standard ones until the client changes the list.</summary>
public static class NotificationTemplateCategories
{
    private static readonly Dictionary<string, string> Descriptions = new()
    {
        ["Maintenance"] = "Work orders, preventive maintenance and calibration", ["Inspection"] = "Inspection schedules, results and findings",
        ["Workflow"] = "Approvals and workflow tasks", ["Operations"] = "SLA, usage and downtime", ["Inventory"] = "Stock levels, reorders and receipts",
        ["IoT & Tracking"] = "Devices, geofences and sensor alerts", ["Environment"] = "Environmental limits and alarms", ["Access Control"] = "Doors and access events",
        ["Visitor Mgmt"] = "Visits and visitor check-ins", ["Compliance"] = "Checklists, permits and audits", ["Asset"] = "Warranty, contracts and asset changes",
        ["General"] = "Everything else"
    };

    private static List<NotificationTemplateCategory> Standard(string? clientId, string? tenantId, string by)
    {
        var now = DateTime.UtcNow;
        return NotificationCatalog.TemplateCategories.Select(name => new NotificationTemplateCategory
        {
            Id = A360.Repository.Repositories.MongoObjectId.Create(), Name = name, Description = Descriptions.GetValueOrDefault(name), ClientId = clientId, TenantId = tenantId,
            CreatedAt = now, CreatedBy = by
        }).ToList();
    }

    public static async Task<IReadOnlyList<NotificationTemplateCategory>> ListAsync(
        NotificationTemplateCategoryRepository categories, string? clientId, CancellationToken cancellationToken)
    {
        var own = await categories.AllAsync(clientId, cancellationToken);
        return own.Count == 0 ? Standard(clientId, null, "") : own.Where(c => !c.IsDeleted).ToList();
    }

    private static async Task<IReadOnlyList<NotificationTemplateCategory>> OwnAsync(
        NotificationTemplateCategoryRepository categories, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (await categories.AllAsync(caller.ClientId, cancellationToken) is { Count: > 0 } own) return own;
        await categories.SeedAsync(Standard(caller.ClientId, caller.TenantId, caller.Actor.Name), cancellationToken);
        return await categories.AllAsync(caller.ClientId, cancellationToken);
    }

    /// <summary>Adds a category; one removed before comes back. The problem, or null when added.</summary>
    public static async Task<string?> AddAsync(
        NotificationTemplateCategoryRepository categories, string? name, string? description, PlatformCaller caller, CancellationToken cancellationToken)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) return "Category name is required (at most 100 characters)";
        if (description?.Length > 500) return "The description is at most 500 characters";
        var existing = (await OwnAsync(categories, caller, cancellationToken)).FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is { IsDeleted: false }) return $"There is already a category {existing.Name}";
        var category = existing ?? new NotificationTemplateCategory { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name };
        category.Name = name;
        category.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        category.IsDeleted = false;
        category.UpdatedAt = DateTime.UtcNow;
        category.UpdatedBy = caller.Actor.Name;
        if (existing is null) await categories.CreateAsync(category, cancellationToken);
        else await categories.UpdateAsync(category.Id, category, cancellationToken);
        return null;
    }

    /// <summary>Removes a category no template uses; false when there is none of that name.</summary>
    public static async Task<bool> RemoveAsync(
        NotificationTemplateCategoryRepository categories, NotificationTemplateRepository templates, string name, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var used = (await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken))
            .Count(t => string.Equals(t.Category, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (used > 0) throw PlatformException.Conflict($"{name.Trim()} is used by {used} template(s). Move those to another category first.");
        if ((await OwnAsync(categories, caller, cancellationToken)).FirstOrDefault(c => !c.IsDeleted && c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } category)
            return false;
        category.IsDeleted = true;
        category.UpdatedAt = DateTime.UtcNow;
        category.UpdatedBy = caller.Actor.Name;
        await categories.UpdateAsync(category.Id, category, cancellationToken);
        return true;
    }
}

/// <summary>Templates screen: Categories and Version History tabs, status changes and test messages.</summary>
public static class NotificationTemplateExtraEndpoints
{
    private const string EntityName = "NotificationTemplate";

    public static void MapNotificationTemplateExtraEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/notification-engine/templates").WithTags("Notification Engine · Templates");
        group.MapGet("/categories", CategoriesAsync).WithName("GetNotificationTemplateCategories");
        group.MapPost("/categories", AddCategoryAsync).WithName("AddNotificationTemplateCategory");
        group.MapDelete("/categories", RemoveCategoryAsync).WithName("RemoveNotificationTemplateCategory");
        group.MapGet("/versions", VersionsAsync).WithName("GetNotificationTemplateVersions");
        group.MapPost("/{id}/versions/{version:int}/restore", RestoreAsync).WithName("RestoreNotificationTemplateVersion");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetNotificationTemplateStatus");
        group.MapPost("/{id}/test", TestAsync).WithName("TestNotificationTemplate");
    }

    private static Task<IResult> CategoriesAsync(
        HttpContext context, NotificationTemplateCategoryRepository categories, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(
            (await NotificationTemplateCategories.ListAsync(categories, caller.ClientId, cancellationToken)).Select(c => new { c.Name, c.Description })), A360Actions.View);

    private static Task<IResult> AddCategoryAsync(
        SaveNotificationTemplateCategoryRequest request, HttpContext context, NotificationTemplateCategoryRepository categories, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await NotificationTemplateCategories.AddAsync(categories, request.Name, request.Description, caller, cancellationToken) is { } problem)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Name"] = [problem] });
            }

            await eventLogger.LogAsync("NotificationTemplateCategory", request.Name!.Trim(), request.Name.Trim(), EventAction.Created, cancellationToken);
            return Results.Ok(new { Name = request.Name.Trim(), request.Description });
        }, A360Actions.Create);

    private static Task<IResult> RemoveCategoryAsync(
        string? name, HttpContext context, NotificationTemplateCategoryRepository categories, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(name) || !await NotificationTemplateCategories.RemoveAsync(categories, templates, name, caller, cancellationToken)) return Results.NotFound();
            await eventLogger.LogAsync("NotificationTemplateCategory", name.Trim(), name.Trim(), EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> VersionsAsync(
        int? limit, HttpContext context, NotificationTemplateVersionRepository versions, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var live = (await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Select(t => t.Id).ToHashSet();
            return Results.Ok((await versions.SearchAsync(caller.ClientId, limit ?? 1000, cancellationToken)).Where(v => live.Contains(v.TemplateId))
                .Select(NotificationTemplateVersionResponse.From));
        }, A360Actions.View);

    /// <summary>Puts a version's wording back as a new draft version; the versions in between stay.</summary>
    private static Task<IResult> RestoreAsync(
        string id, int version, HttpContext context, NotificationTemplateRepository templates, NotificationTemplateVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await NotificationTemplates.OwnAsync(id, templates, caller, cancellationToken) is not { } template
                || await versions.GetAsync(template.Id, version, cancellationToken) is not { } old) return Results.NotFound();
            if (version == template.Revision) return Results.Conflict(new { message = $"Version {version} is the current one." });
            await versions.AddAsync(NotificationTemplateVersions.Of(template, "Earlier version", template.UpdatedBy, template.UpdatedAt), cancellationToken);
            template.Email = old.Email;
            template.Sms = old.Sms;
            template.InApp = old.InApp;
            template.Name = old.Name;
            template.Category = old.Category;
            template.Status = NotificationTemplateStatus.Draft;
            template.Revision++;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await versions.AddAsync(NotificationTemplateVersions.Of(template, $"Restored from v{version}", template.UpdatedBy, template.UpdatedAt), cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} (v{version} restored)", EventAction.Updated, cancellationToken);
            return Results.Ok(NotificationTemplateResponse.From(template));
        }, A360Actions.Edit);

    private static Task<IResult> StatusAsync(
        string id, NotificationRuleStatusRequest request, HttpContext context, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await NotificationTemplates.OwnAsync(id, templates, caller, cancellationToken) is not { } template) return Results.NotFound();
            var status = NotificationTemplateStatus.All.FirstOrDefault(s => s.Equals(request.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (status is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status is one of {string.Join(", ", NotificationTemplateStatus.All)}"] });
            template.Status = status;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}: {status}", EventAction.Updated, cancellationToken);
            return Results.Ok(NotificationTemplateResponse.From(template));
        }, A360Actions.Edit);

    private static Task<IResult> TestAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationTester tester, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } template) return Results.NotFound();
            var result = await tester.SendAsync(template.Name, template.Channels().ToList(), template, caller, cancellationToken);
            return Results.Ok(new { Sent = result.InAppRecipients + result.Emails + result.Sms, result.Skipped, Text = NotificationTester.Text(result) });
        }, A360Actions.Edit);
}
