using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.NonConformances;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.Certification>;

namespace A360.AuditCompliance.Api.ComplianceManagement.Certifications;

/// <summary>The certificate form. CertNo, Name, Type, Scope and ValidUntil are needed.</summary>
/// <param name="Site">"All Sites" when left out.</param>
/// <param name="IssueDate">Today when left out.</param>
public sealed record CertificationRequest(
    string? CertNo, string? Name, string? Subtitle, string? Type, string? Issuer, string? Scope, string? Site, string? Owner, string? IssueDate, string? ValidUntil);

public sealed record CertificateRenewalRequest(string? Renewal);

/// <summary>Only what is sent is changed.</summary>
public sealed record CertificationSettingsRequest(int? ExpiringWindow, int? ReminderDays, bool? AutoRenewalTask);

public sealed record CertificationFilter(string? Search, string? Type, string? Status, string? Site);

public static class CertificationRules
{
    public const string Valid = "Valid";
    public const string Expiring = "Expiring";
    public const string Expired = "Expired";
    public const string UnderRenewal = "Under Renewal";
    public const string NotStarted = "Not Started";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public static readonly string[] Statuses = [Valid, Expiring, Expired, UnderRenewal];
    public static readonly string[] Renewals = [NotStarted, InProgress, "Submitted", Completed];

    /// <summary>Past its last day it is expired, whatever was set by hand.</summary>
    public static string StatusOf(Certification c, DateTime today, int window)
    {
        if (c.UnderRenewal) return UnderRenewal;
        var days = (c.ValidUntil - today).Days;
        return days < 0 ? Expired : c.StatusSet ?? (days <= window ? Expiring : Valid);
    }

    /// <summary>Valid again from today, for as many whole years as before (at least one).</summary>
    public static void Complete(Certification c, DateTime today)
    {
        var years = Math.Max(1, (int)Math.Round((c.ValidUntil - c.IssueDate).Days / 365.0, MidpointRounding.AwayFromZero));
        (c.IssueDate, c.ValidUntil) = (today, today.AddYears(years));
        (c.UnderRenewal, c.StatusSet, c.Renewal, c.RenewalTaskOn) = (false, null, Completed, null);
    }
}

public static class CertificationEndpoints
{
    private static readonly string[] Types = ["Quality", "Environment", "Health & Safety", "Equipment", "Regulatory", "Operational", "Energy"];
    private static readonly string[] Issuers = ["ISO", "TÜV SÜD", "Fire & Emergency Services", "HACCP Int.", "Bureau Veritas", "Intertek", "MC", "SQCC", "SRSB", "USGBC", "ADAFSA"];
    private static readonly string[] Teams = ["Compliance Team", "Facility Manager", "HSE Officer", "Maintenance Lead", "Quality Manager", "Fire Safety Officer"];

    public static void MapCertifications(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/certifications").WithTags("Compliance Management › Certification");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            Types, Issuers, CertificationRules.Statuses, RenewalStatuses = CertificationRules.Renewals, Teams, Owners = await store.Register.UsersAsync(token), Places = await store.Register.PlacesAsync(token)
        });
        group.MapGet("/issuing-bodies", (string? site, Store store, CancellationToken token) => CardsAsync(c => c.Issuer, site, store, token));
        group.MapGet("/types", (string? site, Store store, CancellationToken token) => CardsAsync(c => c.Type, site, store, token));
        group.MapGet("/calendar", CalendarAsync);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Certifications");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Certifications");
        group.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        group.MapPut("/settings", SaveSettingsAsync);
        group.MapPost("", async (CertificationRequest request, Store store, ComplianceStore<NonConformance> ncs, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/certifications/{added.Id}", await DetailAsync(added, store, ncs, token));
        });
        group.MapGet("/{key}", async (string key, Store store, ComplianceStore<NonConformance> ncs, CancellationToken token) => await DetailAsync(await store.GetAsync(key, token), store, ncs, token));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapPut("/{key}/renewal", SetRenewalAsync);
        group.MapDelete<Certification>();
        group.MapDocuments<Certification>();
        group.MapAssets<Certification>([]);
    }

    private sealed record Context(DateTime Today, int Window, Dictionary<string, int> OpenNcs);

    /// <summary>Open non-conformances per registered asset: a certificate has those of the assets linked to it.</summary>
    private static async Task<Context> ContextAsync(IEnumerable<Certification> shown, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var open = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (shown.Any(c => c.Assets.Count > 0))
        {
            var assets = await store.Register.AssetsAsync(cancellationToken);
            foreach (var nc in (await ncs.ListAsync(cancellationToken)).Where(n => n.Status != NonConformanceRules.Closed))
            {
                if (assets.Find(a => AuditText.Same(a.RegistrationId, nc.Asset) || AuditText.Same(a.Tag, nc.Asset)) is { } asset) open[asset.RegistrationId] = open.GetValueOrDefault(asset.RegistrationId) + 1;
            }
        }

        return new Context(store.Clock.Today, (await store.SettingsAsync(cancellationToken)).ExpiringWindow, open);
    }

    private static int OpenNcOf(Certification c, Context context) => c.Assets.Sum(a => context.OpenNcs.GetValueOrDefault(a.AssetId));

    private static object Show(Certification c, Context context) => new
    {
        Key = c.Id, Id = c.Code, c.CertNo, c.Name, c.Subtitle, c.Type, c.Issuer, c.Scope, Site = c.SiteName ?? ComplianceText.AllSites, c.Owner, IssueDate = AuditText.Day(c.IssueDate), ValidUntil = AuditText.Day(c.ValidUntil),
        DaysLeft = (c.ValidUntil - context.Today).Days, Status = CertificationRules.StatusOf(c, context.Today, context.Window), c.Renewal, RenewalTaskOn = c.RenewalTaskOn is { } on ? AuditText.Day(on) : null,
        OpenNc = OpenNcOf(c, context), LinkedAssets = c.Assets.Count, Documents = c.Documents.Count
    };

    private static async Task<object> DetailAsync(Certification c, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var context = await ContextAsync([c], store, ncs, cancellationToken);
        var days = (c.ValidUntil - context.Today).Days;
        var openNc = OpenNcOf(c, context);
        return new
        {
            Certification = Show(c, context), Checks = new { DocumentsAvailable = c.Documents.Count > 0, WithinValidity = days >= 0, NoOpenNc = openNc == 0, EligibleForRenewal = days <= 180 && openNc == 0 },
            Assets = await store.AssetsOfAsync(c, cancellationToken), Documents = store.FilesOf(c), History = store.HistoryOf(c)
        };
    }

    private static bool At(Certification c, string? site) =>
        AuditText.Clean(site) is not { } wanted || wanted.Equals("All", StringComparison.OrdinalIgnoreCase) || AuditText.Same(c.SiteName ?? ComplianceText.AllSites, wanted) || AuditText.Same(c.SiteId, wanted);

    private static async Task<List<Certification>> FilterAsync(CertificationFilter filter, Store store, CancellationToken cancellationToken)
    {
        var window = (await store.SettingsAsync(cancellationToken)).ExpiringWindow;
        return [.. (await store.ListAsync(cancellationToken)).Where(c => At(c, filter.Site) && ComplianceText.Is(filter.Type, c.Type) && ComplianceText.Is(filter.Status, CertificationRules.StatusOf(c, store.Clock.Today, window))
            && ComplianceText.Has(filter.Search, c.CertNo, c.Name, c.Subtitle, c.Issuer, c.Scope, c.SiteName ?? ComplianceText.AllSites))];
    }

    private static async Task<object> ListAsync([AsParameters] CertificationFilter filter, int? page, int? pageSize, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var rows = await FilterAsync(filter, store, cancellationToken);
        var context = await ContextAsync(rows, store, ncs, cancellationToken);
        return ComplianceText.Rows(rows, page, pageSize, c => Show(c, context));
    }

    private static async Task<object> SummaryAsync(string? site, Store store, CancellationToken cancellationToken)
    {
        var window = (await store.SettingsAsync(cancellationToken)).ExpiringWindow;
        var statuses = (await store.ListAsync(cancellationToken)).Where(c => At(c, site)).Select(c => CertificationRules.StatusOf(c, store.Clock.Today, window)).ToList();
        object Of(string status) => new { Count = statuses.Count(s => s == status), Share = ComplianceText.Share(statuses.Count(s => s == status), statuses.Count) };
        return new
        {
            Total = statuses.Count, ExpiringWindow = window, Valid = Of(CertificationRules.Valid), Expiring = Of(CertificationRules.Expiring), Expired = Of(CertificationRules.Expired), UnderRenewal = Of(CertificationRules.UnderRenewal)
        };
    }

    /// <summary>One card per issuing body or type; "expiring" counts those under renewal too, as the cards do.</summary>
    private static async Task<object> CardsAsync(Func<Certification, string> by, string? site, Store store, CancellationToken cancellationToken)
    {
        var window = (await store.SettingsAsync(cancellationToken)).ExpiringWindow;
        return (await store.ListAsync(cancellationToken)).Where(c => At(c, site)).GroupBy(by, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var statuses = g.Select(c => CertificationRules.StatusOf(c, store.Clock.Today, window)).ToList();
            return new
            {
                Name = g.Key, Total = statuses.Count, Valid = statuses.Count(s => s == CertificationRules.Valid),
                Expiring = statuses.Count(s => s is CertificationRules.Expiring or CertificationRules.UnderRenewal), Expired = statuses.Count(s => s == CertificationRules.Expired)
            };
        }).OrderByDescending(c => c.Total).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What ran out before this month, then the next 12 months by last day.</summary>
    private static async Task<object> CalendarAsync([AsParameters] CertificationFilter filter, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var rows = await FilterAsync(filter, store, cancellationToken);
        var context = await ContextAsync(rows, store, ncs, cancellationToken);
        var first = store.Clock.Today.AddDays(1 - store.Clock.Today.Day);
        IEnumerable<object> Between(DateTime from, DateTime to) => rows.Where(c => c.ValidUntil >= from && c.ValidUntil < to).OrderBy(c => c.ValidUntil).Select(c => Show(c, context));
        return new
        {
            Overdue = Between(DateTime.MinValue, first), Months = Enumerable.Range(0, 12).Select(i => new { Month = AuditText.Day(first.AddMonths(i))[..7], Items = Between(first.AddMonths(i), first.AddMonths(i + 1)) })
        };
    }

    private static async Task<IResult> ExportAsync([AsParameters] CertificationFilter filter, string? codes, Store store, CancellationToken cancellationToken)
    {
        var window = (await store.SettingsAsync(cancellationToken)).ExpiringWindow;
        return AuditText.Csv("certifications", ["Certificate No.", "Certificate Name", "Type", "Issuing Body", "Asset / Scope", "Site", "Issue Date", "Valid Until", "Days Remaining", "Status", "Renewal", "Description", "Owner"],
            ComplianceText.Ticked(await FilterAsync(filter, store, cancellationToken), codes, c => c.Code).Select(c => new object?[]
            {
                c.CertNo, c.Name, c.Type, c.Issuer, c.Scope, c.SiteName ?? ComplianceText.AllSites, c.IssueDate, c.ValidUntil, store.Clock.DaysTo(c.ValidUntil), CertificationRules.StatusOf(c, store.Clock.Today, window), c.Renewal, c.Subtitle, c.Owner
            }));
    }

    private static async Task<Certification> CreateAsync(CertificationRequest request, Store store, CancellationToken cancellationToken)
    {
        var certification = new Certification { Status = "Active" };
        await ApplyAsync(request, certification, store, cancellationToken);
        await store.AddAsync(certification, await store.NumberAsync("compliance-certification", "CERT-", 4, cancellationToken), "Certificate added", cancellationToken);
        return certification;
    }

    private static async Task<object> UpdateAsync(string key, CertificationRequest request, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var certification = await store.ForChangeAsync(key, cancellationToken);
        await ApplyAsync(request, certification, store, cancellationToken);
        await store.SaveAsync(certification, "Certificate details updated", cancellationToken);
        return await DetailAsync(certification, store, ncs, cancellationToken);
    }

    private static async Task ApplyAsync(CertificationRequest request, Certification c, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        c.CertNo = form.Need(request.CertNo, "CertNo", "Certificate no.", 100);
        c.Name = form.Need(request.Name, "Name", "Certificate name");
        c.Subtitle = form.Text(request.Subtitle, "Subtitle", "Description");
        c.Type = form.Pick(request.Type, "Type", "Type", Types);
        c.Issuer = form.Text(request.Issuer, "Issuer", "Issuing body", 200) ?? "ISO";
        c.Scope = form.Need(request.Scope, "Scope", "Asset / scope");
        c.Owner = form.Text(request.Owner, "Owner", "Owner", 200) ?? Teams[0];
        var issued = form.Day(request.IssueDate, "IssueDate") ?? store.Clock.Today;
        var until = form.NeedDay(request.ValidUntil, "ValidUntil", "Valid until");
        if (form.Errors.Count == 0 && until <= issued) form.Error("ValidUntil", "Valid until must be after the issue date");
        var site = form.Text(request.Site, "Site", "Site", 200);
        form.Check();
        if (c.IssueDate != issued || c.ValidUntil != until) c.StatusSet = null;
        (c.IssueDate, c.ValidUntil) = (issued, until);
        await store.PlaceAsync(c, site, "Site", null, cancellationToken);
    }

    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", CertificationRules.Statuses);
        form.Check();
        var c = await store.ForChangeAsync(key, cancellationToken);
        if (status is CertificationRules.Valid or CertificationRules.Expiring && store.Clock.DaysTo(c.ValidUntil) < 0)
            throw AuditProblem.Conflict($"{c.CertNo} ran out on {AuditText.Day(c.ValidUntil)}. Renew it or correct its dates.");
        c.UnderRenewal = status == CertificationRules.UnderRenewal;
        c.StatusSet = c.UnderRenewal ? null : status;
        await store.SaveAsync(c, $"Status set to {status}", cancellationToken);
        return await DetailAsync(c, store, ncs, cancellationToken);
    }

    /// <summary>"In Progress" starts a renewal, "Completed" renews from today for the same number of years.</summary>
    private static async Task<object> SetRenewalAsync(string key, CertificateRenewalRequest request, Store store, ComplianceStore<NonConformance> ncs, CancellationToken cancellationToken)
    {
        var form = new Form();
        var renewal = form.Pick(request.Renewal, "Renewal", "Renewal", CertificationRules.Renewals);
        form.Check();
        var c = await store.ForChangeAsync(key, cancellationToken);
        string text;
        if (renewal == CertificationRules.Completed)
        {
            CertificationRules.Complete(c, store.Clock.Today);
            text = $"Renewed – valid until {AuditText.Day(c.ValidUntil)}";
        }
        else
        {
            text = renewal == CertificationRules.InProgress && !c.UnderRenewal ? "Renewal started" : $"Renewal status set to {renewal}";
            c.Renewal = renewal;
            if (renewal != CertificationRules.NotStarted) (c.UnderRenewal, c.StatusSet) = (true, null);
        }

        await store.SaveAsync(c, text, cancellationToken);
        return await DetailAsync(c, store, ncs, cancellationToken);
    }

    /// <summary>A certificate that is there already (same number and issuing body) isn't added twice.</summary>
    private static async Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken)
    {
        var known = (await store.ListAsync(cancellationToken)).Select(c => (c.CertNo.ToUpperInvariant(), c.Issuer.ToUpperInvariant())).ToHashSet();
        return await ComplianceText.ImportAsync(file, async row =>
        {
            var request = new CertificationRequest(row["Certificate No.", "Cert No"], row["Certificate Name", "Name"], row["Description", "Subtitle"], row["Type"], row["Issuing Body", "Issuer"], row["Asset / Scope", "Scope"],
                row["Site"], row["Owner"], ComplianceText.ImportDay(row["Issue Date"]), ComplianceText.ImportDay(row["Valid Until"]));
            var id = ((request.CertNo ?? "").ToUpperInvariant(), (request.Issuer ?? "ISO").ToUpperInvariant());
            if (known.Contains(id)) throw AuditProblem.Conflict($"{request.CertNo} already exists");
            await CreateAsync(request, store, cancellationToken);
            known.Add(id);
        });
    }

    private static object Settings(ComplianceSettings s) => new { s.ExpiringWindow, ReminderDays = s.CertificateReminderDays, s.AutoRenewalTask };

    private static async Task<object> SaveSettingsAsync(CertificationSettingsRequest request, Store store, CancellationToken cancellationToken) =>
        Settings(await store.SaveSettingsAsync((s, form) =>
        {
            s.ExpiringWindow = form.OneOf(request.ExpiringWindow, s.ExpiringWindow, "ExpiringWindow", 30, 60, 90, 120);
            s.CertificateReminderDays = form.OneOf(request.ReminderDays, s.CertificateReminderDays, "ReminderDays", 30, 60, 90);
            s.AutoRenewalTask = request.AutoRenewalTask ?? s.AutoRenewalTask;
        }, cancellationToken));
}
