using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.AuditCompliance.Repository.ComplianceManagement;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;

namespace A360.AuditCompliance.Api.ComplianceManagement.Shared;

/// <summary>The register's assets, sites and users for the current request, limited to what the caller may see.</summary>
public sealed class ComplianceRegister(RegisterSource source, AuditCallerAccessor callers)
{
    private IReadOnlyList<RegisterAsset>? _assets;

    private async Task<IReadOnlyList<RegisterAsset>> AllAsync(CancellationToken cancellationToken) => _assets ??= await source.AssetsAsync(callers.Caller.ClientId, cancellationToken);

    public async Task<List<RegisterAsset>> AssetsAsync(CancellationToken cancellationToken)
    {
        var access = callers.Caller.Access;
        return [.. (await AllAsync(cancellationToken)).Where(a => (access.AllowsSite(a.Location.SiteId) || access.AllowsSite(a.Location.SiteName)) && access.AllowsCategory(a.Category))];
    }

    public Task<IReadOnlyList<AuditUser>> UsersAsync(CancellationToken cancellationToken) => source.UsersAsync(callers.Caller.ClientId, cancellationToken);

    /// <summary>The site a location text such as "Riverside Plant – Pump Room" is at: a site of the register, else the text before the dash or comma.</summary>
    public async Task<(string? Id, string? Name)> SiteOfAsync(string? location, CancellationToken cancellationToken)
    {
        if (AuditText.Clean(location) is not { } text || AuditText.Same(text, ComplianceText.AllSites)) return (null, null);
        var sites = (await AllAsync(cancellationToken)).Where(a => a.Location.SiteName is not null).Select(a => (a.Location.SiteId, a.Location.SiteName)).Distinct();
        var known = sites.Where(s => AuditText.Same(text, s.SiteName) || AuditText.Same(text, s.SiteId)
                || new[] { " – ", " - ", "," }.Any(cut => text.StartsWith(s.SiteName + cut, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.SiteName!.Length).FirstOrDefault();
        return known.SiteName is not null ? known : (null, text.Split([" – ", " - ", ","], StringSplitOptions.None)[0].Trim() is { Length: > 0 } first ? first : text);
    }

    public async Task<string?> CategoryOfAsync(string? asset, CancellationToken cancellationToken) =>
        AuditText.Clean(asset) is null ? null : (await AllAsync(cancellationToken)).FirstOrDefault(a => AuditText.Same(a.RegistrationId, asset) || AuditText.Same(a.Tag, asset))?.Category;

    public async Task<object> PlacesAsync(CancellationToken cancellationToken)
    {
        var assets = await AssetsAsync(cancellationToken);
        return new { Sites = Names(assets.Select(a => a.Location.SiteName)), Locations = Names(assets.Select(a => a.Location.Label)) };
    }

    private static List<string> Names(IEnumerable<string?> names) => [.. names.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
}

/// <summary>Finding, adding, changing and deleting one kind of record, with its history, the event log and the caller's limits.</summary>
public sealed class ComplianceStore<T>(
    AuditCallerAccessor callers, ComplianceRepository<T> records, ComplianceSettingsRepository settings, ComplianceRegister register,
    INumberingService numbering, IEventLogger log, ComplianceClock clock)
    where T : ComplianceRecord
{
    public static readonly string EntityType = typeof(T).Name;

    public AuditCaller Caller => callers.Caller;

    public ComplianceClock Clock => clock;

    public ComplianceRegister Register => register;

    private bool LimitedToSites => !Caller.Access.FullAccess && Caller.Access.Scope?.Sites is { Count: > 0 };

    private bool Sees(T record) =>
        (record.SiteName is null || Caller.Access.AllowsSite(record.SiteId) || Caller.Access.AllowsSite(record.SiteName))
        && (record.AssetCategory is null || Caller.Access.AllowsCategory(record.AssetCategory));

    public async Task<List<T>> ListAsync(CancellationToken cancellationToken) => [.. (await records.ListAsync(Caller.ClientId, cancellationToken)).Where(Sees)];

    public async Task<List<T>> ListWithDeletedAsync(CancellationToken cancellationToken) => [.. (await records.ListWithDeletedAsync(Caller.ClientId, cancellationToken)).Where(Sees)];

    public async Task<T> GetAsync(string key, CancellationToken cancellationToken) =>
        await records.FindAsync(key, Caller.ClientId, cancellationToken) is { } record && Sees(record) ? record : throw AuditProblem.NotFound($"There is no record {key}.");

    /// <summary>The record, for a change: one that concerns the whole company can't be changed by somebody limited to some sites.</summary>
    public async Task<T> ForChangeAsync(string key, CancellationToken cancellationToken)
    {
        var record = await GetAsync(key, cancellationToken);
        NeedReach(record);
        return record;
    }

    private void NeedReach(T record)
    {
        if (LimitedToSites && record.SiteName is null) throw AuditProblem.Forbidden("Your role only covers some sites, and this concerns the whole company. Someone with access to all sites has to do this.");
    }

    public async Task<bool> TakenAsync(string code, string? exceptId, CancellationToken cancellationToken) =>
        (await records.ListAsync(Caller.ClientId, cancellationToken)).Any(r => r.Id != exceptId && r.CodeKey == code.Trim().ToUpperInvariant());

    /// <summary>Puts the record at a site (and on a registered asset) the caller may work with.</summary>
    public async Task PlaceAsync(T record, string? location, string field, string? asset, CancellationToken cancellationToken)
    {
        (record.SiteId, record.SiteName) = await register.SiteOfAsync(location, cancellationToken);
        record.AssetCategory = await register.CategoryOfAsync(asset, cancellationToken);
        if (!Sees(record)) throw AuditProblem.Invalid(field, "Your role doesn't cover this place or asset");
    }

    public async Task<string> NumberAsync(string counter, string prefix, int digits, CancellationToken cancellationToken) =>
        (await numbering.NextAsync(AuditComplianceServiceCollectionExtensions.ServiceName, EntityType,
            new NumberingDefault(counter, n => prefix + n.ToString().PadLeft(digits, '0')), Caller.ClientId, cancellationToken)).ToUpperInvariant();

    public async Task AddAsync(T record, string code, string text, CancellationToken cancellationToken)
    {
        NeedReach(record);
        record.Id = MongoObjectId.Create();
        record.ClientId = Caller.ClientId;
        record.TenantId = Caller.TenantId;
        record.CreatedBy = Caller.UserName;
        record.CreatedAt = clock.UtcNow;
        SetCode(record, code);
        Note(record, text);
        if (!await records.AddAsync(record, cancellationToken)) throw AuditProblem.Invalid("Code", $"{record.Code} already exists");
        await LogAsync(record, EventAction.Created, null, cancellationToken);
    }

    public static void SetCode(T record, string code) => (record.Code, record.CodeKey) = (code.Trim(), code.Trim().ToUpperInvariant());

    /// <summary>Adds a line to the record's own history.</summary>
    public void Note(T record, string text) => record.History.Insert(0, new ComplianceEvent { At = clock.UtcNow, Text = text, By = Caller.UserName });

    /// <param name="text">What happened, for the history and the event log.</param>
    public async Task SaveAsync(T record, string text, CancellationToken cancellationToken, string? action = null)
    {
        NeedReach(record);
        Note(record, text);
        record.UpdatedBy = Caller.UserName;
        record.UpdatedAt = clock.UtcNow;
        try
        {
            if (!await records.SaveAsync(record, cancellationToken)) throw AuditProblem.Changed();
        }
        catch (MongoDB.Driver.MongoWriteException exception) when (exception.WriteError.Category == MongoDB.Driver.ServerErrorCategory.DuplicateKey)
        {
            throw AuditProblem.Invalid("Code", $"{record.Code} already exists");
        }

        await LogAsync(record, action ?? EventAction.Updated, text, cancellationToken);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        var record = await ForChangeAsync(key, cancellationToken);
        record.IsDeleted = true;
        await SaveAsync(record, "Deleted", cancellationToken, EventAction.Deleted);
    }

    private Task LogAsync(T record, string action, string? details, CancellationToken cancellationToken) =>
        log.LogDetailedAsync(EntityType, record.Id, $"{record.Code} {record.Title}", action, details, cancellationToken);

    public Task<ComplianceSettings> SettingsAsync(CancellationToken cancellationToken) => settings.GetAsync(Caller.ClientId, cancellationToken);

    public async Task<ComplianceSettings> SaveSettingsAsync(Action<ComplianceSettings, Form> change, CancellationToken cancellationToken)
    {
        if (Caller.IsLimited) throw AuditProblem.Forbidden("Settings concern every site. Someone with access to all of them has to change them.");
        var current = await SettingsAsync(cancellationToken);
        var form = new Form();
        change(current, form);
        form.Check();
        current.UpdatedBy = Caller.UserName;
        current.UpdatedAt = clock.UtcNow;
        if (!await settings.SaveForAsync(current, Caller.ClientId, cancellationToken)) throw AuditProblem.Changed();
        await log.LogDetailedAsync(nameof(ComplianceSettings), current.Id, "Compliance Management settings", EventAction.Updated, EntityType, cancellationToken);
        return current;
    }

    public IEnumerable<object> HistoryOf(T record) =>
        record.History.Select(e => new { Date = AuditText.Day(clock.Local(e.At)), At = DateTime.SpecifyKind(e.At, DateTimeKind.Utc), e.Text, e.By });

    public IEnumerable<object> FilesOf(T record) =>
        record.Documents.Select(d => new { d.Id, d.Name, Type = Path.GetExtension(d.Name).TrimStart('.').ToUpperInvariant(), Size = ComplianceText.Size(d.Size), d.Url, d.UploadedBy, Date = AuditText.Day(clock.Local(d.UploadedAt)) });

    /// <summary>The linked assets the caller may see, as the register has them now.</summary>
    public async Task<List<object>> AssetsOfAsync(T record, CancellationToken cancellationToken)
    {
        if (record.Assets.Count == 0) return [];
        var known = (await register.AssetsAsync(cancellationToken)).ToDictionary(a => a.RegistrationId, StringComparer.OrdinalIgnoreCase);
        return [.. record.Assets.Where(l => known.ContainsKey(l.AssetId)).Select(l =>
        {
            var asset = known[l.AssetId];
            return (object)new { Id = asset.RegistrationId, asset.Tag, asset.Name, Site = asset.Location.SiteName, Cls = asset.Category, l.Status, l.Covered };
        })];
    }
}
