using System.Globalization;
using A360.Dashboard.Api.Contracts;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.ComplianceOverview;

namespace A360.Dashboard.Api.ComplianceOverview;

/// <summary>
/// Dashboard › Compliance Overview. Read-only. What counts as an item: see <see cref="IComplianceOverviewRepository"/>; how it is
/// judged: see <see cref="ComplianceWindow"/>. What is due, and the certificates, are as of now whatever the period. A figure
/// without data is null, never an assumed value.
/// </summary>
public sealed class ComplianceOverviewService(IComplianceOverviewRepository repository, DashboardScopeLoader scopes, IConfiguration configuration)
{
    public static readonly string[] ItemViews = ["all", "compliant", "non-compliance", "minor", "major", "overdue", "due"];
    public static readonly string[] CertificateViews = ["all", "valid", "expiring", "expired"];

    /// <summary>The default compliance target of Reports.</summary>
    private const double DefaultTarget = 90;

    private const int WidgetRows = 5;
    private const int DueSoonDays = 60;
    private const int ExpiringDays = 30;

    private const string Valid = "Valid";
    private const string Expiring = "Expiring";
    private const string Expired = "Expired";

    /// <summary>In display order.</summary>
    private static readonly (string Key, string Name)[] Categories =
        [("safety", "Safety (HSE)"), ("statutory", "Statutory / Regulatory"), ("quality", "Quality (ISO)"), ("environmental", "Environmental (EMS)"),
         ("asset", "Asset / Equipment"), ("other", "Other")];

    private sealed record Data(DashboardScope Scope, List<ComplianceItem> Items, DashboardPeriod Period, DateTime Now)
    {
        public ComplianceWindow Window { get; } = new(Items, Period.From, Period.To, Now);

        public List<ComplianceWindow.Entry> DueNow { get; } =
            Items.Select(i => ComplianceWindow.At(i, Now, Now)).OfType<ComplianceWindow.Entry>().Where(e => e.State == ComplianceWindow.Due).ToList();

        public string? SiteOf(ComplianceItem item) => Scope.SiteOf(item.AssetKey, item.SiteName, item.Location)?.Name ?? item.SiteName;
    }

    public async Task<(ComplianceOverviewResponse? Overview, Dictionary<string, string[]>? Errors)> GetAsync(string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var certificatesTask = repository.GetCertificatesAsync(clientId, DateTime.UtcNow, ct);
        var dataTask = LoadAsync(clientId, query, ct);
        await Task.WhenAll(certificatesTask, dataTask);

        var (data, errors) = dataTask.Result;
        if (data is null) return (null, errors);

        var (period, now, window) = (data.Period, data.Now, data.Window);
        var before = new ComplianceWindow(data.Items, period.Previous.From, period.Previous.To, now);
        var target = double.TryParse(configuration["Dashboard:ComplianceTarget"], CultureInfo.InvariantCulture, out var configured) ? configured : DefaultTarget;

        var total = window.Entries.Count;
        var change = Points(window.Compliance, before.Compliance);
        ComplianceKpi Card(string state) => new(window.Count(state), "items", Percent(window.Count(state), total), HigherIsBetter: state == ComplianceWindow.Compliant);
        var overdueBefore = before.Count(ComplianceWindow.Overdue);
        var overdue = Card(ComplianceWindow.Overdue) with
        {
            Change = overdueBefore == 0 ? null : Math.Round(100d * (window.Count(ComplianceWindow.Overdue) - overdueBefore) / overdueBefore, 1),
            ChangeUnit = "%"
        };

        var byCategory = Categories.Select(c => Share(c.Key, c.Name, e => CategoryOf(e.Item) == c.Key)).ToList();
        var certificates = Certificates(data, certificatesTask.Result);
        var summary = new ComplianceCertificates(
            certificates.Count, certificates.Count(c => c.Status == Valid), certificates.Count(c => c.Status == Expiring), certificates.Count(c => c.Status == Expired));

        return (new ComplianceOverviewResponse(
            period.From,
            period.To,
            now,
            target,
            new ComplianceCards(
                new ComplianceKpi(window.Compliance, "%", null, change, "pts"),
                Card(ComplianceWindow.Compliant),
                Card(ComplianceWindow.Minor),
                Card(ComplianceWindow.Major),
                new ComplianceKpi(data.DueNow.Count, "items"),
                overdue),
            byCategory,
            new ComplianceTrend(window.Compliance, change, period.Intervals()
                .Select(i => new ComplianceTrendPoint(i.Label, i.To, new ComplianceWindow(data.Items, i.To.AddDays(-period.Days), i.To, now).Compliance)).ToList()),
            window.Entries.Select(e => data.SiteOf(e.Item)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(site => Share(site ?? "none", site ?? "No site", e => string.Equals(data.SiteOf(e.Item), site, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(s => s.Compliance).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            window.Entries.Where(e => e.Item.Standard is not null).GroupBy(e => e.Item.Standard!, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Entries: g.ToList()))
                .Select(g => (g.Name, Compliance: ComplianceWindow.ComplianceOf(g.Entries)!.Value, g.Entries.Count))
                .Select(g => new ComplianceStandard(g.Name, g.Compliance >= target ? "Compliant" : "Below Target", g.Compliance, g.Count))
                .OrderByDescending(s => s.Items).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Schedule(data),
            summary,
            Pick(data, "non-compliance").Take(WidgetRows).Select(e => Row(data, e)).ToList(),
            Insights(data, overdue, byCategory, summary)), null);

        ComplianceShare Share(string key, string name, Func<ComplianceWindow.Entry, bool> belongs)
        {
            var mine = window.Entries.Where(belongs).ToList();
            var compliance = ComplianceWindow.ComplianceOf(mine);
            return new ComplianceShare(key, name, compliance, Points(compliance, ComplianceWindow.ComplianceOf(before.Entries.Where(belongs).ToList())),
                mine.Count, mine.Count(e => e.State == ComplianceWindow.Compliant));
        }
    }

    public async Task<(List<ComplianceItemRow>? Rows, Dictionary<string, string[]>? Errors)> GetItemsAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var (data, errors) = await LoadAsync(clientId, query, ct);
        return data is null ? (null, errors) : (Pick(data, view).Select(e => Row(data, e)).ToList(), null);
    }

    public async Task<(List<ComplianceCertificateRow>? Rows, Dictionary<string, string[]>? Errors)> GetCertificatesAsync(
        string? clientId, DashboardFilterQuery query, string view, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        var certificatesTask = repository.GetCertificatesAsync(clientId, now, ct);
        await Task.WhenAll(scopeTask, certificatesTask);

        var (scope, _, errors) = scopeTask.Result;
        if (errors is not null) return (null, errors);

        return (Certificates(new Data(scope, [], query.Period(now), now), certificatesTask.Result)
            .Where(c => view == "all" || c.Status.Equals(view, StringComparison.OrdinalIgnoreCase)).ToList(), null);
    }

    private async Task<(Data? Data, Dictionary<string, string[]>? Errors)> LoadAsync(string? clientId, DashboardFilterQuery query, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var period = query.Period(now);
        var scopeTask = scopes.LoadAsync(clientId, query, ct);
        // The first trend point looks back one period from its own date, which is never before the previous period.
        var itemsTask = repository.GetItemsAsync(clientId, period.Previous.From, ct);
        await Task.WhenAll(scopeTask, itemsTask);

        var (scope, _, errors) = scopeTask.Result;
        return errors is not null
            ? (null, errors)
            : (new Data(scope, itemsTask.Result.Where(i => scope.Covers(i.AssetKey, i.SiteName, i.Location)).ToList(), period, now), null);
    }

    // ------------------------------------------------------------------ items

    /// <summary>Most severe first for non-compliances, then by due or assessment date.</summary>
    private static IEnumerable<ComplianceWindow.Entry> Pick(Data data, string view) => (view switch
        {
            "due" => data.DueNow,
            "compliant" => data.Window.Entries.Where(e => e.State == ComplianceWindow.Compliant),
            "minor" => data.Window.Entries.Where(e => e.State == ComplianceWindow.Minor),
            "major" => data.Window.Entries.Where(e => e.State == ComplianceWindow.Major),
            "overdue" => data.Window.Entries.Where(e => e.State == ComplianceWindow.Overdue),
            "non-compliance" => data.Window.Entries.Where(e => e.IsNonCompliance),
            _ => data.Window.Entries
        })
        .OrderBy(e => e.State switch { ComplianceWindow.Major => 0, ComplianceWindow.Minor => 1, ComplianceWindow.Overdue => 2, _ => 3 })
        .ThenBy(e => e.Item.DueAt ?? e.Item.DoneAt).ThenBy(e => e.Item.Reference, StringComparer.OrdinalIgnoreCase);

    private static ComplianceItemRow Row(Data data, ComplianceWindow.Entry entry)
    {
        var (item, issue) = (entry.Item, entry.Issue);
        var asset = data.Scope.FindAsset(item.AssetKey);
        return new ComplianceItemRow(
            item.Source, item.Id, issue?.Reference ?? item.Reference, asset?.RegistrationId ?? item.AssetKey, asset?.Tag, asset?.Name ?? item.AssetName, item.Location,
            data.SiteOf(item), item.Requirement, item.Standard, Categories.First(c => c.Key == CategoryOf(item)).Name, entry.State,
            !entry.IsNonCompliance ? null
                : FindingRules.IsPendingVerification(issue?.Status) ? "Pending"
                : FindingRules.IsInProgress(issue?.Status) ? "In Progress" : "Open",
            item.DueAt, entry.State is ComplianceWindow.Overdue or ComplianceWindow.Due ? null : item.DoneAt);
    }

    private static string CategoryOf(ComplianceItem item)
    {
        bool Has(params string[] words) => words.Any(w => item.Kind.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("statut", "regulat", "legal")) return "statutory";
        if (Has("environ", "emission")) return "environmental";
        if (Has("safety", "hse", "ehs", "fire", "pre-use")) return "safety";
        if (Has("quality", "calibration")) return "quality";
        return Has("asset", "equipment", "condition", "operational", "preventive", "mechanical", "electrical") ? "asset" : "other";
    }

    private static ComplianceSchedule Schedule(Data data)
    {
        var days = data.DueNow.Select(DaysLeft(data)).ToList();
        ComplianceDueBucket Bucket(string key, string name, int from, int to)
        {
            var count = days.Count(d => d >= from && d <= to);
            return new ComplianceDueBucket(key, name, count, Percent(count, days.Count));
        }

        return new ComplianceSchedule(days.Count,
            [Bucket("next-7", "Next 7 Days", 0, 7), Bucket("8-30", "8 – 30 Days", 8, 30), Bucket("31-60", "31 – 60 Days", 31, 60), Bucket("over-60", "> 60 Days", 61, int.MaxValue)]);
    }

    private static Func<ComplianceWindow.Entry, int> DaysLeft(Data data) => e => (int)(e.Item.DueAt!.Value.Date - data.Now.Date).TotalDays;

    // ------------------------------------------------------------------ certificates

    /// <summary>Soonest to expire first.</summary>
    private static List<ComplianceCertificateRow> Certificates(Data data, IEnumerable<ComplianceCertificate> certificates) => certificates
        .Where(c => data.Scope.Covers(c.AssetKey, c.SiteId, c.SiteName))
        .Select(c => new ComplianceCertificateRow(
            c.Source, c.Id, c.Number, c.Name, c.Holder, data.Scope.SiteOf(c.AssetKey, c.SiteId, c.SiteName)?.Name ?? c.SiteName, c.ExpiresAt,
            c.ExpiresAt < data.Now ? Expired : c.ExpiresAt <= data.Now.AddDays(ExpiringDays) ? Expiring : Valid))
        .OrderBy(c => c.ExpiresAt ?? DateTime.MaxValue).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();

    // ------------------------------------------------------------------ insights

    /// <summary>Only those with something to say.</summary>
    private static List<ComplianceInsight> Insights(Data data, ComplianceKpi overdue, List<ComplianceShare> categories, ComplianceCertificates certificates)
    {
        var insights = new List<ComplianceInsight>();
        void Add(string key, string severity, int count, string one, string many)
        {
            if (count > 0) insights.Add(new ComplianceInsight(key, severity, count, $"{count} {(count == 1 ? one : many)}"));
        }

        Add("major", "Critical", data.Window.Count(ComplianceWindow.Major),
            "major non-compliance item requires immediate attention", "major non-compliance items require immediate attention");
        Add("due", "Warning", data.DueNow.Count(e => DaysLeft(data)(e) <= DueSoonDays),
            $"compliance activity due in the next {DueSoonDays} days", $"compliance activities due in the next {DueSoonDays} days");
        Add("certificates-expired", "Critical", certificates.Expired, "certification or permit has expired", "certifications or permits have expired");
        Add("certificates-expiring", "Info", certificates.Expiring,
            $"certification expiring within {ExpiringDays} days", $"certifications expiring within {ExpiringDays} days");

        var trend = overdue.Change is { } c and not 0 ? $" ({(c < 0 ? "↓" : "↑")} {Text(Math.Abs(c))}% vs. previous period)" : string.Empty;
        Add("overdue", "Warning", (int)overdue.Value!.Value, $"overdue compliance item{trend}", $"overdue compliance items{trend}");

        if (categories.Where(s => s.ChangePoints > 0).MaxBy(s => s.ChangePoints) is { } best)
        {
            insights.Add(new ComplianceInsight("improvement", "Success", null, $"{best.Name} compliance at {Text(best.Compliance!.Value)}% (↑ {Text(best.ChangePoints!.Value)} pts improvement)"));
        }

        return insights;
    }

    // ------------------------------------------------------------------ maths

    private static string Text(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static double Percent(int part, int total) => total == 0 ? 0 : Math.Round(100d * part / total, 1);

    private static double? Points(double? current, double? before) => current is null || before is null ? null : Math.Round(current.Value - before.Value, 1);
}
