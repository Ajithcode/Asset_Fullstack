using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.ComplianceStandard>;

namespace A360.AuditCompliance.Api.ComplianceManagement.RegulationStandards;

/// <summary>The standard form. Code, Name, Category and Version are needed.</summary>
/// <param name="Applicability">What it applies to; left as it is when not sent, unless the category changes.</param>
public sealed record StandardRequest(
    string? Code, string? Name, string? Category, string? Version, string? Status, string? Effective, string? NextReview, string? Owner, string? Issuer, string? Description, List<string?>? Applicability);

public sealed record LifecycleRequest(string? Lifecycle);

public sealed record RequirementRequest(string? Clause, string? Title, string? Status, string? Evidence);

/// <summary>Only what is sent is changed.</summary>
public sealed record StandardSettingsRequest(int? ReviewWindow, bool? HideRetired, bool? AutoCheck);

/// <param name="All">Expired and obsolete ones too, whatever the settings say; for the screen, which hides them itself.</param>
public sealed record StandardFilter(string? Search, string? Category, string? Status, bool? All = null);

/// <summary>A standard's score: how many of the requirements that apply are met.</summary>
public static class StandardRules
{
    public const string Compliant = "Compliant";
    public const string Partial = "Partial";
    public const string NonCompliant = "Non-Compliant";
    public const string NotApplicable = "Not Applicable";
    public const string Current = "Current";
    public static readonly string[] Statuses = [Compliant, Partial, NonCompliant];
    public static readonly string[] RequirementStatuses = [.. Statuses, NotApplicable];
    public static readonly string[] Lifecycles = [Current, "Obsolete", "Expired"];

    /// <summary>Compliant, partial, non-compliant and not applicable.</summary>
    public static int[] Counts(ComplianceStandard s) => [.. RequirementStatuses.Select(status => s.Requirements.Count(r => r.Status == status))];

    /// <summary>Null when no requirement applies: then there is nothing to judge.</summary>
    public static double? Score(ComplianceStandard s) => Counts(s) is var c && c[0] + c[1] + c[2] is > 0 and var judged ? Math.Round(100.0 * c[0] / judged, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>Records a check and gives the standard the status that follows; false when there is nothing to judge.</summary>
    public static bool Check(ComplianceStandard s, DateTime today, string by)
    {
        if (Score(s) is not { } score) return false;
        var result = score >= 90 ? Compliant : score >= 70 ? Partial : NonCompliant;
        var name = string.Concat(s.Code.Where(char.IsAsciiLetterOrDigit).Take(8));
        s.Checks.Insert(0, new ComplianceCheck { Id = $"CHK-{name}-{s.Checks.Count + 1}", Date = today, By = by, Score = score, Result = result });
        s.Status = result;
        return true;
    }
}

public static class RegulationStandardEndpoints
{
    private static readonly string[] AssetClasses = ["Buildings", "MEP Systems", "Fire Systems", "Electrical", "Fleet", "Medical Equip.", "IT & Data"];

    /// <summary>Which asset classes a category applies to (Applicability Mapping).</summary>
    private static readonly Dictionary<string, string[]> CategoryClasses = new()
    {
        ["Asset Management"] = AssetClasses,
        ["Environment"] = ["Buildings", "MEP Systems", "Fleet"],
        ["Health & Safety"] = ["Buildings", "MEP Systems", "Fire Systems", "Electrical", "Fleet", "Medical Equip."],
        ["Fire Safety"] = ["Buildings", "Fire Systems"],
        ["Facilities & Assets"] = ["Buildings", "MEP Systems", "Electrical"],
        ["Quality"] = AssetClasses,
        ["Energy"] = ["Buildings", "MEP Systems", "Electrical"],
        ["Information Security"] = ["IT & Data"],
        ["Risk & Continuity"] = ["Buildings", "Electrical", "IT & Data"],
        ["Food Safety"] = ["Buildings", "MEP Systems"],
        ["Electrical"] = ["Electrical", "MEP Systems"],
        ["HVAC & MEP"] = ["MEP Systems", "Buildings"]
    };

    private static readonly string[] Categories = [.. CategoryClasses.Keys];

    private static readonly string[] Issuers =
        ["ISO", "NFPA", "OSHA", "MC", "FES", "CBA", "PUA", "OSHC", "SRSB", "ASHRAE", "ASME", "CEN", "IEC", "BSI", "Codex", "USGBC", "DPM"];

    public static void MapRegulationStandards(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/standards").WithTags("Compliance Management › Regulation / Standard");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            Categories, StandardRules.Statuses, StandardRules.Lifecycles, StandardRules.RequirementStatuses, Issuers, AssetClasses, CategoryClasses, Owners = await store.Register.UsersAsync(token)
        });
        group.MapGet("/categories", CategoriesAsync);
        group.MapGet("/mapping", MappingAsync);
        group.MapGet("/reviews", ReviewsAsync);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Regulations and standards");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Regulations and standards");
        group.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        group.MapPut("/settings", SaveSettingsAsync);
        group.MapPost("", async (StandardRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, null, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/standards/{added.Id}", await DetailAsync(added, store, token));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => await DetailAsync(await store.GetAsync(key, token), store, token));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapPut("/{key}/lifecycle", SetLifecycleAsync);
        group.MapPut("/{key}/review", ReviewAsync);
        group.MapPost("/{key}/checks", CheckAsync);
        group.MapGet("/{key}/requirements/export", ExportRequirementsAsync).LogsExport(Store.EntityType, "Requirements of a standard");
        group.MapPost("/{key}/requirements", (string key, RequirementRequest request, Store store, CancellationToken token) => SaveRequirementAsync(key, null, request, store, token));
        group.MapPut("/{key}/requirements/{id}", SaveRequirementAsync);
        group.MapDelete("/{key}/requirements/{id}", DeleteRequirementAsync);
        group.MapDelete<ComplianceStandard>();
        group.MapDocuments<ComplianceStandard>();
        group.MapAssets<ComplianceStandard>(StandardRules.Statuses);
    }

    private static object Show(ComplianceStandard s, ComplianceClock clock) => new
    {
        Key = s.Id, s.Code, s.Name, s.Category, Version = s.Edition, s.Status, s.Lifecycle, Effective = s.Effective is { } from ? AuditText.Day(from) : null,
        NextReview = s.NextReview is { } review ? AuditText.Day(review) : null, DaysToReview = s.NextReview is { } due ? clock.DaysTo(due) : (int?)null, s.Owner, s.Issuer, s.Description, s.Applicability,
        Req = StandardRules.Counts(s), Score = StandardRules.Score(s), LinkedAssets = s.Assets.Count, Documents = s.Documents.Count
    };

    private static async Task<object> DetailAsync(ComplianceStandard s, Store store, CancellationToken cancellationToken) => new
    {
        Standard = Show(s, store.Clock),
        Requirements = s.Requirements.OrderBy(r => r.Status switch { StandardRules.NonCompliant => 0, StandardRules.Partial => 1, StandardRules.Compliant => 2, _ => 3 }),
        Checks = s.Checks.Select(c => new { c.Id, Date = AuditText.Day(c.Date), c.By, c.Score, c.Result }), Documents = store.FilesOf(s), Assets = await store.AssetsOfAsync(s, cancellationToken), History = store.HistoryOf(s)
    };

    private static async Task<List<ComplianceStandard>> FilterAsync(StandardFilter filter, Store store, CancellationToken cancellationToken)
    {
        var hide = filter.All != true && (await store.SettingsAsync(cancellationToken)).HideRetired;
        return [.. (await store.ListAsync(cancellationToken)).Where(s => (!hide || s.Lifecycle == StandardRules.Current) && ComplianceText.Is(filter.Category, s.Category) && ComplianceText.Is(filter.Status, s.Status)
            && ComplianceText.Has(filter.Search, s.Code, s.Name, s.Category, s.Owner, s.Issuer))];
    }

    private static async Task<object> ListAsync([AsParameters] StandardFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, s => Show(s, store.Clock));

    /// <summary>The list ordered by next review, the most overdue first and those without a date last.</summary>
    private static async Task<object> ReviewsAsync([AsParameters] StandardFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows([.. (await FilterAsync(filter, store, cancellationToken)).OrderBy(s => s.NextReview ?? DateTime.MaxValue)], page, pageSize, s => Show(s, store.Clock));

    private static async Task<object> MappingAsync([AsParameters] StandardFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await FilterAsync(filter, store, cancellationToken), page, pageSize, s => new { Key = s.Id, s.Code, s.Name, s.Category, Classes = CategoryClasses.GetValueOrDefault(s.Category) ?? [] });

    private static async Task<object> CategoriesAsync(Store store, CancellationToken cancellationToken)
    {
        var all = await store.ListAsync(cancellationToken);
        return Categories.Select(c => (Name: c, Rows: all.Where(s => s.Category == c).ToList())).Where(c => c.Rows.Count > 0).Select(c => new
        {
            c.Name, Total = c.Rows.Count, Compliant = c.Rows.Count(s => s.Status == StandardRules.Compliant), Partial = c.Rows.Count(s => s.Status == StandardRules.Partial), Nc = c.Rows.Count(s => s.Status == StandardRules.NonCompliant)
        }).ToList();
    }

    private static async Task<object> SummaryAsync(Store store, CancellationToken cancellationToken)
    {
        var all = await store.ListAsync(cancellationToken);
        var window = (await store.SettingsAsync(cancellationToken)).ReviewWindow;
        object Of(string status) => new { Count = all.Count(s => s.Status == status), Share = ComplianceText.Share(all.Count(s => s.Status == status), all.Count) };
        return new
        {
            Total = all.Count, Compliant = Of(StandardRules.Compliant), Partial = Of(StandardRules.Partial), NonCompliant = Of(StandardRules.NonCompliant), ReviewWindow = window,
            ReviewsDue = all.Count(s => s.Lifecycle == StandardRules.Current && s.NextReview is { } due && store.Clock.DaysTo(due) >= 0 && store.Clock.DaysTo(due) <= window),
            Retired = all.Count(s => s.Lifecycle != StandardRules.Current)
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] StandardFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("regulations-standards", ["Code", "Regulation / Standard", "Category", "Version", "Status", "Lifecycle", "Effective Date", "Next Review", "Owner", "Issuing Body", "Description"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, s => s.Code, s => s.Id)
                .Select(s => new object?[] { s.Code, s.Name, s.Category, s.Edition, s.Status, s.Lifecycle, s.Effective, s.NextReview, s.Owner, s.Issuer, s.Description }));

    private static async Task<IResult> ExportRequirementsAsync(string key, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("requirements", ["Clause", "Requirement", "Status", "Evidence"],
            (await store.GetAsync(key, cancellationToken)).Requirements.Select(r => new object?[] { r.Clause, r.Title, r.Status, r.Evidence }));

    private static async Task<ComplianceStandard> CreateAsync(StandardRequest request, string? lifecycle, Store store, CancellationToken cancellationToken)
    {
        var standard = new ComplianceStandard();
        var code = await ApplyAsync(request, standard, store, cancellationToken);
        var form = new Form();
        standard.Lifecycle = form.Pick(lifecycle, "Lifecycle", "Lifecycle", StandardRules.Lifecycles, StandardRules.Current);
        form.Check();
        await store.AddAsync(standard, code, "Standard added", cancellationToken);
        return standard;
    }

    private static async Task<object> UpdateAsync(string key, StandardRequest request, Store store, CancellationToken cancellationToken)
    {
        var standard = await store.ForChangeAsync(key, cancellationToken);
        Store.SetCode(standard, await ApplyAsync(request, standard, store, cancellationToken));
        return await SavedAsync(standard, "Standard details updated", store, cancellationToken);
    }

    private static async Task<object> SavedAsync(ComplianceStandard standard, string text, Store store, CancellationToken cancellationToken)
    {
        await store.SaveAsync(standard, text, cancellationToken);
        return await DetailAsync(standard, store, cancellationToken);
    }

    /// <summary>Puts the form on the standard and returns the code it asks for.</summary>
    private static async Task<string> ApplyAsync(StandardRequest request, ComplianceStandard standard, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var code = form.Need(request.Code, "Code", "Code", 50);
        var category = form.Pick(request.Category, "Category", "Category", Categories);
        if (request.Applicability is not null) standard.Applicability = form.List(request.Applicability, "Applicability", "Applicability");
        else if (category != standard.Category) standard.Applicability = [];
        standard.Category = category;
        standard.Name = form.Need(request.Name, "Name", "Name");
        standard.Edition = form.Need(request.Version, "Version", "Version", 50);
        standard.Status = form.Pick(request.Status, "Status", "Status", StandardRules.Statuses, standard.Status ?? StandardRules.Compliant);
        standard.Effective = form.Day(request.Effective, "Effective");
        standard.NextReview = form.Day(request.NextReview, "NextReview");
        standard.Owner = form.Text(request.Owner, "Owner", "Owner", 200) ?? "Compliance Team";
        standard.Issuer = form.Text(request.Issuer, "Issuer", "Issuing body", 200);
        standard.Description = form.Text(request.Description, "Description", "Description", AuditText.MaxNotes);
        if (code.Length > 0 && await store.TakenAsync(code, standard.Id, cancellationToken)) form.Error("Code", "Code already exists");
        form.Check();
        return code;
    }

    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", StandardRules.Statuses);
        form.Check();
        var standard = await store.ForChangeAsync(key, cancellationToken);
        standard.Status = status;
        return await SavedAsync(standard, $"Marked {status}", store, cancellationToken);
    }

    private static async Task<object> SetLifecycleAsync(string key, LifecycleRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var lifecycle = form.Pick(request.Lifecycle, "Lifecycle", "Lifecycle", StandardRules.Lifecycles);
        form.Check();
        var standard = await store.ForChangeAsync(key, cancellationToken);
        standard.Lifecycle = lifecycle;
        return await SavedAsync(standard, $"Set to {lifecycle}", store, cancellationToken);
    }

    /// <summary>Mark Reviewed: the next review is a year from today, and an expired standard is current again.</summary>
    private static async Task<object> ReviewAsync(string key, Store store, CancellationToken cancellationToken)
    {
        var standard = await store.ForChangeAsync(key, cancellationToken);
        standard.NextReview = store.Clock.Today.AddMonths(12);
        if (standard.Lifecycle == "Expired") standard.Lifecycle = StandardRules.Current;
        return await SavedAsync(standard, $"Reviewed – next review {AuditText.Day(standard.NextReview.Value)}", store, cancellationToken);
    }

    private static async Task<object> CheckAsync(string key, Store store, CancellationToken cancellationToken)
    {
        var standard = await store.ForChangeAsync(key, cancellationToken);
        if (!StandardRules.Check(standard, store.Clock.Today, store.Caller.UserName)) throw AuditProblem.Conflict($"{standard.Code} has no requirements to check yet. Add them first.");
        return await SavedAsync(standard, $"Compliance check completed: {standard.Checks[0].Score:0.#}% – {standard.Checks[0].Result}", store, cancellationToken);
    }

    private static async Task<object> SaveRequirementAsync(string key, string? id, RequirementRequest request, Store store, CancellationToken cancellationToken)
    {
        var standard = await store.ForChangeAsync(key, cancellationToken);
        var form = new Form();
        var clause = form.Need(request.Clause, "Clause", "Clause", 50);
        var title = form.Need(request.Title, "Title", "Requirement");
        var status = form.Pick(request.Status, "Status", "Status", StandardRules.RequirementStatuses);
        var evidence = form.Text(request.Evidence, "Evidence", "Evidence", AuditText.MaxNotes);
        if (clause.Length > 0 && standard.Requirements.Exists(r => r.Id != id && AuditText.Same(r.Clause, clause))) form.Error("Clause", $"Clause {clause} is there already");
        form.Check();
        var requirement = id is null ? null : standard.Requirements.Find(r => r.Id == id) ?? throw AuditProblem.NotFound("There is no such requirement.");
        if (requirement is null)
        {
            if (standard.Requirements.Count >= 1000) throw AuditProblem.Conflict("A standard can have at most 1000 requirements.");
            standard.Requirements.Add(requirement = new StandardRequirement { Id = ComplianceText.NewId() });
        }

        (requirement.Clause, requirement.Title, requirement.Status, requirement.Evidence) = (clause, title, status, evidence);
        return await SavedAsync(standard, $"Requirement {clause} {(id is null ? "added" : "updated")}: {status}", store, cancellationToken);
    }

    private static async Task<object> DeleteRequirementAsync(string key, string id, Store store, CancellationToken cancellationToken)
    {
        var standard = await store.ForChangeAsync(key, cancellationToken);
        var requirement = standard.Requirements.Find(r => r.Id == id) ?? throw AuditProblem.NotFound("There is no such requirement.");
        standard.Requirements.Remove(requirement);
        return await SavedAsync(standard, $"Requirement {requirement.Clause} removed", store, cancellationToken);
    }

    private static Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        ComplianceText.ImportAsync(file, row => CreateAsync(new StandardRequest(row["Code"], row["Regulation / Standard", "Name"], row["Category"], row["Version"], row["Status"],
            ComplianceText.ImportDay(row["Effective Date", "Effective"]), ComplianceText.ImportDay(row["Next Review"]), row["Owner"], row["Issuing Body", "Issuer"], row["Description"], null), row["Lifecycle"], store, cancellationToken));

    private static object Settings(ComplianceSettings s) => new { s.ReviewWindow, s.HideRetired, s.AutoCheck };

    private static async Task<object> SaveSettingsAsync(StandardSettingsRequest request, Store store, CancellationToken cancellationToken) =>
        Settings(await store.SaveSettingsAsync((s, form) =>
        {
            s.ReviewWindow = form.OneOf(request.ReviewWindow, s.ReviewWindow, "ReviewWindow", 15, 30, 60, 90);
            s.HideRetired = request.HideRetired ?? s.HideRetired;
            s.AutoCheck = request.AutoCheck ?? s.AutoCheck;
        }, cancellationToken));
}
