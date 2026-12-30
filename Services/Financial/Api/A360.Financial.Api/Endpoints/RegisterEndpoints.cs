using System.Text.Json;
using A360.Financial.Api.Ledger;
using A360.Financial.Api.Registers;
using A360.Financial.Api.Reports;
using A360.Financial.Repository.Repositories;
using MongoDB.Bson;
using static A360.Financial.Api.Endpoints.EndpointSupport;

namespace A360.Financial.Api.Endpoints;

public sealed record ImportRequest(List<Dictionary<string, JsonElement>>? Rows);

public sealed record RegisterQuery(
    string? Site, string? From, string? To, string? Period, string? AsOf, string? Search, string? Sort, bool? Desc, int? Page, int? PageSize, int? Year);

/// <summary>
/// The Financial screens. GET /api/financial/{screen} answers with everything a screen shows: its table (searched, filtered by any column,
/// sorted, paged), the choices for its filters, and its key figures and charts. Amounts are in one currency; null means not known.
/// </summary>
public static class RegisterEndpoints
{
    private const int MaxPageSize = 5000;

    public static void MapRegisterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/financial").WithTags("Financial");
        group.MapGet("/registers", () => Results.Ok(RegisterCatalog.All.Select(d => new
        {
            d.Slug, d.Title, d.KeyField, d.DateField, CanAdd = d.AddRefusal is null, CanEdit = d.EditRefusal is null, CanDelete = d.RemoveRefusal is null,
            Fields = d.Fields.Select(f => new { f.Key, f.Label, Type = f.Type.ToString(), f.Required, f.Options, ReadOnly = f.Computed || f.AssetOwned })
        }))).WithName("GetFinancialRegisters");
        group.MapGet("/{slug}", GetAsync).WithName("GetFinancialScreen");
        group.MapGet("/{slug}/groups", GetGroupsAsync).WithName("GetFinancialGroups");
        group.MapGet("/{slug}/export", ExportAsync).WithName("ExportFinancialRegister");
        group.MapGet("/{slug}/history", GetHistoryAsync).WithName("GetFinancialHistory");
        group.MapPost("/{slug}/import", ImportAsync).WithName("ImportFinancialRows");
        group.MapGet("/{slug}/rows/{**key}", GetRowAsync).WithName("GetFinancialRow");
        group.MapPost("/{slug}/rows", AddAsync).WithName("AddFinancialRow");
        group.MapPut("/{slug}/rows/{**key}", EditAsync).WithName("EditFinancialRow");
        group.MapDelete("/{slug}/rows/{**key}", RemoveAsync).WithName("DeleteFinancialRow");
        group.MapPut("/{slug}/restore/{**key}", RestoreAsync).WithName("RestoreFinancialRow");
        group.MapGet("/depreciation-method/schedule", GetScheduleAsync).WithName("GetDepreciationSchedule");
    }

    private static async Task<(FinancialLedger? Ledger, FinancialCaller? Caller, IResult? Error)> LoadAsync(
        string slug, RegisterQuery query, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken ct)
    {
        if (RegisterCatalog.Find(slug) is null && slug != RegisterCatalog.Reports) return (null, null, Results.NotFound(new { message = $"There is no financial screen '{slug}'." }));
        if (await callers.GetAsync(ct) is not { } caller) return (null, null, AccessUnknown);
        var (period, errors) = Period(slug, query.From, query.To, query.Period);
        errors ??= [];
        var asOf = AsOf(query.AsOf, errors);
        if (query.Year is < 2000 or > 2200) errors["year"] = ["Give a year"];
        return errors.Count > 0 ? (null, null, Results.ValidationProblem(errors)) : (await loader.LoadAsync(slug, caller.Scope(query.Site), period, asOf, ct), caller, null);
    }

    /// <summary>The rows after search and filters (?category=HVAC&amp;status=Pending), sorted.</summary>
    private static List<FinancialRow> Select(FinancialLedger ledger, RegisterDefinition definition, RegisterQuery query, IQueryCollection parameters)
    {
        IEnumerable<FinancialRow> rows = ledger.InPeriod(definition.Slug);
        if (definition.Slug == RegisterCatalog.ReplacementPlanning) rows = LedgerSummaries.DueIn(ledger.Rows(definition.Slug), query.Year);
        // "period" and "site" already chose the rows.
        foreach (var field in definition.Fields.Where(f => f.Type == FieldType.Text && f.Key is not ("period" or "site")))
        {
            if (parameters.TryGetValue(field.Key, out var wanted) && wanted.Where(w => !string.IsNullOrWhiteSpace(w)).ToList() is { Count: > 0 } options)
            {
                rows = rows.Where(r => options.Contains(r.Text(field.Key), StringComparer.OrdinalIgnoreCase));
            }
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            rows = rows.Where(r => definition.Fields.Any(f => f.Type == FieldType.Text && r.Text(f.Key)?.Contains(search, StringComparison.OrdinalIgnoreCase) == true));
        }

        if (query.Sort is not null && definition.Find(query.Sort) is { } sort)
        {
            // Rows without a value come last either way.
            var known = rows.Where(r => r[sort.Key] is not null).ToList();
            var ordered = known.OrderBy(r => r[sort.Key], Comparer<object?>.Create((a, b) => a is string x && b is string y ? StringComparer.OrdinalIgnoreCase.Compare(x, y) : Comparer<object?>.Default.Compare(a, b)));
            return [.. query.Desc == true ? ordered.Reverse() : ordered, .. rows.Where(r => r[sort.Key] is null)];
        }

        return definition.DateField is { } date ? rows.OrderByDescending(r => r.Date(date)).ToList() : rows.ToList();
    }

    private static async Task<IResult> GetAsync(
        string slug, [AsParameters] RegisterQuery query, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken cancellationToken)
    {
        var (ledger, _, error) = await LoadAsync(slug, query, callers, loader, cancellationToken);
        if (ledger is null) return error!;

        var definition = RegisterCatalog.Find(slug);
        var rows = definition is null ? [] : Select(ledger, definition, query, context.Request.Query);
        var size = Math.Clamp(query.PageSize ?? 50, 1, MaxPageSize);
        var page = Math.Clamp(query.Page ?? 1, 1, Math.Max(1, (rows.Count + size - 1) / size));
        var summary = LedgerSummaries.Build(ledger, slug, query.Year);
        return Results.Ok(new
        {
            Slug = definition?.Slug ?? slug, Title = definition?.Title ?? "Financial Reports", ledger.Rates.Currency,
            Period = new { ledger.Period.From, To = ledger.Period.Before?.AddDays(-1), ledger.Period.Label },
            Total = rows.Count, Page = page, PageSize = size,
            Rows = definition is null ? [] : rows.Skip((page - 1) * size).Take(size).Select(r => ScreenRow(ledger, definition, r)).ToList(),
            Filters = definition?.Fields.Where(f => f.Type == FieldType.Text && f.Key is "category" or "location" or "status" or "department" or "site" or "vendor" or "technician"
                    or "maintenanceType" or "laborType" or "cause" or "energySource" or "disposalType" or "assetCategory" or "condition" or "priority" or "type")
                .ToDictionary(f => f.Key, f => ledger.InPeriod(definition.Slug).Select(r => r.Text(f.Key)).OfType<string>().Distinct().Order().ToList()),
            // What the form asks for, and why rows can't be added, changed or deleted here (null = they can).
            Fields = definition is null ? [] : Form(ledger, definition),
            Refusals = new { Add = definition?.AddRefusal, Edit = definition?.EditRefusal, Remove = definition?.RemoveRefusal },
            Summary = summary,
            // Read last: working out the figures is what finds these.
            ledger.Rates.Unconverted
        });
    }

    private static Dictionary<string, object?> ScreenRow(FinancialLedger ledger, RegisterDefinition definition, FinancialRow row)
    {
        var result = Row(definition, row);
        // Not a column: the book value is worked out from the capitalized cost.
        if (definition.Slug == RegisterCatalog.Capitalization) result["bookValue"] = row.Asset is { } asset ? ledger.BookAt(asset, ledger.AsOf).NetBookValue : null;
        return result;
    }

    /// <summary>The fields of the record a new row is stored as: for a table of totals, the single entry behind it.</summary>
    private static IEnumerable<object> Form(FinancialLedger ledger, RegisterDefinition shown)
    {
        var stored = shown.AddsTo is null ? shown : RegisterCatalog.Get(shown.AddsTo);
        return stored.Fields.Where(f => stored == shown || f.Key != stored.KeyField || f.Key == shown.KeyField).Select(f => new
        {
            f.Key, f.Label, Type = f.Type.ToString(), f.Required, Options = Options(ledger, stored, f), Default = Out(f, stored.Defaults.GetValueOrDefault(f.Key)), ReadOnly = f.Computed || f.AssetOwned
        });
    }

    /// <summary>The fixed choices of a field; for an asset category, those the assets have.</summary>
    private static IReadOnlyList<string>? Options(FinancialLedger ledger, RegisterDefinition definition, Field field) => field.Options as IReadOnlyList<string>
        ?? ((field.Key == "assetCategory" || (field.Key == "category" && definition.Slug != RegisterCatalog.PartConsumptions)) && !field.AssetOwned ? ledger.Assets.Select(a => a.Source.Category).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList() : null);

    private static async Task<IResult> GetGroupsAsync(
        string slug, string? by, [AsParameters] RegisterQuery query, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (by is null || definition.Find(by) is not { Type: FieldType.Text } field) return Results.ValidationProblem(new Dictionary<string, string[]> { ["by"] = ["Name a text column to group by"] });
        var (ledger, _, error) = await LoadAsync(slug, query, callers, loader, cancellationToken);
        if (ledger is null) return error!;

        var amounts = ReportFiles.Amounts(definition);
        var rows = Select(ledger, definition, query, context.Request.Query);
        Dictionary<string, decimal?> Totals(IReadOnlyCollection<FinancialRow> of) => amounts.ToDictionary(f => f.Key, f => FinancialLedger.SumOrNull(of.Select(r => r.Number(f.Key))));
        return Results.Ok(new
        {
            By = field.Key, field.Label, ledger.Rates.Currency, Records = rows.Count, Totals = Totals(rows),
            Groups = rows.GroupBy(r => r.Text(field.Key) ?? "-", StringComparer.OrdinalIgnoreCase).Select(g => new { Name = g.Key, Records = g.Count(), Totals = Totals(g.ToList()) })
                .OrderByDescending(g => amounts.Count > 0 ? g.Totals[amounts[0].Key] ?? 0 : g.Records).ThenBy(g => g.Name).ToList()
        });
    }

    private static async Task<IResult> ExportAsync(
        string slug, string? format, string? columns, [AsParameters] RegisterQuery query, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        var type = (format ?? "CSV").Trim().ToUpperInvariant();
        if (!ReportFiles.Formats.Contains(type)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["format"] = [$"Choose one of: {string.Join(", ", ReportFiles.Formats)}"] });
        var (ledger, caller, error) = await LoadAsync(slug, query, callers, loader, cancellationToken);
        if (ledger is null) return error!;

        var chosen = columns?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var table = ReportFiles.Table(ledger, definition.Title, definition.Slug, chosen, query.Site ?? (caller!.Sites is { } sites ? string.Join(", ", sites) : "All"));
        var rows = Select(ledger, definition, query, context.Request.Query);
        table = table with { Rows = rows.Select(r => (IReadOnlyList<object?>)table.Columns.Select(c => r[c.Key]).ToList()).ToList(), Details = table.Details.Select(d => d.Label == "Records" ? (d.Label, $"{rows.Count}") : d).ToList() };
        var file = ReportFiles.Build(table, type, ReportFiles.FileName(definition.Slug, ledger.Now));
        return Results.File(file.Content, file.ContentType, file.FileName);
    }

    private static async Task<IResult> GetRowAsync(string slug, string key, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        return await RowAsync(definition, Key(key), caller, loader, cancellationToken) is { } row ? Results.Ok(row) : Results.NotFound(new { message = "Record not found." });
    }

    private static async Task<Dictionary<string, object?>?> RowAsync(RegisterDefinition definition, string key, FinancialCaller caller, LedgerLoader loader, CancellationToken ct)
    {
        var ledger = await loader.LoadAsync(definition.Slug, caller.Scope(), LedgerLoader.AllTime, cancellationToken: ct);
        return ledger.Rows(definition.Slug).FirstOrDefault(r => r.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase)) is { } row ? Row(definition, row) : null;
    }

    // ----- changes

    private static async Task<IResult> AddAsync(
        string slug, Dictionary<string, JsonElement> body, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, RegisterWriter writer, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var result = await writer.AddAsync(definition, body, Reason(context), caller, cancellationToken);
        if (result.Status != WriteStatus.Done) return Failure(result);
        var stored = RegisterCatalog.Get(result.Register!);
        return Results.Created($"/api/financial/{stored.Slug}/rows/{Uri.EscapeDataString(result.Entry!.Key)}", await RowAsync(stored, result.Entry.Key, caller, loader, cancellationToken));
    }

    private static async Task<IResult> EditAsync(
        string slug, string key, Dictionary<string, JsonElement> body, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, RegisterWriter writer, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var result = await writer.EditAsync(definition, Key(key), body, Reason(context), caller, cancellationToken);
        return result.Status == WriteStatus.Done ? Results.Ok(await RowAsync(definition, Key(key), caller, loader, cancellationToken)) : Failure(result);
    }

    private static async Task<IResult> RemoveAsync(
        string slug, string key, HttpContext context, FinancialCallerAccessor callers, RegisterWriter writer, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var result = await writer.RemoveAsync(definition, Key(key), Reason(context), caller, cancellationToken);
        return result.Status == WriteStatus.Done ? Results.NoContent() : Failure(result);
    }

    private static async Task<IResult> RestoreAsync(
        string slug, string key, HttpContext context, FinancialCallerAccessor callers, LedgerLoader loader, RegisterWriter writer, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var result = await writer.ResetAsync(definition, Key(key), Reason(context), caller, cancellationToken);
        return result.Status == WriteStatus.Done ? Results.Ok(await RowAsync(definition, Key(key), caller, loader, cancellationToken)) : Failure(result);
    }

    private static async Task<IResult> ImportAsync(
        string slug, ImportRequest request, HttpContext context, FinancialCallerAccessor callers, RegisterWriter writer, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (request.Rows is not { Count: > 0 } rows || rows.Count > RegisterWriter.MaxImportRows || rows.Any(r => r is null))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["rows"] = [$"Send 1 to {RegisterWriter.MaxImportRows} rows"] });
        }

        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        return Results.Ok(await writer.ImportAsync(definition, rows, Reason(context), caller, cancellationToken));
    }

    private static IResult Failure(WriteResult result) => result.Status switch
    {
        WriteStatus.Invalid => Results.ValidationProblem(result.Errors!),
        WriteStatus.NotFound => Results.NotFound(new { message = result.Message }),
        WriteStatus.Forbidden => Results.Json(new { message = result.Message }, statusCode: StatusCodes.Status403Forbidden),
        _ => Results.Conflict(new { message = result.Message })
    };

    // ----- history and schedule

    /// <summary>Who changed what in Financial, newest first; for one row with ?key=.</summary>
    private static async Task<IResult> GetHistoryAsync(
        string slug, string? key, int? limit, FinancialCallerAccessor callers, LedgerLoader loader, IFinancialEntryRepository entries, CancellationToken cancellationToken)
    {
        if (RegisterCatalog.Find(slug) is not { } definition) return Results.NotFound(new { message = $"There is no register '{slug}'." });
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        definition = RegisterCatalog.Get(definition.AddsTo ?? definition.EditsTo ?? definition.Slug);
        var ledger = await loader.LoadAsync(RegisterCatalog.DepreciationMethod, new LedgerScope(caller.ClientId), cancellationToken: cancellationToken);
        Dictionary<string, object?> Values(BsonDocument values) => values.ToDictionary(v => v.Name, v => Out(definition.Find(v.Name), BsonValues.FromBson(v.Value)));
        var changes = (await entries.GetAsync([definition.Slug], caller.ClientId, cancellationToken))
            .Where(e => key is null || e.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(e => definition.Shared || FinancialLedger.Covers(caller.Scope(), new FinancialRow(e.Key, ledger.FindAsset(e.AssetId), e.Values.ToDictionary(v => v.Name, v => BsonValues.FromBson(v.Value)))))
            .SelectMany(e => e.History.Select(h => new { e.Key, e.Currency, h.At, h.By, h.Action, h.Reason, From = Values(h.From), To = Values(h.To) }))
            .OrderByDescending(h => h.At).Take(Math.Clamp(limit ?? 200, 1, 1000)).ToList();
        return Results.Ok(changes);
    }

    /// <summary>The year-by-year depreciation of an asset (the most valuable one by default) with a method (its own by default).</summary>
    private static async Task<IResult> GetScheduleAsync(string? assetId, string? method, string? site, FinancialCallerAccessor callers, LedgerLoader loader, CancellationToken cancellationToken)
    {
        if (await callers.GetAsync(cancellationToken) is not { } caller) return AccessUnknown;
        var ledger = await loader.LoadAsync(RegisterCatalog.DepreciationMethod, caller.Scope(site), cancellationToken: cancellationToken);
        if (!string.IsNullOrWhiteSpace(method) && ledger.Rows(RegisterCatalog.DepreciationMethod).All(m => !m.Key.Equals(method.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return Results.NotFound(new { message = $"There is no depreciation method '{method}'." });
        }

        var book = string.IsNullOrWhiteSpace(assetId)
            ? ledger.Assets.Where(a => !a.Disposed).Select(a => ledger.BookAt(a, ledger.Now)).Where(b => b.Cost is not null).MaxBy(b => b.Cost)
            : ledger.FindAsset(assetId) is { InScope: true } asset ? ledger.BookAt(asset, ledger.Now) : null;
        if (book?.Cost is not { } cost) return Results.NotFound(new { message = string.IsNullOrWhiteSpace(assetId) ? "No asset has a cost yet." : "The asset was not found or has no cost." });
        var rule = string.IsNullOrWhiteSpace(method) ? book.Rule : ledger.RuleOf(book.Asset, method.Trim());
        return Results.Ok(new
        {
            AssetId = book.Asset.Key, AssetName = book.Asset.Source.Name, Cost = cost, ledger.Rates.Currency, Method = rule.Method, UsefulLife = rule.LifeYears > 0 ? rule.LifeYears : (double?)null,
            ResidualPercent = rule.SalvagePercent, RatePercent = rule.RatePercent > 0 ? rule.RatePercent : (double?)null, rule.Problem,
            Years = DepreciationCalculator.Schedule(rule, cost, (book.Start ?? ledger.Now).Year)
        });
    }
}
