using System.Globalization;
using A360.Repository.Sequences;
using A360.Security;

namespace A360.SharedPlatform.Api.NumberingEngine.AutoNumbering;

/// <summary>
/// The "Create Numbering Rule" / "Numbering Rule – Details" form. Module is the "Module / Entity" choice; Entity (the
/// record type) may be left out, it then comes from the rule name ("Work Order No." → Work Order). NumberFormat is the
/// pattern, e.g. "WO-{SITE}-{####}", or Segments from the format builder. SiteCode fills {SITE} when a module passes no
/// site (and the preview). On PUT a field left out keeps its value.
/// </summary>
public sealed record NumberingRuleRequest(
    string? RuleName,
    string? Module,
    string? Entity,
    string? NumberFormat,
    IReadOnlyList<FormatSegment>? Segments,
    string? SiteCode,
    string? Status,
    long? StartingNumber,
    int? PaddingLength,
    string? ResetPolicy,
    string? SequenceScope,
    string? Description = null,
    int? IncrementBy = null,
    string? TimeZone = null,
    Dictionary<string, string>? ContextDefaults = null,
    string? Code = null,
    string? Prefix = null,
    bool? LeadingZeros = null,
    bool? AllowManualOverride = null,
    bool? LockAfterGeneration = null)
{
    public SaveNumberFormatRequest ToSave() => new(
        Code, RuleName, Description, Status, Module, Entity, NumberFormat, Prefix, StartingNumber, IncrementBy, ResetPolicy, TimeZone, ContextDefaults, null,
        PaddingLength, SequenceScope, SiteCode, Segments, null, LeadingZeros, AllowManualOverride, LockAfterGeneration);
}

/// <summary>
/// Numbering Engine › Auto Numbering › Numbering Rules: the rules list with Next Number, the summary cards, the create /
/// details form with format preview and example output, Edit, Duplicate, Deactivate / Activate, Delete and the export.
/// A rule is a number format (the same record as Configurable Format): an active rule numbers that module's records for
/// every service straight away, through the shared numbering service. Shared Platform Services permissions.
/// </summary>
public static class NumberingRuleEndpoints
{
    public static void MapNumberingRuleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/numbering-engine/rules").WithTags("Numbering Engine · Numbering Rules");
        group.MapGet("", ListAsync).WithName("GetNumberingRules");
        group.MapGet("/summary", SummaryAsync).WithName("GetNumberingRuleSummary");
        group.MapGet("/options", OptionsAsync).WithName("GetNumberingRuleOptions");
        group.MapGet("/export", ExportAsync).WithName("ExportNumberingRules");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewNumberingRule");
        group.MapGet("/{id}", GetAsync).WithName("GetNumberingRule");
        group.MapPost("", CreateAsync).WithName("CreateNumberingRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNumberingRule");
        group.MapPost("/{id}/duplicate", DuplicateAsync).WithName("DuplicateNumberingRule");
        group.MapPost("/{id}/activate", (string id, HttpContext context, NumberFormatCommands commands, NumberingService numbering,
            ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
            SetStatusAsync(id, NumberFormatStatus.Active, context, commands, numbering, currentUser, access, cancellationToken)).WithName("ActivateNumberingRule");
        group.MapPost("/{id}/deactivate", (string id, HttpContext context, NumberFormatCommands commands, NumberingService numbering,
            ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
            SetStatusAsync(id, NumberFormatStatus.Inactive, context, commands, numbering, currentUser, access, cancellationToken)).WithName("DeactivateNumberingRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNumberingRule");
    }

    /// <summary>Rules, newest change first, with paging (rows per page 8 unless pageSize says otherwise).</summary>
    private static Task<IResult> ListAsync(
        string? search, string? module, string? status, int? page, int? pageSize, HttpContext context, NumberFormatRepository formats,
        NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = Sorted(await formats.SearchAsync(caller.ClientId, Filter(module), null, Filter(status), search, cancellationToken));
            var (p, size) = NumberingPaging.Of(page, pageSize);
            var views = await NumberingViews.RulesAsync(all.Skip((p - 1) * size).Take(size), numbering, cancellationToken);
            return Results.Ok(new { Items = views, Total = all.Count, Page = p, PageSize = size, Pages = (all.Count + size - 1) / size });
        }, A360Actions.View);

    /// <summary>The cards: Total Rules, Active Rules, Number Series (counters in use), and more.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, NumberFormatRepository formats, NumberedRecordTypeRepository catalog, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await formats.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var active = all.Where(f => f.Status == NumberFormatStatus.Active).ToList();
            return Results.Ok(new
            {
                TotalRules = all.Count,
                ActiveRules = active.Count,
                InactiveRules = all.Count - active.Count,
                NumberSeries = await formats.CounterCountAsync(all.Select(f => f.Id), cancellationToken),
                ModulesCovered = active.Select(f => f.Module.ToLowerInvariant()).Distinct().Count(),
                EntitiesCovered = active.Select(f => $"{f.Module}|{f.RecordType}".ToLowerInvariant()).Distinct().Count(),
                NumbersGenerated = (await catalog.ListAsync(caller.ClientId, cancellationToken)).Sum(t => t.IssuedCount)
            });
        }, A360Actions.View);

    /// <summary>Choices for the form and filters.</summary>
    private static Task<IResult> OptionsAsync(
        HttpContext context, NumberingCatalog catalog, IConfiguration configuration, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var types = await catalog.RecordTypesAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Modules = await catalog.ModuleGroupsAsync(caller.ClientId, configuration, cancellationToken),
                ModuleEntities = types.Select(t => new { t.Module, Entity = t.RecordType, Label = $"{t.RecordType} ({t.Module})", t.Example }),
                Tokens = NumberingTokens.All,
                Statuses = NumberFormatStatus.All,
                ResetPolicies = NumberResetFrequencies.All,
                SequenceScopes = NumberFormatTemplate.Scopes.All,
                PaddingLengths = Enumerable.Range(1, 12),
                ContextKeys = NumberFormatTemplate.ContextTokens.Select(t => new { Token = $"{{{t.Key}}}", Key = t.Value })
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? search, string? module, string? status, HttpContext context, NumberFormatRepository formats, NumberingService numbering,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var views = await NumberingViews.RulesAsync(
                Sorted(await formats.SearchAsync(caller.ClientId, Filter(module), null, Filter(status), search, cancellationToken)), numbering, cancellationToken);
            return NumberingCsv.File("numbering-rules",
                ["Code", "Rule Name", "Module", "Entity", "Format", "Format Preview", "Next Number", "Starting Number", "Padding Length", "Reset Policy",
                    "Sequence Scope", "Site Code", "Status", "Updated (UTC)", "Updated By"],
                views.Select(v => new[]
                {
                    v.Code, v.RuleName, v.Module, v.Entity, v.NumberFormat, v.FormatPreview, v.NextNumber, v.StartingNumber.ToString(CultureInfo.InvariantCulture),
                    v.PaddingLength?.ToString(CultureInfo.InvariantCulture), v.ResetPolicy, v.SequenceScope, v.SiteCode, v.Status,
                    v.UpdatedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), v.UpdatedBy
                }));
        }, A360Actions.View);

    /// <summary>Format Preview and Example Output for the form as filled in; nothing is saved or taken.</summary>
    private static Task<IResult> PreviewAsync(
        NumberingRuleRequest request, HttpContext context, NumberFormatRepository formats, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var draft = new NumberFormat { Id = "", Code = "", ClientId = caller.ClientId, Status = NumberFormatStatus.Inactive };
            var save = request.ToSave() with
            {
                Code = null, Status = NumberFormatStatus.Inactive, Name = request.RuleName ?? "Preview", Module = request.Module ?? "Preview",
                Pattern = NumberingText.Clean(request.NumberFormat) ?? (request.Segments is { Count: > 0 } ? null : NumberFormatCommands.BlankPattern)
            };
            if (await ConfigurableFormatEndpoints.ApplyAsync(draft, save, formats, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            var view = NumberingViews.Rule(draft, null);
            return Results.Ok(new { view.NumberFormat, view.FormatPreview, view.ExampleOutput, view.Segments, view.PaddingLength, view.SequenceScope });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NumberFormatRepository formats, NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } format
                ? Results.Ok(await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        NumberingRuleRequest request, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (NumberingText.Clean(request.NumberFormat) is null && request.Segments is not { Count: > 0 })
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["NumberFormat"] = ["A number format is required, e.g. WO-{SITE}-{####}"] });
            }

            var saved = await commands.CreateAsync(request.ToSave(), caller, cancellationToken);
            return saved.Format is { } format
                ? Results.Created($"/api/numbering-engine/rules/{format.Id}", await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : Results.ValidationProblem(saved.Errors);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, NumberingRuleRequest request, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.UpdateAsync(id, request.ToSave(), caller, cancellationToken);
            return saved.Format is { } format ? Results.Ok(await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
        }, A360Actions.Edit);

    private static Task<IResult> DuplicateAsync(
        string id, DuplicateNumberingRuleRequest? request, HttpContext context, NumberFormatCommands commands, NumberingService numbering,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.DuplicateAsync(id, request?.Name, request?.Module, request?.Entity, caller, cancellationToken, request?.Status);
            return saved.Format is { } format
                ? Results.Created($"/api/numbering-engine/rules/{format.Id}", await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
        }, A360Actions.Create);

    private static Task<IResult> SetStatusAsync(
        string id, string status, HttpContext context, NumberFormatCommands commands, NumberingService numbering, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await NumberingViews.RuleAsync(await commands.SetStatusAsync(id, status, caller, cancellationToken), numbering, cancellationToken)),
            A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await commands.DeleteAsync(id, caller, cancellationToken) is null ? Results.NotFound() : Results.NoContent(), A360Actions.Delete);

    /// <summary>"All Modules" / "All Status" mean no filter.</summary>
    private static string? Filter(string? value) =>
        NumberingText.Clean(value) is { } v && !v.StartsWith("All ", StringComparison.OrdinalIgnoreCase) && !v.Equals("All", StringComparison.OrdinalIgnoreCase) ? v : null;

    private static List<NumberFormat> Sorted(IEnumerable<NumberFormat> formats) =>
        formats.OrderByDescending(f => f.Status == NumberFormatStatus.Active).ThenBy(f => f.Module, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
}
