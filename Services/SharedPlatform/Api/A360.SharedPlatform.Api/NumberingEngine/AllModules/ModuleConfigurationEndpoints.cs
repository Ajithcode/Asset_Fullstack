using System.Globalization;
using A360.Repository.Sequences;
using A360.Security;

namespace A360.SharedPlatform.Api.NumberingEngine.AllModules;

/// <summary>
/// The "Configure Module" form: ModuleEntity is the record type ("Goods Return"), ModuleGroup the module ("Inventory").
/// PaddingLength is "Sequence (Padding)"; ScopeCode fills {SITE} when a module passes no site. On PUT a field left out
/// keeps its value.
/// </summary>
public sealed record ModuleConfigurationRequest(
    string? ModuleEntity,
    string? ModuleGroup,
    string? NumberFormat,
    int? PaddingLength,
    string? ResetPolicy,
    string? ScopeCode,
    string? Status,
    string? SequenceScope = null,
    long? StartingNumber = null,
    string? RuleName = null,
    string? Description = null,
    IReadOnlyList<FormatSegment>? Segments = null,
    Dictionary<string, string>? ContextDefaults = null)
{
    public SaveNumberFormatRequest ToSave() => new(
        null, RuleName, Description, Status, ModuleGroup, ModuleEntity, NumberFormat, null, StartingNumber, null, ResetPolicy, null, ContextDefaults, null,
        PaddingLength, SequenceScope, ScopeCode, Segments);
}

/// <summary>A row of "Module Numbering Configuration". Status: Active (numbered by a format or an Administration sequence), Inactive (only inactive formats) or Pending (nothing set up, or a format still marked Pending: the module's built-in default).</summary>
public sealed record ModuleConfigurationRow(
    int Index,
    string? Id,
    string ModuleEntity,
    string Entity,
    string ModuleGroup,
    string? RuleName,
    string? NumberFormat,
    string? NextNumber,
    int? Sequence,
    string? ResetPolicy,
    string? SequenceScope,
    string? ScopeCode,
    string Status,
    string Source,
    string Rule,
    long IssuedCount,
    string? LastNumber,
    DateTime? LastIssuedAt);

public static class ModuleConfigurationStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";
    public const string Pending = "Pending";

    public static readonly string[] All = [Active, Inactive, Pending];
}

/// <summary>
/// Numbering Engine › All Modules › Module Numbering Configuration: every numbered record type of every module with its
/// format, next number, padding and reset, the cards (Total Modules / Configured / Pending / Inactive), Configure
/// (creates or updates the client's format for the module + entity), the export, and get / change / remove one
/// configuration by its format id. Removing it sends the record type back to its Administration sequence or the module's
/// own default (it stays listed as Pending).
/// </summary>
public static class ModuleConfigurationEndpoints
{
    public static void MapModuleConfigurationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/numbering-engine/modules/configuration").WithTags("Numbering Engine · All Modules");
        group.MapGet("", ListAsync).WithName("GetModuleNumberingConfiguration");
        group.MapGet("/summary", SummaryAsync).WithName("GetModuleNumberingSummary");
        group.MapGet("/groups", GroupsAsync).WithName("GetModuleNumberingGroups");
        group.MapGet("/export", ExportAsync).WithName("ExportModuleNumberingConfiguration");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewModuleNumbering");
        group.MapGet("/{id}", GetAsync).WithName("GetModuleNumbering");
        group.MapPost("", ConfigureAsync).WithName("ConfigureModuleNumbering");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateModuleNumbering");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteModuleNumbering");
    }

    private static Task<IResult> ListAsync(
        string? search, string? group, string? status, int? page, int? pageSize, HttpContext context, NumberingCatalog catalog, NumberFormatRepository formats,
        NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = await RowsAsync(caller.ClientId, catalog, formats, numbering, cancellationToken);
            var filtered = Filtered(rows, search, group, status);
            var (p, size) = NumberingPaging.Of(page, pageSize);
            return Results.Ok(new
            {
                Items = filtered.Skip((p - 1) * size).Take(size).ToList(),
                Total = filtered.Count,
                Page = p,
                PageSize = size,
                Pages = (filtered.Count + size - 1) / size,
                Summary = Summary(rows)
            });
        }, A360Actions.View);

    private static Task<IResult> SummaryAsync(
        HttpContext context, NumberingCatalog catalog, NumberFormatRepository formats, NumberingService numbering, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(Summary(await RowsAsync(caller.ClientId, catalog, formats, numbering, cancellationToken))), A360Actions.View);

    private static Task<IResult> GroupsAsync(
        HttpContext context, NumberingCatalog catalog, IConfiguration configuration, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Groups = await catalog.ModuleGroupsAsync(caller.ClientId, configuration, cancellationToken),
            Statuses = ModuleConfigurationStatus.All,
            ResetPolicies = NumberResetFrequencies.All,
            SequenceScopes = NumberFormatTemplate.Scopes.All,
            PaddingLengths = Enumerable.Range(1, 12),
            QuickTokens = new[] { "{YYYY}", "{MM}", "{DD}", "{SITE}", "{WH}", "{DEPT}", "{#####}" }
        }), A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? search, string? group, string? status, HttpContext context, NumberingCatalog catalog, NumberFormatRepository formats, NumberingService numbering,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = Filtered(await RowsAsync(caller.ClientId, catalog, formats, numbering, cancellationToken), search, group, status);
            return NumberingCsv.File("module-numbering",
                ["#", "Module / Entity", "Module Group", "Number Format", "Next Number", "Sequence", "Reset", "Sequence Scope", "Scope Code", "Status", "Source",
                    "Issued", "Last Number"],
                rows.Select(r => new[]
                {
                    r.Index.ToString(CultureInfo.InvariantCulture), r.ModuleEntity, r.ModuleGroup, r.NumberFormat, r.NextNumber,
                    r.Sequence?.ToString(CultureInfo.InvariantCulture), r.ResetPolicy, r.SequenceScope, r.ScopeCode, r.Status, r.Source,
                    r.IssuedCount.ToString(CultureInfo.InvariantCulture), r.LastNumber
                }));
        }, A360Actions.View);

    /// <summary>"Next number preview" of the form; nothing is saved.</summary>
    private static Task<IResult> PreviewAsync(
        ModuleConfigurationRequest request, HttpContext context, NumberFormatRepository formats, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var draft = new NumberFormat { Id = "", Code = "", ClientId = caller.ClientId, Status = NumberFormatStatus.Inactive };
            var save = request.ToSave() with
            {
                Status = NumberFormatStatus.Inactive, Name = request.RuleName ?? "Preview", Module = request.ModuleGroup ?? "Preview",
                RecordType = request.ModuleEntity ?? "Preview"
            };
            if (await ConfigurableFormatEndpoints.ApplyAsync(draft, save, formats, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            var view = NumberingViews.Rule(draft, null);
            return Results.Ok(new { NextNumberPreview = view.FormatPreview, view.ExampleOutput, view.NumberFormat, view.PaddingLength });
        }, A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NumberFormatRepository formats, NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await formats.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } format
                ? Results.Ok(await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : Results.NotFound(), A360Actions.View);

    /// <summary>Configure: updates the client's own format for the module group + entity (the active one, else the newest), or creates one ("{Entity} No.").</summary>
    private static Task<IResult> ConfigureAsync(
        ModuleConfigurationRequest request, HttpContext context, NumberFormatRepository formats, NumberFormatCommands commands,
        NumberedRecordTypeRepository catalog, NumberingService numbering, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            if (NumberingText.Clean(request.ModuleEntity) is not { Length: <= 80 } entity) errors["ModuleEntity"] = ["Module / Entity is required (at most 80 characters), e.g. Goods Return"];
            if (NumberingText.Clean(request.ModuleGroup) is not { Length: <= 80 } group) errors["ModuleGroup"] = ["Pick the module group"];
            if (NumberingText.Clean(request.NumberFormat) is null && request.Segments is not { Count: > 0 }) errors["NumberFormat"] = ["A number format is required, e.g. GR-{YYYY}-{#####}"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            entity = NumberingText.Clean(request.ModuleEntity)!;
            group = NumberingText.Clean(request.ModuleGroup)!;
            var existing = (await formats.SearchAsync(caller.ClientId, group, entity, null, null, cancellationToken))
                .Where(f => f.ClientId == caller.ClientId)
                .OrderByDescending(f => f.Status == NumberFormatStatus.Active).ThenByDescending(f => f.UpdatedAt).FirstOrDefault();

            var save = request.ToSave() with { Module = group, RecordType = entity };
            NumberFormatSave saved;
            if (existing is not null)
            {
                saved = await commands.UpdateAsync(existing.Id, save, caller, cancellationToken);
            }
            else
            {
                saved = await commands.CreateAsync(save with { Name = NumberingText.Clean(request.RuleName) ?? $"{entity} No." }, caller, cancellationToken);
            }

            if (saved.Format is not { } format)
            {
                return saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
            }

            // Keep the entity listed (as Pending) even if its format is removed later.
            await catalog.RegisterAsync(group, entity, caller.ClientId, null, null, null, caller.Actor.Name, cancellationToken);
            var view = await NumberingViews.RuleAsync(format, numbering, cancellationToken);
            return existing is null ? Results.Created($"/api/numbering-engine/modules/configuration/{format.Id}", view) : Results.Ok(view);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, ModuleConfigurationRequest request, HttpContext context, NumberFormatCommands commands, NumberingService numbering,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var saved = await commands.UpdateAsync(id, request.ToSave(), caller, cancellationToken);
            return saved.Format is { } format ? Results.Ok(await NumberingViews.RuleAsync(format, numbering, cancellationToken))
                : saved.Errors.Count > 0 ? Results.ValidationProblem(saved.Errors) : Results.NotFound();
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NumberFormatCommands commands, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await commands.DeleteAsync(id, caller, cancellationToken) is null ? Results.NotFound() : Results.NoContent(), A360Actions.Delete);

    /// <summary>Every record type (catalogue, formats of any status, Administration sequences) with how it is numbered now.</summary>
    public static async Task<IReadOnlyList<ModuleConfigurationRow>> RowsAsync(
        string? clientId, NumberingCatalog catalog, NumberFormatRepository formats, NumberingService numbering, CancellationToken cancellationToken)
    {
        var all = await formats.SearchAsync(clientId, null, null, null, null, cancellationToken);
        var types = (await catalog.RecordTypesAsync(clientId, cancellationToken)).ToList();
        foreach (var format in all.Where(f => !types.Any(t => Same(t.Module, f.Module) && Same(t.RecordType, f.RecordType))))
        {
            types.Add(new CatalogRecordType(format.Module, format.RecordType, null, null, null, 0, null, null, null));
        }

        var rows = new List<ModuleConfigurationRow>();
        foreach (var type in types.OrderBy(t => t.Module, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.RecordType, StringComparer.OrdinalIgnoreCase))
        {
            var peek = await numbering.PeekAsync(type.Module, type.RecordType, clientId, null, type.DefaultCounter, cancellationToken);
            var format = peek.Rule.Source == NumberingRule.FormatSource
                ? all.FirstOrDefault(f => f.Id == peek.Rule.Id)
                : all.Where(f => Same(f.Module, type.Module) && Same(f.RecordType, type.RecordType)).OrderByDescending(f => f.UpdatedAt).FirstOrDefault();
            var status = peek.Rule.Source != NumberingRule.DefaultSource ? ModuleConfigurationStatus.Active
                : format is not null && format.Status != NumberFormatStatus.Pending ? ModuleConfigurationStatus.Inactive
                : ModuleConfigurationStatus.Pending;
            var view = format is null ? null : NumberingViews.Rule(format, peek.Rule.Source == NumberingRule.FormatSource ? peek.NextNumber : null);
            rows.Add(new ModuleConfigurationRow(
                rows.Count + 1, format?.Id, $"{type.RecordType} ({type.Module})", type.RecordType, type.Module, view?.RuleName,
                view?.NumberFormat ?? (peek.Rule.Source == NumberingRule.SequenceSource ? peek.Rule.Description : null),
                peek.NextNumber ?? type.Example, view?.PaddingLength, view?.ResetPolicy, view?.SequenceScope, view?.SiteCode, status, peek.Rule.Source,
                peek.Rule.Description, type.IssuedCount, type.LastNumber, type.LastIssuedAt));
        }

        return rows;
    }

    private static object Summary(IReadOnlyList<ModuleConfigurationRow> rows) => new
    {
        TotalModules = rows.Count,
        Configured = rows.Count(r => r.Status == ModuleConfigurationStatus.Active),
        Pending = rows.Count(r => r.Status == ModuleConfigurationStatus.Pending),
        Inactive = rows.Count(r => r.Status == ModuleConfigurationStatus.Inactive),
        ModuleGroups = rows.Select(r => r.ModuleGroup.ToLowerInvariant()).Distinct().Count()
    };

    private static List<ModuleConfigurationRow> Filtered(IReadOnlyList<ModuleConfigurationRow> rows, string? search, string? group, string? status)
    {
        var text = NumberingText.Clean(search);
        var g = NumberingText.Clean(group) is { } gg && !gg.StartsWith("All", StringComparison.OrdinalIgnoreCase) ? gg : null;
        var s = NumberingText.Clean(status) is { } ss && !ss.StartsWith("All", StringComparison.OrdinalIgnoreCase) ? ss : null;
        return rows.Where(r =>
                (g is null || Same(r.ModuleGroup, g))
                && (s is null || Same(r.Status, s) || (Same(s, "Configured") && r.Status == ModuleConfigurationStatus.Active))
                && (text is null || r.ModuleEntity.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || r.NumberFormat?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
                    || r.NextNumber?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
