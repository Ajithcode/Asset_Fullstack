using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Api.Contracts;
using A360.ReportAnalytics.Domain.Entities;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Endpoints.AnalyticsPageEndpoints;

namespace A360.ReportAnalytics.Api.Endpoints;

/// <summary>Value applies to custom KPIs only. For a built-in KPI the module and unit are fixed; they and the direction may be left out.</summary>
public sealed record SaveKpiRequest(string? Name, string? Module, string? Unit, double? Value, double? Target, string? Direction, string? Owner, DateOnly? DueDate);

public sealed record KpiBoardItemDto(string Id, bool Visible);

/// <summary>Items in display order; a hidden KPI has visible = false.</summary>
public sealed record SaveKpiBoardRequest(string? Label, List<KpiBoardItemDto>? Items);

public sealed record KpiBoardResponse(string Key, string Label, string Dashboard, bool Custom, IReadOnlyList<string> Ids, IReadOnlyList<KpiBoardItemDto> Items);

/// <summary>
/// What the KPI Dashboard has beyond the shared page endpoints: KPI definitions (kpis, shared by the tenant), its views with their
/// layout (boards, private to each user) and the tiles' monthly history.
/// </summary>
public static class KpiDashboardEndpoints
{
    private const string EntityType = "KpiDefinition";
    private const int MaxHistoryMonths = 12;
    private const int MaxName = 80;

    private static readonly KpiBoardResponse[] BuiltInBoards =
    [
        Board("executive", "Executive", "Executive KPI Overview", "health", "pm", "utilization", "cost", "openWo", "inspection", "turnover", "oee", "compliance", "onTime", "prediction", "capa"),
        Board("operations", "Operations", "Operations KPI Overview", "oee", "onTime", "utilization", "availability", "openWo", "inspection", "telemetry", "alerts"),
        Board("maintenance", "Maintenance", "Maintenance KPI Overview", "pm", "openWo", "overdueWo", "cost", "mttr", "mtbf", "health", "prediction"),
        Board("finance", "Finance", "Finance KPI Overview", "cost", "capex", "opex", "inventoryValue", "wip", "turnover"),
        Board("custom:my-kpis", "My KPIs", "My KPIs (custom)", "compliance", "capa", "overdueCapa", "expiring", "criticalFindings", "openFindings") with { Custom = true }
    ];

    public static IEndpointRouteBuilder MapKpiDashboardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/kpi-dashboard").WithTags("KPI Dashboard");
        group.MapGet("/options", () => Results.Ok(new { modules = KpiCatalog.Modules, units = KpiCatalog.Units, directions = KpiCatalog.Directions })).WithName("GetKpiOptions");
        group.MapGet("/history", (KpiDashboardPage page, HttpContext http, int? months, int? monthsBack) => HistoryAsync(page, http, months, monthsBack)).WithName("GetKpiHistory");
        group.MapGet("/kpis", KpisAsync).WithName("GetKpiDefinitions");
        group.MapPost("/kpis", CreateKpiAsync).WithName("CreateKpi");
        group.MapPut("/kpis/{id}", UpdateKpiAsync).WithName("UpdateKpi");
        group.MapDelete("/kpis/{id}", DeleteKpiAsync).WithName("DeleteKpi");
        group.MapGet("/boards", BoardsAsync).WithName("GetKpiBoards");
        group.MapPost("/boards", CreateBoardAsync).WithName("CreateKpiBoard");
        group.MapPut("/boards/{key}", SaveBoardAsync).WithName("SaveKpiBoard");
        group.MapDelete("/boards/{key}", DeleteBoardAsync).WithName("DeleteKpiBoard");
        return routes;
    }

    private static KpiBoardResponse Board(string key, string label, string dashboard, params string[] ids) =>
        new(key, label, dashboard, false, ids, ids.Select(id => new KpiBoardItemDto(id, true)).ToList());

    private static async Task<IResult> HistoryAsync(KpiDashboardPage page, HttpContext http, int? months, int? monthsBack)
    {
        if (months is < 2 or > MaxHistoryMonths)
        {
            return Invalid("Months", $"months must be from 2 to {MaxHistoryMonths}");
        }

        if (monthsBack is < 0 or > MaxHistoryMonths)
        {
            return Invalid("MonthsBack", $"monthsBack must be from 0 to {MaxHistoryMonths}");
        }

        var (context, problem) = await ContextAsync(page, http);
        if (context is null)
        {
            return problem!;
        }

        var (labels, series) = await page.HistoryAsync(context, months ?? 6, monthsBack ?? 0);
        return Results.Ok(new { labels, series });
    }

    // ----- KPI definitions -----

    private static async Task<IResult> KpisAsync(HttpContext http, KpiDefinitionRepository kpis)
    {
        var user = User(http);
        return Results.Ok(KpiCatalog.Merge(await kpis.GetForTenantAsync(user?.TenantId, user?.ClientId, http.RequestAborted)));
    }

    private static async Task<IResult> CreateKpiAsync(SaveKpiRequest request, HttpContext http, KpiDefinitionRepository kpis, ISequenceGenerator sequences, IEventLogger log)
    {
        var user = User(http);
        var own = await kpis.GetForTenantAsync(user?.TenantId, user?.ClientId, http.RequestAborted);
        var kpi = new KpiDefinition { IsCustom = true, TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active" };
        if (Apply(request, kpi, own, null) is { } problem)
        {
            return problem;
        }

        kpi.KpiId = $"custom-{await sequences.GetNextValueAsync("kpi_definition", http.RequestAborted):D4}";
        await kpis.CreateAsync(kpi, http.RequestAborted);
        await log.LogAsync(EntityType, kpi.Id, kpi.Name, EventAction.Created, http.RequestAborted);
        return Results.Created($"/api/kpi-dashboard/kpis/{kpi.KpiId}", KpiCatalog.Merge([kpi])[^1]);
    }

    /// <summary>Edits a custom KPI, or sets the tenant's name, target, owner and review date for a built-in one.</summary>
    private static async Task<IResult> UpdateKpiAsync(string id, SaveKpiRequest request, HttpContext http, KpiDefinitionRepository kpis, IEventLogger log)
    {
        var user = User(http);
        var own = await kpis.GetForTenantAsync(user?.TenantId, user?.ClientId, http.RequestAborted);
        var kpi = own.FirstOrDefault(row => row.KpiId == id);
        var builtIn = KpiCatalog.BuiltIn.FirstOrDefault(entry => entry.Id == id);
        if (kpi is null && builtIn is null)
        {
            return Results.NotFound();
        }

        var isNew = kpi is null;
        kpi ??= new KpiDefinition { KpiId = id, TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active" };
        if (Apply(request, kpi, own, builtIn) is { } problem)
        {
            return problem;
        }

        kpi.UpdatedAt = DateTime.UtcNow;
        kpi.UpdatedBy = user?.UserName;
        try
        {
            _ = isNew ? await kpis.CreateAsync(kpi, http.RequestAborted) : await kpis.UpdateAsync(kpi.Id, kpi, http.RequestAborted) ? kpi : null;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = "Someone else just changed this KPI. Reload and try again." });
        }

        await log.LogAsync(EntityType, kpi.Id, kpi.Name, EventAction.Updated, http.RequestAborted);
        return Results.Ok(KpiCatalog.Merge([kpi]).First(entry => entry.Id == id));
    }

    /// <summary>Removes a custom KPI; for a built-in one, puts the defaults back.</summary>
    private static async Task<IResult> DeleteKpiAsync(string id, HttpContext http, KpiDefinitionRepository kpis, IEventLogger log)
    {
        var user = User(http);
        var kpi = (await kpis.GetForTenantAsync(user?.TenantId, user?.ClientId, http.RequestAborted)).FirstOrDefault(row => row.KpiId == id);
        if (kpi is null || !await kpis.DeleteAsync(kpi.Id, http.RequestAborted))
        {
            return Results.NotFound();
        }

        await log.LogAsync(EntityType, kpi.Id, kpi.Name, EventAction.Deleted, http.RequestAborted);
        return Results.NoContent();
    }

    private static IResult? Apply(SaveKpiRequest request, KpiDefinition kpi, IReadOnlyList<KpiDefinition> own, KpiCatalogEntry? builtIn)
    {
        var errors = new Dictionary<string, string[]>();
        string Pick(string field, string? given, string[] allowed)
        {
            var match = allowed.FirstOrDefault(value => string.Equals(value, given?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}"];
            }

            return match ?? string.Empty;
        }

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > MaxName)
        {
            errors["Name"] = [name.Length == 0 ? "Name is required" : $"Name must be {MaxName} characters or fewer"];
        }
        else if (KpiCatalog.Merge(own).Any(other => other.Id != kpi.KpiId && AnalyticsPageContext.Same(other.Name, name)))
        {
            errors["Name"] = ["A KPI with this name already exists"];
        }

        if (request.Target is not { } target || !double.IsFinite(target) || target <= 0)
        {
            errors["Target"] = ["Target must be greater than 0"];
        }

        if (request.Owner?.Trim().Length > MaxName)
        {
            errors["Owner"] = [$"Owner must be {MaxName} characters or fewer"];
        }

        if (builtIn is null)
        {
            kpi.Module = Pick("Module", request.Module, KpiCatalog.Modules);
            kpi.Unit = Pick("Unit", request.Unit, KpiCatalog.Units);
            kpi.Direction = Pick("Direction", request.Direction, KpiCatalog.Directions);
            if (request.Value is { } value && (!double.IsFinite(value) || value < 0))
            {
                errors["Value"] = ["Value must be 0 or more"];
            }

            kpi.Value = request.Value;
        }
        else
        {
            (kpi.Module, kpi.Unit) = (builtIn.Module, builtIn.Unit);
            kpi.Direction = string.IsNullOrWhiteSpace(request.Direction) ? builtIn.Direction : Pick("Direction", request.Direction, KpiCatalog.Directions);
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        kpi.Name = name;
        kpi.Target = request.Target!.Value;
        kpi.Owner = string.IsNullOrWhiteSpace(request.Owner) ? null : request.Owner.Trim();
        kpi.DueDate = request.DueDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        return null;
    }

    // ----- Boards (the screen's views and their layout) -----

    private static async Task<IResult> BoardsAsync(HttpContext http, KpiBoardRepository boards)
    {
        var user = User(http);
        var own = CustomReportAccess.ViewerId(user) is { } owner ? await boards.GetOwnedAsync(owner, user?.TenantId, user?.ClientId, http.RequestAborted) : [];
        return Results.Ok(BuiltInBoards.Select(board => own.FirstOrDefault(row => row.BoardKey == board.Key) is { } saved ? ToResponse(saved) : board)
            .Concat(own.Where(row => BuiltInBoards.All(board => board.Key != row.BoardKey)).Select(ToResponse)).ToList());
    }

    private static async Task<IResult> CreateBoardAsync(SaveKpiBoardRequest request, HttpContext http, KpiBoardRepository boards, KpiDefinitionRepository kpis, ISequenceGenerator sequences)
    {
        var user = User(http);
        if (CustomReportAccess.ViewerId(user) is not { } owner)
        {
            return Results.Unauthorized();
        }

        var board = new KpiBoard { OwnerId = owner, TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active" };
        if (await ApplyAsync(request, board, http, boards, kpis, labelRequired: true) is { } problem)
        {
            return problem;
        }

        board.BoardKey = $"custom:{await sequences.GetNextValueAsync("kpi_board", http.RequestAborted):D4}";
        await boards.CreateAsync(board, http.RequestAborted);
        return Results.Created($"/api/kpi-dashboard/boards/{board.BoardKey}", ToResponse(board));
    }

    private static async Task<IResult> SaveBoardAsync(string key, SaveKpiBoardRequest request, HttpContext http, KpiBoardRepository boards, KpiDefinitionRepository kpis)
    {
        var user = User(http);
        if (CustomReportAccess.ViewerId(user) is not { } owner)
        {
            return Results.Unauthorized();
        }

        var board = (await boards.GetOwnedAsync(owner, user?.TenantId, user?.ClientId, http.RequestAborted)).FirstOrDefault(row => row.BoardKey == key);
        var builtIn = BuiltInBoards.FirstOrDefault(row => row.Key == key);
        if (board is null && builtIn is null)
        {
            return Results.NotFound();
        }

        var isNew = board is null;
        board ??= new KpiBoard
        {
            BoardKey = key, Label = builtIn!.Label, OwnerId = owner, TenantId = user?.TenantId, ClientId = user?.ClientId, CreatedBy = user?.UserName, CreatedAt = DateTime.UtcNow, Status = "Active"
        };
        if (await ApplyAsync(request, board, http, boards, kpis, labelRequired: false) is { } problem)
        {
            return problem;
        }

        board.UpdatedAt = DateTime.UtcNow;
        if (isNew)
        {
            await boards.CreateAsync(board, http.RequestAborted);
        }
        else
        {
            await boards.UpdateAsync(board.Id, board, http.RequestAborted);
        }

        return Results.Ok(ToResponse(board));
    }

    /// <summary>Deletes a view of the user's own; for a built-in view, puts the default layout back.</summary>
    private static async Task<IResult> DeleteBoardAsync(string key, HttpContext http, KpiBoardRepository boards)
    {
        var user = User(http);
        var board = CustomReportAccess.ViewerId(user) is { } owner
            ? (await boards.GetOwnedAsync(owner, user?.TenantId, user?.ClientId, http.RequestAborted)).FirstOrDefault(row => row.BoardKey == key) : null;
        return board is not null && await boards.DeleteAsync(board.Id, http.RequestAborted) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult?> ApplyAsync(
        SaveKpiBoardRequest request, KpiBoard board, HttpContext http, KpiBoardRepository boards, KpiDefinitionRepository kpis, bool labelRequired)
    {
        var label = request.Label?.Trim() ?? (labelRequired ? string.Empty : board.Label);
        if (label.Length is 0 or > MaxName)
        {
            return Invalid("Label", label.Length == 0 ? "Label is required" : $"Label must be {MaxName} characters or fewer");
        }

        var own = await boards.GetOwnedAsync(board.OwnerId, board.TenantId, board.ClientId, http.RequestAborted);
        if (own.Any(other => other.BoardKey != board.BoardKey && AnalyticsPageContext.Same(other.Label, label))
            || BuiltInBoards.Any(other => other.Key != board.BoardKey && AnalyticsPageContext.Same(other.Label, label)))
        {
            return Invalid("Label", "You already have a view with this name");
        }

        var known = KpiCatalog.Merge(await kpis.GetForTenantAsync(board.TenantId, board.ClientId, http.RequestAborted)).Select(entry => entry.Id).ToHashSet();
        var items = request.Items ?? [];
        if (items.Count == 0 || items.FirstOrDefault(item => !known.Contains(item.Id)) is not null || items.DistinctBy(item => item.Id).Count() != items.Count)
        {
            return Invalid("Items", "Items must list existing KPI ids once each");
        }

        board.Label = label;
        board.Items = items.Select(item => new KpiBoardItem { Id = item.Id, Visible = item.Visible }).ToList();
        return null;
    }

    private static KpiBoardResponse ToResponse(KpiBoard board)
    {
        var builtIn = BuiltInBoards.FirstOrDefault(row => row.Key == board.BoardKey);
        return new KpiBoardResponse(board.BoardKey, board.Label, builtIn?.Dashboard ?? board.Label, builtIn?.Custom ?? true,
            board.Items.Where(item => item.Visible).Select(item => item.Id).ToList(), board.Items.Select(item => new KpiBoardItemDto(item.Id, item.Visible)).ToList());
    }

    private static IResult Invalid(string field, string message) => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
