using System.Globalization;
using MongoDB.Bson;
using A360.ReportAnalytics.Repository.Repositories;
using static A360.ReportAnalytics.Api.Analytics.Pages.AnalyticsMath;

namespace A360.ReportAnalytics.Api.Analytics.Pages;

/// <summary>A chart line; null where nothing was measured.</summary>
public sealed record TrendSeries(string Name, IReadOnlyList<double?> Values);

/// <summary>Month is the index in Labels of the month (or week) it was raised in; -1 when that was before the period.</summary>
public sealed record ComplianceFindingRow(
    string Id, string Requirement, string? Regulation, string Area, string? AssetId, string? Asset, string? Site, string Severity, int Month, int? DueInDays, string? Due,
    string? Owner, string Status);

public sealed record CapaRow(string Id, ComplianceFindingRow? Finding, string Title, string? Owner, int? DueInDays, string? Due);

/// <summary>MonthIndex 0 is next month, 9 ten months ahead, -1 the rest of this month.</summary>
public sealed record ExpiringRow(string Id, string Name, string Type, string? Regulation, string Area, string? Site, int MonthIndex, int DaysLeft, string Expires);

public sealed record ComplianceRiskRow(string Id, string Title, string? Regulation, string Area, string? Site, string Level, string? Owner);

public sealed record ComplianceLocationRow(string Site, double? Score, int OpenFindings, int Critical, int Expiring, string Risk, string Status);

public sealed record SiteScoreRow(string Site, double Score);

public sealed record ComplianceScoreSeries(
    IReadOnlyList<double?> Overall, IReadOnlyList<double?> Regulatory, IReadOnlyList<double?> Safety, IReadOnlyList<double?> Environmental, IReadOnlyList<double?> Previous);

public sealed record ComplianceStatusCounts(int Compliant, int Partial, int NonCompliant, int NotAssessed);

/// <summary>Weight is the share (%) of the period's checks made against the regulation.</summary>
public sealed record RegulationRow(string Name, string Area, double? Weight, IReadOnlyList<string> Requirements);

public sealed record ComplianceAnalyticsView(
    IReadOnlyList<string> Labels,
    double? Score,
    ComplianceScoreSeries ScoreSeries,
    IReadOnlyDictionary<string, IReadOnlyList<int>> Raised,
    ComplianceStatusCounts Status,
    IReadOnlyList<ComplianceFindingRow> Findings,
    IReadOnlyList<CapaRow> CapaOpen,
    IReadOnlyList<CapaRow> CapaOverdue,
    int CapaClosed,
    double? CapaRate,
    IReadOnlyList<double?> CapaSeries,
    IReadOnlyList<ExpiringRow> Expiring,
    IReadOnlyList<ExpiringRow> ExpiringSoon,
    IReadOnlyList<ComplianceRiskRow> Risks,
    IReadOnlyList<ComplianceLocationRow> Locations,
    IReadOnlyList<SiteScoreRow> Environmental,
    IReadOnlyList<RegulationRow> Regulations);

/// <summary>
/// Compliance Analytics. The score is the share of completed inspections that passed; findings and corrective actions come from the
/// Inspection service, expiries from permits, calibration and asset documents, risks from compliance holds and custody violations.
/// </summary>
public sealed class ComplianceAnalyticsPage : IAnalyticsPage
{
    public const double Target = 90;
    private const int SoonDays = 90;
    private static readonly string[] Levels = ["Critical", "High", "Medium", "Low"];
    private static readonly string[] Areas = ["Safety", "Environmental", "Quality", "Maintenance", "Operations"];

    public string Key => "compliance-analytics";

    public string Title => "Compliance Analytics";

    public string ViewPrefix => "CAV";

    public IReadOnlyList<string> FilterNames { get; } = ["organization", "location", "area", "regulation", "risk"];

    private sealed record Check(string Code, string Area, string? Regulation, string? Site, DateTime? Due, DateTime? Completed, bool Passed);

    private sealed record Finding(ComplianceFindingRow Row, string? InspectionCode, DateTime Raised, DateTime? Closed)
    {
        public bool OpenAt(DateTime at) => Raised < at && (Closed is null || Closed >= at);
    }

    private sealed record Capa(string Id, Finding? Finding, string Title, string? Owner, DateTime Raised, DateTime? Due, DateTime? Completed)
    {
        public bool OpenAt(DateTime at) => Raised < at && (Completed is null || Completed >= at);
    }

    private sealed record Expiry(string Id, string Name, string Type, string? Regulation, string Area, string? Site, DateTime At);

    private sealed record Records(IReadOnlyList<Check> Checks, IReadOnlyList<Finding> Findings, IReadOnlyList<Capa> Capas, IReadOnlyList<Expiry> Expiries, IReadOnlyList<ComplianceRiskRow> Risks);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> FilterOptionsAsync(AnalyticsPageContext context)
    {
        var options = await context.Data.GetFilterOptionsAsync(context.TenantId, context.ClientId, context.CancellationToken);
        var inspectionSites = (await context.ReadAsync("inspections", null, "site_name")).Select(inspection => inspection.Text("site_name"));
        return new Dictionary<string, IReadOnlyList<string>>
        {
            ["organization"] = options.Organizations.Select(option => option.Label).ToList(),
            ["location"] = options.Locations.Select(option => option.Label).Concat(inspectionSites).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
            ["area"] = Areas,
            ["regulation"] = (await context.ReadAsync("master_regulations")).Select(regulation => regulation.Text("regulation_name")).OfType<string>().Distinct().Order().ToList(),
            ["risk"] = Levels
        };
    }

    public async Task<AnalyticsPageResult> BuildAsync(AnalyticsPageContext context)
    {
        var records = await context.SharedAsync("compliance.records", () => LoadAsync(context));
        var from = context.Period.FromUtc;
        var end = context.EndUtc;
        var buckets = context.Buckets;

        double? Score(DateTime start, DateTime stop, Func<Check, bool>? where = null)
        {
            var done = records.Checks.Where(check => check.Completed >= start && check.Completed < stop && (where is null || where(check))).ToList();
            return Percent(done.Count(check => check.Passed), done.Count);
        }

        IReadOnlyList<double?> Line(Func<Check, bool>? where = null) => buckets.Select(bucket => Score(bucket.FromUtc, bucket.ToUtc, where)).ToList();

        var open = records.Findings.Where(finding => finding.OpenAt(end))
            .Select(finding => Position(finding, buckets)).OrderBy(row => Array.IndexOf(Levels, row.Severity)).ThenBy(row => row.DueInDays ?? int.MaxValue).ToList();
        var capas = records.Capas.Where(capa => capa.Raised < end).ToList();
        var openCapas = capas.Where(capa => capa.OpenAt(end)).OrderBy(capa => capa.Due ?? DateTime.MaxValue).ToList();
        var overdue = openCapas.Where(capa => capa.Due is { } due && due.Date < end.Date).ToList();
        double? CapaRate(DateTime at) => Percent(records.Capas.Count(capa => capa.Completed < at), records.Capas.Count(capa => capa.Raised < at));

        // Partial: failed on minor points only, or passed with findings still open.
        var openByInspection = records.Findings.Where(finding => finding.OpenAt(end) && finding.InspectionCode is not null)
            .ToLookup(finding => finding.InspectionCode!, StringComparer.OrdinalIgnoreCase);
        int compliant = 0, partial = 0, nonCompliant = 0;
        var completed = records.Checks.Where(check => check.Completed >= from && check.Completed < end).ToList();
        foreach (var check in completed)
        {
            var found = openByInspection[check.Code].ToList();
            if (check.Passed && found.Count == 0)
            {
                compliant++;
            }
            else if (check.Passed || found.Count > 0 && found.All(finding => finding.Row.Severity is "Medium" or "Low"))
            {
                partial++;
            }
            else
            {
                nonCompliant++;
            }
        }

        var due = records.Checks.Where(check => check.Due >= from && check.Due < end).ToList();
        var notAssessed = due.Count(check => check.Completed is null || check.Completed >= end);

        // Months ahead are counted from today, as the screen's expiry chart is; the KPI is taken at the end of the period.
        var today = context.UtcNow;
        var expiring = records.Expiries.Where(expiry => expiry.At.Date >= today.Date).Select(expiry => new ExpiringRow(
                expiry.Id, expiry.Name, expiry.Type, expiry.Regulation, expiry.Area, expiry.Site,
                (expiry.At.Year - today.Year) * 12 + expiry.At.Month - today.Month - 1, DaysUntil(expiry.At, today), Day(expiry.At)!))
            .Where(row => row.MonthIndex < 10).OrderBy(row => row.DaysLeft).ToList();
        var expiringAtEnd = records.Expiries.Count(expiry => expiry.At >= end && expiry.At < end.AddDays(SoonDays));

        var sites = completed.Select(check => check.Site).Concat(open.Select(finding => finding.Site)).Concat(expiring.Select(row => row.Site)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order()
            .Select(site =>
            {
                var score = Score(from, end, check => AnalyticsPageContext.Same(check.Site, site));
                var found = open.Where(finding => AnalyticsPageContext.Same(finding.Site, site)).ToList();
                var critical = found.Count(finding => finding.Severity == "Critical");
                return new ComplianceLocationRow(site, score, found.Count, critical, expiring.Count(row => AnalyticsPageContext.Same(row.Site, site) && row.DaysLeft <= SoonDays),
                    critical > 0 || score < 75 ? "High" : found.Count > 0 || score < Target ? "Medium" : "Low", critical > 0 || score < Target ? "At Risk" : "Compliant");
            }).ToList();
        var environmental = sites.Select(row => (row.Site, Score: Score(from, end, check => check.Area == "Environmental" && AnalyticsPageContext.Same(check.Site, row.Site))))
            .Where(row => row.Score is not null).Select(row => new SiteScoreRow(row.Site, row.Score!.Value)).ToList();

        var regulations = (await context.ReadAsync("master_regulations")).Where(regulation => regulation.Text("regulation_name") is not null)
            .Select(regulation =>
            {
                var name = regulation.Text("regulation_name")!;
                return new RegulationRow(name, AreaOf(regulation.Text("category"), name),
                    Percent(completed.Count(check => AnalyticsPageContext.Same(check.Regulation, name)), completed.Count), regulation.Texts("standard_codes").ToList());
            }).ToList();

        var headline = Score(from, end);
        var view = new ComplianceAnalyticsView(
            context.Labels, headline,
            new ComplianceScoreSeries(Line(), Line(check => check.Regulation is not null), Line(check => check.Area == "Safety"), Line(check => check.Area == "Environmental"),
                buckets.Select(bucket => Score(bucket.FromUtc.AddYears(-1), bucket.ToUtc.AddYears(-1))).ToList()),
            Levels.ToDictionary(level => level, level => (IReadOnlyList<int>)buckets
                .Select(bucket => records.Findings.Count(finding => finding.Row.Severity == level && bucket.Contains(finding.Raised))).ToList()),
            new ComplianceStatusCounts(compliant, partial, nonCompliant, notAssessed),
            open, openCapas.Select(capa => ToRow(capa, buckets, today)).ToList(), overdue.Select(capa => ToRow(capa, buckets, today)).ToList(),
            capas.Count - openCapas.Count, CapaRate(end), buckets.Select(bucket => CapaRate(bucket.ToUtc)).ToList(),
            expiring, expiring.Where(row => row.DaysLeft <= SoonDays).ToList(), records.Risks, sites, environmental, regulations);

        return new AnalyticsPageResult(
            view,
            [
                new("compliance-score", "Compliance Score", headline, "percent", false), new("open-findings", "Open Findings", open.Count, "number"),
                new("critical-findings", "Critical Findings", open.Count(row => row.Severity == "Critical"), "number"),
                new("capa-rate", "CAPA Closure Rate", CapaRate(end), "percent", false), new("overdue-capa", "Overdue CAPA", overdue.Count, "number"),
                new("expiring", "Expiring Within 90 Days", expiringAtEnd, "number"),
                new("inspection-completion", "Inspection Completion", Percent(due.Count - notAssessed, due.Count), "percent", false),
                // Holds and violations keep only their present state, so an earlier period has no count to compare with.
                new("risks", "Active Compliance Risks", end >= context.UtcNow ? records.Risks.Count : null, "number")
            ],
            [
                new("Findings", ["Finding", "Requirement", "Regulation", "Area", "Asset", "Site", "Severity", "Due", "Owner", "Status"],
                    open.Select(row => (object?[])[row.Id, row.Requirement, row.Regulation, row.Area, row.Asset, row.Site, row.Severity, row.Due, row.Owner, row.Status])),
                new("Corrective Actions", ["Action", "Title", "Finding", "Owner", "Due", "Days"],
                    view.CapaOpen.Select(row => (object?[])[row.Id, row.Title, row.Finding?.Id, row.Owner, row.Due, row.DueInDays])),
                new("Expiring", ["Reference", "Name", "Type", "Area", "Site", "Expires", "Days Left"],
                    expiring.Select(row => (object?[])[row.Id, row.Name, row.Type, row.Area, row.Site, row.Expires, row.DaysLeft])),
                new("Risks", ["Reference", "Risk", "Area", "Site", "Level", "Owner"], records.Risks.Select(row => (object?[])[row.Id, row.Title, row.Area, row.Site, row.Level, row.Owner])),
                new("Locations", ["Site", "Score (%)", "Open Findings", "Critical", "Expiring", "Risk", "Status"],
                    sites.Select(row => (object?[])[row.Site, row.Score, row.OpenFindings, row.Critical, row.Expiring, row.Risk, row.Status]))
            ],
            context.Notes());
    }

    private async Task<Records> LoadAsync(AnalyticsPageContext context)
    {
        var sites = await context.SitesAsync();
        var assets = await context.AssetsAsync();
        var area = context.Filter("area");
        var wantedRegulation = context.Filter("regulation");
        var risk = context.Filter("risk");
        var now = context.UtcNow;

        var known = (await context.ReadAsync("master_regulations")).Where(document => document.Text("regulation_name") is not null)
            .Select(document => (Name: document.Text("regulation_name")!, Codes: document.Texts("standard_codes").Append(document.Text("code") ?? string.Empty).Where(code => code.Length > 2).ToList()))
            .ToList();
        string? Regulation(string? standard) => standard is null ? null : known
            .Where(regulation => Has(standard, regulation.Name) || regulation.Codes.Any(code => Has(standard, code))).Select(regulation => regulation.Name).FirstOrDefault() ?? standard;

        bool InScope(string rowArea, string? regulation, params string?[] places) =>
            sites.Contains(places) && (area is null || AnalyticsPageContext.Same(rowArea, area)) && (wantedRegulation is null || AnalyticsPageContext.Same(regulation, wantedRegulation));

        var inspections = (await context.ReadAsync("inspections", null, "inspection_code", "inspection_type_name", "category", "reference_standard", "site_name", "location",
                "due_date", "completed_at", "overall_result", "status", "responses.result"))
            .Where(document => !Has(document.Text("status"), "cancel")).ToList();
        var checks = new List<Check>();
        var byCode = new Dictionary<string, (string Area, string? Regulation, string? Site)>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in inspections)
        {
            var code = document.Text("inspection_code") ?? document.Key();
            var regulation = Regulation(document.Text("reference_standard"));
            var rowArea = AreaOf(document.Text("category"), document.Text("inspection_type_name"), regulation);
            byCode[code] = (rowArea, regulation, document.Text("site_name"));
            if (!InScope(rowArea, regulation, document.Text("site_name"), document.Text("location")))
            {
                continue;
            }

            // The Inspection service's own rule: any failed answer fails the inspection.
            var failed = document.Text("overall_result") is { } result ? !AnalyticsPageContext.Same(result, "Pass")
                : document.Items("responses").Any(response => AnalyticsPageContext.Same(response.Text("result"), "Fail"));
            checks.Add(new Check(code, rowArea, regulation, document.Text("site_name"), document.Date("due_date"), document.Date("completed_at"), !failed));
        }

        var findings = new List<Finding>();
        var capas = new List<Capa>();
        foreach (var document in await context.ReadAsync("inspection_findings"))
        {
            var inspection = byCode.GetValueOrDefault(document.Text("inspection_code") ?? string.Empty);
            var rowArea = inspection.Area ?? AreaOf(document.Text("inspection_type_name"), document.Text("title"));
            var site = document.Text("site_name") ?? inspection.Site;
            var severity = LevelOf(document.Text("severity"));
            if (!InScope(rowArea, inspection.Regulation, site) || risk is not null && !AnalyticsPageContext.Same(severity, risk) || document.Date("created_at") is not { } raised)
            {
                continue;
            }

            var status = document.Text("status") ?? "Open";
            var isClosed = new[] { "Closed", "Resolved", "Verified", "Cancelled", "Canceled" }.Contains(status, StringComparer.OrdinalIgnoreCase);
            var id = document.Text("finding_code") ?? document.Key();
            var due = document.Date("due_date");
            var finding = new Finding(
                new ComplianceFindingRow(id, document.Text("title") ?? id, inspection.Regulation, rowArea, document.Text("asset_code"), document.Text("asset_name"), site, severity, -1,
                    due is null ? null : DaysUntil(due.Value, now), Day(due), document.Text("owner") ?? document.Text("assigned_to"), Has(status, "progress") ? "In Progress" : "Open"),
                document.Text("inspection_code"), raised, isClosed ? document.Date("closed_at") ?? document.Date("updated_at") ?? raised : null);
            findings.Add(finding);

            if (document.Text("corrective_action") is { } action)
            {
                var done = Has(document.Text("action_status"), "complete", "closed", "verified", "done");
                capas.Add(new Capa($"{id}-CA", finding, action, document.Text("assigned_to") ?? document.Text("owner"), document.Date("action_created_at") ?? raised,
                    document.Date("action_target_date") ?? due, document.Date("action_completed_at") ?? (done ? document.Date("updated_at") ?? raised : finding.Closed)));
            }
        }

        // CAPAs raised in Issue Management carry no site, area or severity, so they only show when none is filtered.
        if (sites.Allowed is null && area is null && wantedRegulation is null && risk is null)
        {
            capas.AddRange((await context.ReadAsync("platform_issue_capas"))
                .Where(document => document.Date("created_at") is not null && !Has(document.Text("status"), "cancel"))
                .Select(document => new Capa(document.Text("number") ?? document.Key(), null, document.Text("title") ?? "Corrective action", document.Text("owner"),
                    document.Date("created_at")!.Value, document.Date("due_date"),
                    document.Date("completed_at") ?? (Has(document.Text("status"), "complete", "closed") ? document.Date("updated_at") : null))));
        }

        var expiries = new List<Expiry>();
        void AddExpiry(string id, string name, string type, string? category, string? site, DateTime? at, params string?[] places)
        {
            var rowArea = AreaOf(category, name);
            var regulation = Regulation(category) is { } match && known.Any(row => row.Name == match) ? match : null;
            if (at is not null && InScope(rowArea, regulation, [site, .. places]))
            {
                expiries.Add(new Expiry(id, name, type, regulation, rowArea, site, at.Value));
            }
        }

        foreach (var permit in (await context.ReadAsync("permit_masters")).Where(permit => !Has(permit.Text("status"), "cancel", "closed", "reject")))
        {
            AddExpiry(permit.Text("permit_id") ?? permit.Key(), permit.Text("permit_title") ?? permit.Text("permit_type") ?? "Permit", "Permits",
                permit.Text("compliance_category"), permit.Text("location_name"), permit.Date("valid_to"));
        }

        foreach (var instrument in (await context.ReadAsync("calibration_instruments")).Where(instrument => !Has(instrument.Text("status"), "retired", "inactive")))
        {
            AddExpiry(instrument.Text("instrument_code") ?? instrument.Key(), $"{instrument.Text("instrument_name")} calibration".Trim(), "Certifications",
                "Calibration", instrument.Text("location"), instrument.Date("next_due"));
        }

        foreach (var document in await context.ReadAsync("AssetDocument", new BsonDocument("expiry_date", new BsonDocument("$ne", BsonNull.Value)),
                     "document_name", "document_type", "expiry_date", "asset_registration_id"))
        {
            var asset = assets.Find(document.Text("asset_registration_id"));
            var type = document.Text("document_type");
            AddExpiry(document.Key(), document.Text("document_name") ?? type ?? "Document",
                Has(type, "permit") ? "Permits" : Has(type, "certif", "calibration") ? "Certifications" : Has(type, "licen") ? "Licenses" : "Other", type,
                asset?.Location, document.Date("expiry_date"), asset?.Site);
        }

        var risks = new List<ComplianceRiskRow>();
        foreach (var hold in (await context.ReadAsync("asset_compliance_holds")).Where(hold => hold.Flag("active")))
        {
            var asset = assets.Find(hold.Text("asset_registration_id"));
            var rowArea = AreaOf(hold.Text("hold_type"), hold.Text("reason"));
            if (InScope(rowArea, null, asset?.Location, asset?.Site))
            {
                risks.Add(new ComplianceRiskRow(hold.Text("hold_number") ?? hold.Key(), $"{hold.Text("hold_type") ?? "Compliance"} hold: {hold.Text("reason") ?? asset?.AssetName ?? "asset"}",
                    null, rowArea, asset?.Location, "High", hold.Text("created_by")));
            }
        }

        foreach (var violation in (await context.ReadAsync("movement_custody_compliance_violations")).Where(row => !Has(row.Text("status"), "resolved", "closed", "waived", "dismiss")))
        {
            var rowArea = AreaOf(violation.Text("rule_name"));
            if (InScope(rowArea, null, violation.Text("site_name")))
            {
                risks.Add(new ComplianceRiskRow(violation.Text("violation_number") ?? violation.Key(), violation.Text("rule_name") ?? "Custody rule violation", null, rowArea,
                    violation.Text("site_name"), LevelOf(violation.Text("severity")), violation.Text("assigned_to")));
            }
        }

        risks = risks.Where(row => risk is null || AnalyticsPageContext.Same(row.Level, risk)).OrderBy(row => Array.IndexOf(Levels, row.Level)).ToList();
        return new Records(checks, findings, capas, expiries, risks);
    }

    private static ComplianceFindingRow Position(Finding finding, IReadOnlyList<AnalyticsBucket> buckets) =>
        finding.Row with { Month = buckets.ToList().FindIndex(bucket => bucket.Contains(finding.Raised)) };

    private static CapaRow ToRow(Capa capa, IReadOnlyList<AnalyticsBucket> buckets, DateTime now) => new(
        capa.Id, capa.Finding is null ? null : Position(capa.Finding, buckets), capa.Title, capa.Owner, capa.Due is null ? null : DaysUntil(capa.Due.Value, now), Day(capa.Due));

    private static string LevelOf(string? severity) =>
        Has(severity, "critical") ? "Critical" : Has(severity, "major", "high") ? "High" : Has(severity, "trivial", "low", "observation") ? "Low" : "Medium";

    /// <summary>The first text that names an area decides, so the category wins over the type and the standard.</summary>
    internal static string AreaOf(params string?[] texts) => texts.Select(text =>
        Has(text, "environment", "emission", "waste", "spill", "14001") ? "Environmental"
        : Has(text, "safety", "fire", "ppe", "osha", "hse", "45001", "hazard", "pressure", "lifting") ? "Safety"
        : Has(text, "quality", "9001", "calibration") ? "Quality"
        : Has(text, "maintenance", "preventive", "condition") ? "Maintenance"
        : null).FirstOrDefault(area => area is not null) ?? "Operations";

    private static string? Day(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
