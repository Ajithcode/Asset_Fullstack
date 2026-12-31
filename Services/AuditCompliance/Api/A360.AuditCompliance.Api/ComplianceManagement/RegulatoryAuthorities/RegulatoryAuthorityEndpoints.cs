using System.Net.Mail;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.Repository.Activity;
using Store = A360.AuditCompliance.Api.ComplianceManagement.Shared.ComplianceStore<A360.AuditCompliance.Domain.ComplianceManagement.RegulatoryAuthority>;

namespace A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;

/// <summary>The authority form. Code, Name and Category are needed.</summary>
/// <param name="Scope">The compliance scope lines; left as they are when not sent.</param>
public sealed record AuthorityRequest(string? Code, string? Name, string? Country, string? Category, string? Status, string? Website, string? Description, List<string?>? Scope);

public sealed record StatusRequest(string? Status);

public sealed record ContactRequest(string? Dept, string? Email, string? Phone);

public sealed record RegulationRequest(string? Name, string? Ref, string? Frequency);

/// <param name="Regulation">The reference number of one of the authority's regulations.</param>
/// <param name="Frequency">The regulation's when left out.</param>
/// <param name="NextDue">Needed unless the frequency is "On Change".</param>
public sealed record ObligationRequest(string? Title, string? Regulation, string? Frequency, string? Owner, string? NextDue);

/// <summary>Only what is sent is changed.</summary>
public sealed record AuthoritySettingsRequest(bool? ShowInactive, int? ReminderDays, bool? EmailDigest);

/// <param name="All">Inactive ones too, whatever the settings say; for the screen, which hides them itself.</param>
public sealed record AuthorityFilter(string? Search, string? Country, string? Status, bool? All = null);

public static class RegulatoryAuthorityEndpoints
{
    private const string Active = "Active";
    private static readonly string[] Statuses = [Active, "Inactive"];
    private static readonly string[] Countries = ["India", "USA", "UK", "Singapore"];

    private static readonly string[] Categories =
    [
        "Facilities & Assets", "Fire & Life Safety", "Workplace & Labor", "Health & Safety", "Healthcare Assets", "Environment",
        "Utilities", "Quality & Standards", "Fleet & Transport", "Radiation Safety"
    ];

    public static void MapRegulatoryAuthorities(this IEndpointRouteBuilder module)
    {
        var group = module.MapGroup("/authorities").WithTags("Compliance Management › Regulatory Authority");
        group.MapGet("", ListAsync);
        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/options", async (Store store, CancellationToken token) => new
        {
            Statuses, Countries, Categories, ObligationRules.Frequencies, ObligationStatuses = ObligationRules.Statuses, Owners = await store.Register.UsersAsync(token)
        });
        group.MapGet("/regulations", RegulationsAsync);
        group.MapGet("/obligations", ObligationsAsync);
        group.MapGet("/calendar", CalendarAsync);
        group.MapGet("/export", ExportAsync).LogsExport(Store.EntityType, "Regulatory authorities");
        group.MapGet("/regulations/export", ExportRegulationsAsync).LogsExport(Store.EntityType, "Authority regulations");
        group.MapGet("/obligations/export", ExportObligationsAsync).LogsExport(Store.EntityType, "Authority obligations");
        group.MapPost("/import", ImportAsync).DisableAntiforgery().LogsImport(Store.EntityType, "Regulatory authorities");
        group.MapGet("/settings", async (Store store, CancellationToken token) => Settings(await store.SettingsAsync(token)));
        group.MapPut("/settings", SaveSettingsAsync);
        group.MapPost("", async (AuthorityRequest request, Store store, CancellationToken token) =>
        {
            var added = await CreateAsync(request, store, token);
            return Results.Created($"{ComplianceManagementModule.Route}/authorities/{added.Id}", await DetailAsync(added, store, token));
        });
        group.MapGet("/{key}", async (string key, Store store, CancellationToken token) => await DetailAsync(await store.GetAsync(key, token), store, token));
        group.MapPut("/{key}", UpdateAsync);
        group.MapPut("/{key}/status", SetStatusAsync);
        group.MapGet("/{key}/regulations/export", ExportOneAsync).LogsExport(Store.EntityType, "Regulations of one authority");
        group.MapPost("/{key}/contacts", (string key, ContactRequest request, Store store, CancellationToken token) => SaveContactAsync(key, null, request, store, token));
        group.MapPut("/{key}/contacts/{id}", SaveContactAsync);
        group.MapDelete("/{key}/contacts/{id}", DeleteContactAsync);
        group.MapPost("/{key}/regulations", (string key, RegulationRequest request, Store store, CancellationToken token) => SaveRegulationAsync(key, null, request, store, token));
        group.MapPut("/{key}/regulations/{id}", SaveRegulationAsync);
        group.MapDelete("/{key}/regulations/{id}", DeleteRegulationAsync);
        group.MapPost("/{key}/obligations", (string key, ObligationRequest request, Store store, CancellationToken token) => SaveObligationAsync(key, null, request, store, token));
        group.MapPut("/{key}/obligations/{id}", SaveObligationAsync);
        group.MapPut("/{key}/obligations/{id}/status", SetObligationStatusAsync);
        group.MapDelete("/{key}/obligations/{id}", DeleteObligationAsync);
        group.MapDelete<RegulatoryAuthority>();
        group.MapAssets<RegulatoryAuthority>(ObligationRules.Statuses);
    }

    // ---- what the screens show

    private sealed record ObligationRow(string Id, string Authority, string AuthorityKey, string Title, string? Regulation, string Frequency, string? NextDue, string? Owner, string Status, string? LastDone, int Number);

    private static string IdOf(RegulatoryAuthority a, Obligation o) => $"{a.Code}-OB-{o.Number:D3}";

    private static List<ObligationRow> ObligationsOf(RegulatoryAuthority a, ComplianceSettings settings, DateTime today) =>
    [
        .. a.Obligations.Select(o => new ObligationRow(IdOf(a, o), a.Code, a.Id, o.Title, a.Regulations.Find(r => r.Id == o.RegulationId)?.Ref, o.Frequency,
                o.NextDue is { } due ? AuditText.Day(due) : null, o.Owner, ObligationRules.StatusOf(o, today, settings.ObligationReminderDays), o.LastDone is { } done ? AuditText.Day(done) : null, o.Number))
            .OrderBy(o => Rank(o.Status)).ThenBy(o => o.NextDue ?? "9999", StringComparer.Ordinal).ThenBy(o => o.Id, StringComparer.Ordinal)
    ];

    private static int Rank(string status) => status switch { ObligationRules.NonCompliant => 0, ObligationRules.DueSoon => 1, _ => 2 };

    private static object Show(RegulatoryAuthority a, ComplianceSettings settings, DateTime today)
    {
        var obligations = ObligationsOf(a, settings, today);
        return new
        {
            Key = a.Id, a.Code, a.Name, a.Country, a.Category, a.Status, a.Website, a.Description, a.Contacts, a.Scope, a.Regulations, Obligations = obligations.Count,
            DueSoon = obligations.Count(o => o.Status == ObligationRules.DueSoon), NonCompliant = obligations.Count(o => o.Status == ObligationRules.NonCompliant), LinkedAssets = a.Assets.Count
        };
    }

    private static async Task<object> DetailAsync(RegulatoryAuthority a, Store store, CancellationToken cancellationToken)
    {
        var settings = await store.SettingsAsync(cancellationToken);
        return new
        {
            Authority = Show(a, settings, store.Clock.Today), Obligations = ObligationsOf(a, settings, store.Clock.Today), Assets = await store.AssetsOfAsync(a, cancellationToken), History = store.HistoryOf(a)
        };
    }

    private static async Task<(List<RegulatoryAuthority> Rows, ComplianceSettings Settings)> FilterAsync(AuthorityFilter filter, bool search, Store store, CancellationToken cancellationToken)
    {
        var settings = await store.SettingsAsync(cancellationToken);
        return ([.. (await store.ListAsync(cancellationToken)).Where(a => (settings.ShowInactive || filter.All == true || a.Status == Active) && ComplianceText.Is(filter.Country, a.Country) && ComplianceText.Is(filter.Status, a.Status)
            && (!search || ComplianceText.Has(filter.Search, a.Code, a.Name, a.Country, a.Category)))], settings);
    }

    private static async Task<object> ListAsync([AsParameters] AuthorityFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken)
    {
        var (rows, settings) = await FilterAsync(filter, true, store, cancellationToken);
        return ComplianceText.Rows(rows, page, pageSize, a => Show(a, settings, store.Clock.Today));
    }

    private static async Task<object> SummaryAsync(Store store, CancellationToken cancellationToken)
    {
        var settings = await store.SettingsAsync(cancellationToken);
        var all = await store.ListAsync(cancellationToken);
        var statuses = all.SelectMany(a => a.Obligations).Select(o => ObligationRules.StatusOf(o, store.Clock.Today, settings.ObligationReminderDays)).ToList();
        object Of(string status) => new { Count = statuses.Count(s => s == status), Share = ComplianceText.Share(statuses.Count(s => s == status), statuses.Count) };
        return new
        {
            Authorities = all.Count, Regulations = all.Sum(a => a.Regulations.Count), Obligations = statuses.Count,
            Compliant = Of(ObligationRules.Compliant), DueSoon = Of(ObligationRules.DueSoon), NonCompliant = Of(ObligationRules.NonCompliant)
        };
    }

    private static async Task<List<(RegulatoryAuthority Authority, AuthorityRegulation Regulation)>> RegulationRowsAsync(AuthorityFilter filter, Store store, CancellationToken cancellationToken) =>
        [.. (await FilterAsync(filter, false, store, cancellationToken)).Rows.SelectMany(a => a.Regulations.Select(r => (a, r))).Where(x => ComplianceText.Has(filter.Search, x.r.Name, x.r.Ref, x.a.Code, x.a.Name))];

    private static async Task<object> RegulationsAsync([AsParameters] AuthorityFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await RegulationRowsAsync(filter, store, cancellationToken), page, pageSize,
            x => new { x.Regulation.Id, x.Regulation.Ref, x.Regulation.Name, x.Regulation.Frequency, Authority = x.Authority.Code, AuthorityName = x.Authority.Name, AuthorityKey = x.Authority.Id });

    private static async Task<List<ObligationRow>> ObligationRowsAsync(AuthorityFilter filter, Store store, CancellationToken cancellationToken)
    {
        var (rows, settings) = await FilterAsync(filter, false, store, cancellationToken);
        return [.. rows.SelectMany(a => ObligationsOf(a, settings, store.Clock.Today)).Where(o => ComplianceText.Has(filter.Search, o.Id, o.Title, o.Regulation, o.Authority, o.Owner))
            .OrderBy(o => Rank(o.Status)).ThenBy(o => o.NextDue ?? "9999", StringComparer.Ordinal)];
    }

    private static async Task<object> ObligationsAsync([AsParameters] AuthorityFilter filter, int? page, int? pageSize, Store store, CancellationToken cancellationToken) =>
        ComplianceText.Rows(await ObligationRowsAsync(filter, store, cancellationToken), page, pageSize, o => o);

    /// <summary>The next 12 months, this one included, with what is due in each.</summary>
    private static async Task<object> CalendarAsync([AsParameters] AuthorityFilter filter, Store store, CancellationToken cancellationToken)
    {
        var rows = await ObligationRowsAsync(filter, store, cancellationToken);
        var first = store.Clock.Today.AddDays(1 - store.Clock.Today.Day);
        return Enumerable.Range(0, 12).Select(i => AuditText.Day(first.AddMonths(i))[..7]).Select(m => new { Month = m, Items = rows.Where(o => o.NextDue?.StartsWith(m, StringComparison.Ordinal) == true) }).ToList();
    }

    private static async Task<IResult> ExportAsync([AsParameters] AuthorityFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("regulatory-authorities", ["Authority Code", "Regulatory Authority", "Country", "Category", "Status", "Regulations", "Obligations", "Website", "Description"],
            ComplianceText.Ticked((await FilterAsync(filter, true, store, cancellationToken)).Rows, codes, a => a.Code, a => a.Id)
                .Select(a => new object?[] { a.Code, a.Name, a.Country, a.Category, a.Status, a.Regulations.Count, a.Obligations.Count, a.Website, a.Description }));

    private static async Task<IResult> ExportRegulationsAsync([AsParameters] AuthorityFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("authority-regulations", ["Reference No.", "Regulation / Standard", "Authority", "Compliance Frequency"],
            ComplianceText.Ticked(await RegulationRowsAsync(filter, store, cancellationToken), codes, x => x.Regulation.Id, x => x.Regulation.Ref).Select(x => new object?[] { x.Regulation.Ref, x.Regulation.Name, x.Authority.Code, x.Regulation.Frequency }));

    private static async Task<IResult> ExportObligationsAsync([AsParameters] AuthorityFilter filter, string? codes, Store store, CancellationToken cancellationToken) =>
        AuditText.Csv("authority-obligations", ["ID", "Obligation", "Authority", "Regulation", "Frequency", "Next Due", "Owner", "Status"],
            ComplianceText.Ticked(await ObligationRowsAsync(filter, store, cancellationToken), codes, o => o.Id, o => $"{o.AuthorityKey}-{o.Number}").Select(o => new object?[] { o.Id, o.Title, o.Authority, o.Regulation, o.Frequency, o.NextDue, o.Owner, o.Status }));

    private static async Task<IResult> ExportOneAsync(string key, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.GetAsync(key, cancellationToken);
        return AuditText.Csv("authority-regulations", ["Reference No.", "Regulation / Standard", "Compliance Frequency"], authority.Regulations.Select(r => new object?[] { r.Ref, r.Name, r.Frequency }));
    }

    // ---- the authority itself

    private static async Task<RegulatoryAuthority> CreateAsync(AuthorityRequest request, Store store, CancellationToken cancellationToken)
    {
        var authority = new RegulatoryAuthority();
        var code = await ApplyAsync(request, authority, store, cancellationToken);
        await store.AddAsync(authority, code, "Authority added", cancellationToken);
        return authority;
    }

    private static async Task<object> UpdateAsync(string key, AuthorityRequest request, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        Store.SetCode(authority, await ApplyAsync(request, authority, store, cancellationToken));
        await store.SaveAsync(authority, "Authority details updated", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    /// <summary>Puts the form on the authority and returns the code it asks for.</summary>
    private static async Task<string> ApplyAsync(AuthorityRequest request, RegulatoryAuthority authority, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var code = form.Need(request.Code, "Code", "Authority code", 50).ToUpperInvariant();
        authority.Name = form.Need(request.Name, "Name", "Authority name");
        authority.Country = form.Text(request.Country, "Country", "Country", 100);
        authority.Category = form.Pick(request.Category, "Category", "Category", Categories);
        authority.Status = form.Pick(request.Status, "Status", "Status", Statuses, authority.Status ?? Active);
        authority.Website = form.Text(request.Website, "Website", "Website");
        authority.Description = form.Text(request.Description, "Description", "Description", AuditText.MaxNotes);
        if (request.Scope is not null) authority.Scope = form.List(request.Scope, "Scope", "Scope");
        if (code.Length > 0 && await store.TakenAsync(code, authority.Id, cancellationToken)) form.Error("Code", "Code already exists");
        form.Check();
        return code;
    }

    private static async Task<object> SetStatusAsync(string key, StatusRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", Statuses);
        form.Check();
        var authority = await store.ForChangeAsync(key, cancellationToken);
        authority.Status = status;
        await store.SaveAsync(authority, $"Marked {status}", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    private static Task<object> ImportAsync(IFormFile? file, Store store, CancellationToken cancellationToken) =>
        ComplianceText.ImportAsync(file, row => CreateAsync(new AuthorityRequest(row["Authority Code", "Code"], row["Regulatory Authority", "Authority Name", "Name"], row["Country"], row["Category"],
            row["Status"], row["Website"], row["Description"], null), store, cancellationToken));

    // ---- contacts, regulations and obligations

    private static async Task<object> SaveContactAsync(string key, string? id, ContactRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var dept = form.Need(request.Dept, "Dept", "Department / role", 200);
        var email = form.Need(request.Email, "Email", "Email", 254);
        if (email.Length > 0 && (!MailAddress.TryCreate(email, out var address) || address.Address != email)) form.Error("Email", "Give a valid email address");
        var phone = form.Text(request.Phone, "Phone", "Phone", 50);
        form.Check();
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var contact = id is null ? null : authority.Contacts.Find(c => c.Id == id) ?? throw AuditProblem.NotFound("There is no such contact.");
        if (contact is null)
        {
            if (authority.Contacts.Count >= 100) throw AuditProblem.Conflict("An authority can have at most 100 contacts.");
            authority.Contacts.Add(contact = new AuthorityContact { Id = ComplianceText.NewId() });
        }

        (contact.Dept, contact.Email, contact.Phone) = (dept, email, phone);
        await store.SaveAsync(authority, $"Contact {dept} {(id is null ? "added" : "updated")}", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    private static async Task<object> DeleteContactAsync(string key, string id, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var contact = authority.Contacts.Find(c => c.Id == id) ?? throw AuditProblem.NotFound("There is no such contact.");
        authority.Contacts.Remove(contact);
        await store.SaveAsync(authority, $"Contact {contact.Dept} removed", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    private static async Task<object> SaveRegulationAsync(string key, string? id, RegulationRequest request, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var form = new Form();
        var name = form.Need(request.Name, "Name", "Regulation name");
        var reference = form.Need(request.Ref, "Ref", "Reference no.", 100);
        var frequency = form.Pick(request.Frequency, "Frequency", "Frequency", ObligationRules.Frequencies, "Annual");
        if (reference.Length > 0 && authority.Regulations.Exists(r => r.Id != id && AuditText.Same(r.Ref, reference))) form.Error("Ref", $"{reference} is already mapped to {authority.Code}");
        form.Check();
        var regulation = id is null ? null : authority.Regulations.Find(r => r.Id == id) ?? throw AuditProblem.NotFound("There is no such regulation.");
        if (regulation is null)
        {
            if (authority.Regulations.Count >= 500) throw AuditProblem.Conflict("An authority can have at most 500 regulations.");
            authority.Regulations.Add(regulation = new AuthorityRegulation { Id = ComplianceText.NewId() });
        }

        (regulation.Name, regulation.Ref, regulation.Frequency) = (name, reference, frequency);
        await store.SaveAsync(authority, $"{reference} {(id is null ? "mapped" : "updated")}", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    private static async Task<object> DeleteRegulationAsync(string key, string id, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var regulation = authority.Regulations.Find(r => r.Id == id) ?? throw AuditProblem.NotFound("There is no such regulation.");
        if (authority.Obligations.Count(o => o.RegulationId == id) is > 0 and var used) throw AuditProblem.Conflict($"{AuditText.Count(used, "obligation")} of {authority.Code} come from {regulation.Ref}. Remove them first.");
        authority.Regulations.Remove(regulation);
        await store.SaveAsync(authority, $"{regulation.Ref} removed", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    /// <param name="id">"MC-OB-001", or just its number.</param>
    private static Obligation Find(RegulatoryAuthority authority, string id) =>
        authority.Obligations.Find(o => AuditText.Same(IdOf(authority, o), id) || o.Number.ToString() == id) ?? throw AuditProblem.NotFound($"There is no obligation {id}.");

    private static async Task<object> SaveObligationAsync(string key, string? id, ObligationRequest request, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var form = new Form();
        var title = form.Need(request.Title, "Title", "Obligation");
        var reference = form.Need(request.Regulation, "Regulation", "Regulation", 100);
        var regulation = authority.Regulations.Find(r => AuditText.Same(r.Ref, reference));
        if (reference.Length > 0 && regulation is null) form.Error("Regulation", $"{reference} isn't a regulation of {authority.Code}. Map it first.");
        var frequency = form.Pick(request.Frequency, "Frequency", "Frequency", ObligationRules.Frequencies, regulation?.Frequency ?? ObligationRules.OnChange);
        var owner = form.Text(request.Owner, "Owner", "Owner", 200);
        var due = form.Day(request.NextDue, "NextDue");
        if (due is null && frequency != ObligationRules.OnChange) form.Error("NextDue", "Next due date is required");
        form.Check();
        var obligation = id is null ? null : Find(authority, id);
        if (obligation is null)
        {
            if (authority.Obligations.Count >= 1000) throw AuditProblem.Conflict("An authority can have at most 1000 obligations.");
            authority.Obligations.Add(obligation = new Obligation { Number = ++authority.LastObligation, Reopened = due is null });
        }
        else if (obligation.NextDue != due)
        {
            (obligation.PreviousDue, obligation.Reopened) = (null, due is null && obligation.LastDone is null);
        }

        (obligation.Title, obligation.RegulationId, obligation.Frequency, obligation.Owner, obligation.NextDue) = (title, regulation!.Id, frequency, owner, due);
        await store.SaveAsync(authority, $"{IdOf(authority, obligation)} {(id is null ? "added" : "updated")}", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    /// <summary>"Compliant" moves the due date on to the next period; "Due Soon" reopens it with the date it had.</summary>
    private static async Task<object> SetObligationStatusAsync(string key, string id, StatusRequest request, Store store, CancellationToken cancellationToken)
    {
        var form = new Form();
        var status = form.Pick(request.Status, "Status", "Status", [ObligationRules.Compliant, ObligationRules.DueSoon]);
        form.Check();
        var authority = await store.ForChangeAsync(key, cancellationToken);
        var obligation = Find(authority, id);
        var settings = await store.SettingsAsync(cancellationToken);
        var isCompliant = ObligationRules.StatusOf(obligation, store.Clock.Today, settings.ObligationReminderDays) == ObligationRules.Compliant;
        if (status == ObligationRules.Compliant)
        {
            if (isCompliant) throw AuditProblem.Conflict($"{IdOf(authority, obligation)} is compliant already.");
            ObligationRules.MarkCompliant(obligation, store.Clock.Today);
        }
        else
        {
            if (!isCompliant) throw AuditProblem.Conflict($"{IdOf(authority, obligation)} is open already.");
            ObligationRules.Reopen(obligation);
        }

        await store.SaveAsync(authority, $"{IdOf(authority, obligation)} {(status == ObligationRules.Compliant ? "marked Compliant" : "reopened")}", cancellationToken);
        return ObligationsOf(authority, settings, store.Clock.Today).Find(o => o.Id == IdOf(authority, obligation))!;
    }

    private static async Task<object> DeleteObligationAsync(string key, string id, Store store, CancellationToken cancellationToken)
    {
        var authority = await store.ForChangeAsync(key, cancellationToken);
        authority.Obligations.Remove(Find(authority, id));
        await store.SaveAsync(authority, $"{id.ToUpperInvariant()} removed", cancellationToken);
        return await DetailAsync(authority, store, cancellationToken);
    }

    // ---- settings

    private static object Settings(ComplianceSettings s) => new { s.ShowInactive, ReminderDays = s.ObligationReminderDays, s.EmailDigest };

    private static async Task<object> SaveSettingsAsync(AuthoritySettingsRequest request, Store store, CancellationToken cancellationToken) =>
        Settings(await store.SaveSettingsAsync((s, form) =>
        {
            s.ShowInactive = request.ShowInactive ?? s.ShowInactive;
            s.EmailDigest = request.EmailDigest ?? s.EmailDigest;
            s.ObligationReminderDays = form.OneOf(request.ReminderDays, s.ObligationReminderDays, "ReminderDays", 7, 15, 30, 60);
        }, cancellationToken));
}
