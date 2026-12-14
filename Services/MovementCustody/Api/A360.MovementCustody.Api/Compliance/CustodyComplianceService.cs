using System.Globalization;
using System.Text;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Compliance;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Compliance;

public sealed class CustodyComplianceSettings
{
    public const string SectionName = "CustodyCompliance";

    // Overall score the screen compares against (target 98%).
    public double TargetPercent { get; set; } = 98;

    // Scheduled compliance check; 0 turns it off.
    public int RunEveryMinutes { get; set; } = 360;

    public string Currency { get; set; } = "INR";
}

/// <summary>
/// Custody Compliance: checks the custody records against the rules CR-01…CR-08, keeps one violation per failed rule
/// and record (resolved automatically when the rule holds again), and works out the score, KPIs and breakdowns.
/// Data from other modules: asset register and values (Assets), users (User Management), sites, departments and
/// suppliers (Master Data), open custody exceptions (Tracking / Exceptions) and temporary transfers.
/// </summary>
public sealed class CustodyComplianceService(
    ICustodyComplianceRepository compliance,
    ICustodyRecordRepository custodyRecords,
    ITemporaryTransferRepository transfers,
    IMovementCustodyExceptionRepository exceptions,
    MovementCustodyIntegration integration,
    IComplianceSourceReader sources,
    IVerificationSourceReader places,
    ITransferSourceReader parties,
    CustodyComplianceSettings settings,
    ICurrentUserAccessor currentUser,
    IEventLogger? eventLogger = null)
{
    public const string EntityName = "CustodyCompliance";
    private const string ViolationEntity = "CustodyComplianceViolation";
    private const string ScoreFormula = "Score = average compliance % of enabled rules; rule compliance % = (assets checked − open violations) ÷ assets checked.";

    private static readonly string[] PersonTypes = ["Employee", "User"];
    private static readonly string[] BadPartyStatuses = ["Inactive", "Blocked", "Blacklisted", "Suspended", "Disabled", "Closed", "Terminated"];

    public ICurrentUserAccessor CurrentUser => currentUser;

    public CustodyComplianceSettings Settings => settings;

    // ---------------------------------------------------------------- rules

    public async Task<IResult> GetRulesAsync(string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var rules = await compliance.GetRulesAsync(scope, cancellationToken);
        var latest = await compliance.GetLatestRunAsync(scope, cancellationToken);
        var active = await compliance.GetActiveViolationsAsync(scope, cancellationToken);
        return Results.Ok(rules.Select(rule => MapRule(rule, latest, active)).ToList());
    }

    public async Task<IResult> UpdateRuleAsync(string code, UpdateComplianceRuleRequest request, string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var rules = await compliance.GetRulesAsync(scope, cancellationToken);
        var rule = rules.FirstOrDefault(item => string.Equals(item.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (rule is null)
        {
            return Results.NotFound(new { message = $"Rule '{code}' was not found." });
        }

        var errors = new Dictionary<string, string[]>();
        string? severity = null;
        if (request.Severity is not null)
        {
            severity = ComplianceSeverity.All.FirstOrDefault(item => item.Equals(request.Severity.Trim(), StringComparison.OrdinalIgnoreCase));
            if (severity is null)
            {
                errors["Severity"] = [$"Severity must be one of: {string.Join(", ", ComplianceSeverity.All)}."];
            }
        }

        if (request.HoursLimit is < 1 or > 24 * 30)
        {
            errors["HoursLimit"] = ["Hours must be between 1 and 720."];
        }

        if (request.DaysLimit is < 1 or > 3650)
        {
            errors["DaysLimit"] = ["Days must be between 1 and 3650."];
        }

        if (request.ValueThreshold is < 0)
        {
            errors["ValueThreshold"] = ["The value threshold cannot be negative."];
        }

        if (request.Name is not null && string.IsNullOrWhiteSpace(request.Name))
        {
            errors["Name"] = ["The rule name cannot be empty."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var changes = new List<string>();
        if (severity is not null && severity != rule.Severity) { changes.Add($"severity {rule.Severity} → {severity}"); rule.Severity = severity; }
        if (request.Enabled is { } enabled && enabled != rule.Enabled) { changes.Add(enabled ? "enabled" : "disabled"); rule.Enabled = enabled; }
        if (request.HoursLimit is { } hours && rule.HoursLimit is not null) { rule.HoursLimit = hours; changes.Add($"{hours}h"); }
        if (request.DaysLimit is { } days && rule.DaysLimit is not null) { rule.DaysLimit = days; changes.Add($"{days} days"); }
        if (request.ValueThreshold is { } threshold && rule.ValueThreshold is not null)
        {
            rule.ValueThreshold = threshold;
            rule.Scope = $"Assets ≥ {settings.Currency} {threshold.ToString("N0", CultureInfo.InvariantCulture)}";
            changes.Add($"threshold {threshold:N0}");
        }

        if (request.ExceptionTypes is not null && rule.Code == CustodyComplianceRules.NoDiscrepancy)
        {
            rule.ExceptionTypes = request.ExceptionTypes.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).Distinct().ToList();
            changes.Add("exception types");
        }

        if (!string.IsNullOrWhiteSpace(request.Name)) { rule.Name = request.Name.Trim(); }
        if (!string.IsNullOrWhiteSpace(request.Description)) { rule.Description = request.Description.Trim(); }

        Stamp(rule, currentUser);
        await compliance.UpdateRuleAsync(rule, cancellationToken);
        await LogAsync(EntityName, rule.Id, $"{rule.Code}: {(changes.Count == 0 ? "updated" : string.Join(", ", changes))}", "Rule Updated", cancellationToken);

        var latest = await compliance.GetLatestRunAsync(scope, cancellationToken);
        return Results.Ok(MapRule(rule, latest, await compliance.GetActiveViolationsAsync(scope, cancellationToken)));
    }

    // ---------------------------------------------------------------- compliance check

    public async Task<IResult> RunAsync(string? clientId, CancellationToken cancellationToken)
    {
        var run = await RunForClientAsync(ClientScope(currentUser, clientId), "Manual", cancellationToken);
        return Results.Ok(MapRun(run));
    }

    /// <summary>Checks every enabled rule, opens new violations and resolves those that hold again.</summary>
    public async Task<CustodyComplianceRun> RunForClientAsync(string? clientId, string trigger, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        var rules = await compliance.GetRulesAsync(clientId, cancellationToken);
        var data = await LoadAsync(rules, clientId, started, cancellationToken);

        var results = new List<ComplianceRuleResult>();
        var findings = new List<Finding>();
        foreach (var rule in rules)
        {
            if (!rule.Enabled)
            {
                results.Add(new ComplianceRuleResult { Code = rule.Code, Enabled = false, Compliance = 100 });
                continue;
            }

            var (checkedCount, ruleFindings) = Evaluate(rule, data, started);
            results.Add(new ComplianceRuleResult
            {
                Code = rule.Code, Enabled = true, Checked = checkedCount, Violations = ruleFindings.Count,
                Compliance = Percent(checkedCount, ruleFindings.Count)
            });
            findings.AddRange(ruleFindings);
        }

        var now = DateTime.UtcNow;
        var active = (await compliance.GetActiveViolationsAsync(clientId, cancellationToken))
            .GroupBy(violation => violation.ActiveKey!)
            .ToDictionary(group => group.Key, group => group.First());
        var opened = 0;
        foreach (var finding in findings)
        {
            var key = $"{finding.Rule.Code}:{finding.SubjectId}";
            if (active.Remove(key, out var existing))
            {
                existing.LastSeenAt = now;
                existing.Details = finding.Details;
                existing.Severity = finding.Rule.Severity;
                existing.RuleName = finding.Rule.Name;
                await compliance.UpdateViolationAsync(existing, cancellationToken);
                continue;
            }

            var violation = NewViolation(finding, data, key, clientId, now);
            violation.ViolationNumber = await integration.NextNumberAsync("Custody Compliance Violation",
                new NumberingDefault("CC", next => $"CC-{next + 1000}"), clientId, cancellationToken);
            if (await compliance.TryInsertViolationAsync(violation, cancellationToken))
            {
                opened++;
            }
        }

        foreach (var leftover in active.Values)
        {
            var rule = rules.FirstOrDefault(item => item.Code == leftover.RuleCode);
            leftover.Status = ComplianceViolationStatus.Resolved;
            leftover.ActiveKey = null;
            leftover.AutoResolved = true;
            leftover.ResolvedAt = now;
            leftover.ResolvedBy = "system";
            leftover.Resolution = rule is { Enabled: false } ? "Rule disabled" : "Compliant at the compliance check";
            leftover.UpdatedAt = now;
            leftover.UpdatedBy = "system";
            await compliance.UpdateViolationAsync(leftover, cancellationToken);
        }

        var enabled = results.Where(result => result.Enabled).ToList();
        var run = new CustodyComplianceRun
        {
            Id = ObjectId.GenerateNewId().ToString(),
            ClientId = clientId,
            StartedAt = started,
            FinishedAt = DateTime.UtcNow,
            Trigger = trigger,
            Target = settings.TargetPercent,
            Score = enabled.Count == 0 ? 100 : Math.Round(enabled.Average(result => result.Compliance), 1),
            Rules = results,
            Opened = opened,
            Resolved = active.Count,
            OpenTotal = findings.Count,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = Actor(currentUser)
        };
        await compliance.InsertRunAsync(run, cancellationToken);
        await LogAsync(EntityName, run.Id, $"Compliance check: {run.Score}% ({opened} opened, {active.Count} resolved)", "Compliance Check", cancellationToken);
        return run;
    }

    // ---------------------------------------------------------------- dashboard, breakdowns, trend

    public async Task<IResult> DashboardAsync(string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var rules = await compliance.GetRulesAsync(scope, cancellationToken);
        var latest = await compliance.GetLatestRunAsync(scope, cancellationToken);
        var active = await compliance.GetActiveViolationsAsync(scope, cancellationToken);
        var mapped = rules.Select(rule => MapRule(rule, latest, active)).ToList();
        var enabled = mapped.Where(rule => rule.Enabled).ToList();
        var enabledCodes = enabled.Select(rule => rule.Code).ToHashSet();
        var open = active.Where(violation => enabledCodes.Contains(violation.RuleCode)).ToList();
        var records = await custodyRecords.SearchAsync(new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, scope), cancellationToken);
        var failing = open.Where(violation => violation.SubjectType == "Custody Record").Select(violation => violation.SubjectId).ToHashSet();
        int Count(string code) => open.Count(violation => violation.RuleCode == code);

        return Results.Ok(new ComplianceDashboardResponse(
            latest?.FinishedAt,
            enabled.Count,
            mapped.Count,
            enabled.Count == 0 ? 100 : Math.Round(enabled.Average(rule => rule.Compliance), 1),
            settings.TargetPercent,
            enabled.Count(rule => rule.AtTarget),
            ScoreFormula,
            Percent(records.Count, records.Count(record => failing.Contains(record.Id))),
            records.Count,
            Count(CustodyComplianceRules.HandoverAcknowledged),
            Count(CustodyComplianceRules.ActiveCustodian),
            Count(CustodyComplianceRules.ReturnedByDueDate),
            Count(CustodyComplianceRules.NoDiscrepancy),
            Count(CustodyComplianceRules.HandoverEvidence),
            Count(CustodyComplianceRules.DualCustody),
            Count(CustodyComplianceRules.PeriodicConfirmation),
            Count(CustodyComplianceRules.LocationMatch),
            open.Count,
            ComplianceSeverity.All.ToDictionary(severity => severity, severity => open.Count(violation => violation.Severity == severity))));
    }

    public async Task<IResult> ByDepartmentAsync(string? clientId, string? siteId, CancellationToken cancellationToken)
    {
        var (records, open, assets, _) = await BreakdownDataAsync(ClientScope(currentUser, clientId), cancellationToken);
        records = FilterSite(records, assets, siteId);
        var rows = records
            .GroupBy(record => DepartmentOf(record) ?? "Unassigned", StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var ids = group.Select(record => record.Id).ToHashSet();
                var failing = open.Where(violation => ids.Contains(violation.SubjectId)).Select(violation => violation.SubjectId).Distinct().Count();
                return new DepartmentComplianceResponse(group.First().Custodian.DepartmentName ?? group.Key, group.Count(),
                    open.Count(violation => ids.Contains(violation.SubjectId)), Percent(group.Count(), failing));
            })
            .OrderBy(row => row.Compliance)
            .ThenBy(row => row.Department, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Results.Ok(rows);
    }

    public async Task<IResult> ByCustodianAsync(string? clientId, string? siteId, string? department, int? top, CancellationToken cancellationToken)
    {
        var (records, open, assets, sites) = await BreakdownDataAsync(ClientScope(currentUser, clientId), cancellationToken);
        records = FilterSite(records, assets, siteId);
        if (!string.IsNullOrWhiteSpace(department))
        {
            records = records.Where(record => string.Equals(DepartmentOf(record), department.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var inactive = open.Where(violation => violation.RuleCode == CustodyComplianceRules.ActiveCustodian)
            .Select(violation => CustodianKey(violation.Custodian)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = records
            .GroupBy(record => CustodianKey(record.Custodian), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                var ids = group.Select(record => record.Id).ToHashSet();
                var failing = open.Where(violation => ids.Contains(violation.SubjectId)).Select(violation => violation.SubjectId).Distinct().Count();
                var site = group.Select(record => SiteOf(record, assets, sites)).Where(name => name is not null)
                    .GroupBy(name => name).OrderByDescending(names => names.Count()).Select(names => names.Key).FirstOrDefault();
                return new
                {
                    first.Custodian,
                    Department = DepartmentOf(first),
                    Site = site,
                    Assets = group.Count(),
                    Open = open.Count(violation => ids.Contains(violation.SubjectId)),
                    Compliance = Percent(group.Count(), failing),
                    Inactive = inactive.Contains(group.Key)
                };
            })
            .Where(row => row.Open > 0 || top is null)
            .OrderBy(row => row.Compliance)
            .ThenByDescending(row => row.Open)
            .ThenBy(row => row.Custodian.CustodianName, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(top ?? 10, 1, 500))
            .Select((row, index) => new CustodianComplianceResponse(index + 1, row.Custodian.CustodianId, row.Custodian.CustodianName,
                row.Custodian.CustodianType, row.Department, row.Site, row.Inactive, row.Assets, row.Open, row.Compliance))
            .ToList();
        return Results.Ok(rows);
    }

    public async Task<IResult> TrendAsync(int? months, string? clientId, CancellationToken cancellationToken)
    {
        var count = Math.Clamp(months ?? 6, 1, 24);
        var now = DateTime.UtcNow;
        var first = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1 - count);
        var runs = await compliance.GetRunsSinceAsync(first, ClientScope(currentUser, clientId), cancellationToken);
        var points = Enumerable.Range(0, count).Select(offset =>
        {
            var month = first.AddMonths(offset);
            var last = runs.LastOrDefault(run => run.FinishedAt.Year == month.Year && run.FinishedAt.Month == month.Month);
            var current = month.Year == now.Year && month.Month == now.Month;
            var label = month.ToString("MMM", CultureInfo.InvariantCulture) + (current ? " (MTD)" : "");
            return new ComplianceTrendPoint(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), label, last?.Score, current);
        }).ToList();
        return Results.Ok(new ComplianceTrendResponse(settings.TargetPercent, points));
    }

    public async Task<IResult> OptionsAsync(string? clientId, CancellationToken cancellationToken)
    {
        var scope = ClientScope(currentUser, clientId);
        var rules = await compliance.GetRulesAsync(scope, cancellationToken);
        var sites = await places.GetSitesAsync(null, scope, 500, cancellationToken);
        var records = await custodyRecords.SearchAsync(new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, scope), cancellationToken);
        return Results.Ok(new ComplianceOptionsResponse(
            sites.Select(site => new ComplianceOptionItem(site.Id, site.Name)).ToList(),
            records.Select(DepartmentOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            rules.Select(rule => new ComplianceOptionItem(rule.Code, rule.Name)).ToList(),
            ComplianceSeverity.All,
            ["Open + Acknowledged", .. ComplianceViolationStatus.All, "All"],
            new Dictionary<string, string> { ["FE"] = "User entered", ["BE"] = "Backend", ["FD"] = "Field device", ["LM"] = "Linked module" },
            ["violations", "rules", "departments", "custodians"],
            settings.TargetPercent));
    }

    // ---------------------------------------------------------------- violations

    public async Task<IResult> ListViolationsAsync(ComplianceViolationFilter filter, CancellationToken cancellationToken)
    {
        var found = await compliance.SearchViolationsAsync(filter with
        {
            ClientId = ClientScope(currentUser, filter.ClientId),
            Status = filter.Status ?? "Open+Acknowledged"
        }, cancellationToken);
        var now = DateTime.UtcNow;
        return Results.Ok(found
            .OrderBy(violation => SeverityRank(violation.Severity))
            .ThenByDescending(violation => violation.DetectedAt)
            .Select(violation => MapViolation(violation, now))
            .ToList());
    }

    public async Task<IResult> GetViolationAsync(string id, CancellationToken cancellationToken)
    {
        var violation = await compliance.GetViolationAsync(id, cancellationToken);
        return Visible(violation, currentUser)
            ? Results.Ok(MapViolation(violation!, DateTime.UtcNow))
            : Results.NotFound(new { message = "Violation not found." });
    }

    public async Task<IResult> AcknowledgeAsync(string id, AcknowledgeViolationRequest? request, CancellationToken cancellationToken)
    {
        var violation = await compliance.GetViolationAsync(id, cancellationToken);
        if (!Visible(violation, currentUser))
        {
            return Results.NotFound(new { message = "Violation not found." });
        }

        if (violation!.Status != ComplianceViolationStatus.Open)
        {
            return Conflict("Status", $"{violation.ViolationNumber} is {violation.Status}; only open violations can be acknowledged.");
        }

        violation.Status = ComplianceViolationStatus.Acknowledged;
        violation.AcknowledgedBy = Actor(currentUser);
        violation.AcknowledgedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(request?.Remarks))
        {
            violation.Resolution = request.Remarks.Trim();
        }

        Stamp(violation, currentUser);
        await compliance.UpdateViolationAsync(violation, cancellationToken);
        await LogAsync(ViolationEntity, violation.Id, $"{violation.ViolationNumber}: Acknowledged", "Acknowledged", cancellationToken);
        return Results.Ok(MapViolation(violation, DateTime.UtcNow));
    }

    /// <summary>Closes the violation by hand. If the rule still fails, the next compliance check opens a new one.</summary>
    public async Task<IResult> ResolveAsync(string id, ResolveViolationRequest? request, CancellationToken cancellationToken)
    {
        var violation = await compliance.GetViolationAsync(id, cancellationToken);
        if (!Visible(violation, currentUser))
        {
            return Results.NotFound(new { message = "Violation not found." });
        }

        if (violation!.Status == ComplianceViolationStatus.Resolved)
        {
            return Conflict("Status", $"{violation.ViolationNumber} is already resolved.");
        }

        if (string.IsNullOrWhiteSpace(request?.Resolution))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Resolution"] = ["Say how the violation was resolved."] });
        }

        Close(violation, request.Resolution.Trim(), Actor(currentUser), auto: false);
        Stamp(violation, currentUser);
        await compliance.UpdateViolationAsync(violation, cancellationToken);
        await LogAsync(ViolationEntity, violation.Id, $"{violation.ViolationNumber}: Resolved", "Resolved", cancellationToken);
        return Results.Ok(MapViolation(violation, DateTime.UtcNow));
    }

    // ---------------------------------------------------------------- export

    public async Task<IResult> ExportAsync(string? type, ComplianceViolationFilter filter, CancellationToken cancellationToken)
    {
        var kind = (type ?? "violations").Trim().ToLowerInvariant();
        var csv = new StringBuilder();
        void Row(params object?[] values) => csv.AppendLine(string.Join(",", values.Select(Csv)));
        switch (kind)
        {
            case "violations":
            {
                var result = await ListViolationsAsync(filter, cancellationToken);
                Row("Violation ID", "Asset", "Asset Name", "Custodian", "Department", "Site", "Rule", "Rule Name", "Details", "Detected", "Age", "Severity", "Status");
                foreach (var item in (IEnumerable<ComplianceViolationResponse>)((IValueHttpResult)result).Value!)
                {
                    Row(item.ViolationNumber, item.AssetCode, item.AssetName, item.CustodianName, item.Department, item.SiteName, item.RuleCode,
                        item.RuleName, item.Details, item.DetectedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), item.Age, item.Severity, item.Status);
                }

                break;
            }
            case "rules":
            {
                var result = await GetRulesAsync(filter.ClientId, cancellationToken);
                Row("Rule", "Name", "Description", "Scope", "Source", "Assets Checked", "Violations", "Compliance %", "Severity", "Enabled");
                foreach (var item in (IEnumerable<ComplianceRuleResponse>)((IValueHttpResult)result).Value!)
                {
                    Row(item.Code, item.Name, item.Description, item.Scope, string.Join(" ", item.Sources), item.AssetsChecked, item.Violations,
                        item.Compliance.ToString(CultureInfo.InvariantCulture), item.Severity, item.Enabled ? "Yes" : "No");
                }

                break;
            }
            case "departments":
            {
                var result = await ByDepartmentAsync(filter.ClientId, filter.SiteId, cancellationToken);
                Row("Department", "Assets", "Open", "Compliance %");
                foreach (var item in (IEnumerable<DepartmentComplianceResponse>)((IValueHttpResult)result).Value!)
                {
                    Row(item.Department, item.Assets, item.Open, item.Compliance.ToString(CultureInfo.InvariantCulture));
                }

                break;
            }
            case "custodians":
            {
                var result = await ByCustodianAsync(filter.ClientId, filter.SiteId, filter.Department, null, cancellationToken);
                Row("#", "Custodian", "Type", "Department", "Site", "Inactive", "Assets", "Open", "Compliance %");
                foreach (var item in (IEnumerable<CustodianComplianceResponse>)((IValueHttpResult)result).Value!)
                {
                    Row(item.Rank, item.CustodianName, item.CustodianType, item.Department, item.SiteName, item.Inactive ? "Yes" : "No",
                        item.Assets, item.Open, item.Compliance.ToString(CultureInfo.InvariantCulture));
                }

                break;
            }
            default:
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Type"] = ["Type must be violations, rules, departments or custodians."]
                });
        }

        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv",
            $"custody-compliance-{kind}-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    // ---------------------------------------------------------------- evidence on custody records

    /// <summary>CR-04: signatures and condition photos of the handover.</summary>
    public async Task<IResult> RecordEvidenceAsync(string custodyId, HandoverEvidenceRequest request, CancellationToken cancellationToken)
    {
        var record = await FindRecordAsync(custodyId, cancellationToken);
        if (record is null)
        {
            return Results.NotFound(new { message = "Custody record not found." });
        }

        var photos = (request.PhotoUrls ?? []).Where(url => !string.IsNullOrWhiteSpace(url)).Select(url => url.Trim()).ToList();
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.SenderSignatureUrl) && string.IsNullOrWhiteSpace(request.ReceiverSignatureUrl) && photos.Count == 0)
        {
            errors["Evidence"] = ["Give a signature or at least one photo."];
        }

        foreach (var url in photos.Append(request.SenderSignatureUrl).Append(request.ReceiverSignatureUrl).Where(url => !string.IsNullOrWhiteSpace(url)))
        {
            if (!Uri.TryCreate(url!.Trim(), UriKind.RelativeOrAbsolute, out _) || url.Length > 2000)
            {
                errors["Evidence"] = [$"'{url}' is not a valid file URL."];
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var evidence = record.HandoverEvidence ?? new HandoverEvidence();
        evidence.SenderSignatureUrl = Clean(request.SenderSignatureUrl) ?? evidence.SenderSignatureUrl;
        evidence.ReceiverSignatureUrl = Clean(request.ReceiverSignatureUrl) ?? evidence.ReceiverSignatureUrl;
        evidence.PhotoUrls = evidence.PhotoUrls.Concat(photos).Distinct().ToList();
        evidence.Source = Clean(request.Source) ?? evidence.Source ?? "Web";
        evidence.CapturedBy = Actor(currentUser);
        evidence.CapturedAt = DateTime.UtcNow;
        record.HandoverEvidence = evidence;
        Stamp(record, currentUser);
        await custodyRecords.UpdateAsync(record.Id, record, cancellationToken);
        await LogAsync("CustodyRecord", record.Id, $"{record.CustodyNumber}: handover evidence captured", "Evidence Captured", cancellationToken);
        if (evidence.IsComplete)
        {
            await ResolveForRecordAsync(record, CustodyComplianceRules.HandoverEvidence, "Signatures and photo captured", cancellationToken);
        }

        return Results.Ok(new { record.Id, record.CustodyNumber, evidence, complete = evidence.IsComplete });
    }

    /// <summary>CR-05: the second custodian of a high-value asset, a user in User Management.</summary>
    public async Task<IResult> SetSecondaryCustodianAsync(string custodyId, SecondaryCustodianRequest request, CancellationToken cancellationToken)
    {
        var record = await FindRecordAsync(custodyId, cancellationToken);
        if (record is null)
        {
            return Results.NotFound(new { message = "Custody record not found." });
        }

        if (record.Status != CustodyStatus.CheckedOut)
        {
            return Conflict("Status", $"{record.CustodyNumber} is {record.Status}; only records in custody take a secondary custodian.");
        }

        if (string.IsNullOrWhiteSpace(request.UserId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["UserId"] = ["Choose the secondary custodian."] });
        }

        var user = await places.GetUserAsync(request.UserId.Trim(), record.ClientId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["UserId"] = [user is null ? $"User '{request.UserId}' was not found in User Management." : $"{user.Name} is {user.Status}."]
            });
        }

        var primary = new[] { record.Custodian.CustodianId, record.Custodian.CustodianCode, record.Custodian.Email };
        if (primary.Any(key => !string.IsNullOrWhiteSpace(key)
                               && new[] { user.UserId, user.UserName, user.Email }.Contains(key, StringComparer.OrdinalIgnoreCase)))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["UserId"] = ["The secondary custodian must differ from the primary one."] });
        }

        record.SecondaryCustodian = new Custodian
        {
            CustodianType = "Employee", CustodianId = user.UserId, CustodianCode = user.UserName, CustodianName = user.Name,
            DepartmentName = user.Department, Designation = user.JobTitle, Email = user.Email
        };
        Stamp(record, currentUser);
        await custodyRecords.UpdateAsync(record.Id, record, cancellationToken);
        await LogAsync("CustodyRecord", record.Id, $"{record.CustodyNumber}: secondary custodian {user.Name}", "Secondary Custodian Set", cancellationToken);
        await ResolveForRecordAsync(record, CustodyComplianceRules.DualCustody, $"Secondary custodian {user.Name} assigned", cancellationToken);
        return Results.Ok(new { record.Id, record.CustodyNumber, secondaryCustodian = record.SecondaryCustodian });
    }

    public async Task<IResult> RemoveSecondaryCustodianAsync(string custodyId, CancellationToken cancellationToken)
    {
        var record = await FindRecordAsync(custodyId, cancellationToken);
        if (record is null)
        {
            return Results.NotFound(new { message = "Custody record not found." });
        }

        if (record.SecondaryCustodian is null)
        {
            return Results.NoContent();
        }

        var name = record.SecondaryCustodian.CustodianName;
        record.SecondaryCustodian = null;
        Stamp(record, currentUser);
        await custodyRecords.UpdateAsync(record.Id, record, cancellationToken);
        await LogAsync("CustodyRecord", record.Id, $"{record.CustodyNumber}: secondary custodian {name} removed", "Secondary Custodian Removed", cancellationToken);
        return Results.NoContent();
    }

    /// <summary>CR-06: the custodian re-confirms possession and condition.</summary>
    public async Task<IResult> ConfirmAsync(string custodyId, CustodyConfirmationRequest request, CancellationToken cancellationToken)
    {
        var record = await FindRecordAsync(custodyId, cancellationToken);
        if (record is null)
        {
            return Results.NotFound(new { message = "Custody record not found." });
        }

        if (record.Status != CustodyStatus.CheckedOut)
        {
            return Conflict("Status", $"{record.CustodyNumber} is {record.Status}; only records in custody can be re-confirmed.");
        }

        if (string.IsNullOrWhiteSpace(request.Condition))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Condition"] = ["Give the asset's condition."] });
        }

        var now = DateTime.UtcNow;
        record.Confirmations.Add(new CustodyConfirmation
        {
            ConfirmedAt = now, ConfirmedBy = Actor(currentUser), Condition = request.Condition.Trim(), Remarks = Clean(request.Remarks),
            PhotoUrls = (request.PhotoUrls ?? []).Where(url => !string.IsNullOrWhiteSpace(url)).Select(url => url.Trim()).ToList()
        });
        record.LastConfirmedAt = now;
        Stamp(record, currentUser);
        await custodyRecords.UpdateAsync(record.Id, record, cancellationToken);
        await LogAsync("CustodyRecord", record.Id, $"{record.CustodyNumber}: custody re-confirmed ({request.Condition.Trim()})", "Re-confirmed", cancellationToken);
        await ResolveForRecordAsync(record, CustodyComplianceRules.PeriodicConfirmation, "Custody re-confirmed", cancellationToken);
        return Results.Ok(new { record.Id, record.CustodyNumber, record.LastConfirmedAt, confirmations = record.Confirmations });
    }

    // ---------------------------------------------------------------- rule evaluation

    private sealed record Finding(CustodyComplianceRule Rule, string SubjectType, string SubjectId, string? SubjectNumber, string AssetId,
        Custodian? Custodian, string? Department, string Details);

    private sealed record ComplianceData(
        IReadOnlyList<CustodyRecord> Active,
        IReadOnlyList<CustodyRecord> Recent,
        IReadOnlyList<TemporaryTransfer> Transfers,
        IReadOnlyDictionary<string, AssetSnapshot> Assets,
        IReadOnlyDictionary<string, decimal> Values,
        IReadOnlyDictionary<string, ComplianceUser> Users,
        IReadOnlyDictionary<string, VerificationSite> Sites,
        IReadOnlyList<MovementCustodyException> Exceptions,
        IReadOnlyDictionary<string, TransferParty?> Departments,
        IReadOnlyDictionary<string, TransferParty?> Vendors);

    private async Task<ComplianceData> LoadAsync(IReadOnlyList<CustodyComplianceRule> rules, string? clientId, DateTime now, CancellationToken cancellationToken)
    {
        var window = rules.Where(rule => rule.Code is CustodyComplianceRules.HandoverAcknowledged or CustodyComplianceRules.HandoverEvidence)
            .Select(rule => rule.DaysLimit ?? 90).DefaultIfEmpty(90).Max();
        var since = now.AddDays(-window);
        var records = await custodyRecords.GetForComplianceAsync(since, clientId, cancellationToken);
        var active = records.Where(record => record.Status == CustodyStatus.CheckedOut).ToList();
        var recent = records.Where(record => record.CheckedOutAt >= since).ToList();
        var loans = (await transfers.SearchAsync(new TemporaryTransferFilter(null, null, null, null, null, clientId), cancellationToken))
            .Where(transfer => transfer.Status is TemporaryTransferStatus.Active or TemporaryTransferStatus.ReturnInitiated)
            .ToList();

        var assetIds = records.Select(record => record.AssetId).Concat(loans.Select(loan => loan.Asset.AssetId))
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var assets = assetIds.Count == 0 ? new Dictionary<string, AssetSnapshot>() : await integration.Assets.GetManyAsync(assetIds, cancellationToken);
        var values = await sources.GetAssetValuesAsync(assets.Values.Select(asset => asset.Id).Distinct().ToList(), cancellationToken);

        var userReferences = active.Where(record => IsPerson(record.Custodian)).SelectMany(record => PersonKeys(record.Custodian))
            .Concat(active.Where(record => record.SecondaryCustodian is not null).SelectMany(record => PersonKeys(record.SecondaryCustodian!)))
            .Concat(loans.Where(loan => loan.Borrower.Type == TransferBorrowerTypes.Employee).Select(loan => loan.Borrower.UserId).OfType<string>())
            .ToList();
        var users = await sources.GetUsersAsync(userReferences, cancellationToken);
        var sites = (await places.GetSitesAsync(null, clientId, 1000, cancellationToken)).GroupBy(site => site.Id).ToDictionary(group => group.Key, group => group.First());

        var open = new List<MovementCustodyException>();
        foreach (var status in new[] { MovementCustodyExceptionStatus.Open, MovementCustodyExceptionStatus.Acknowledged })
        {
            open.AddRange(await exceptions.SearchAsync(new MovementCustodyExceptionFilter(status, null, null, clientId), cancellationToken));
        }

        var departments = new Dictionary<string, TransferParty?>(StringComparer.OrdinalIgnoreCase);
        var vendors = new Dictionary<string, TransferParty?>(StringComparer.OrdinalIgnoreCase);
        foreach (var custodian in active.Select(record => record.Custodian))
        {
            var reference = custodian.CustodianId ?? custodian.CustodianCode ?? custodian.CustodianName;
            if (string.IsNullOrWhiteSpace(reference))
            {
                continue;
            }

            if (Is(custodian, "Department") && !departments.ContainsKey(reference))
            {
                departments[reference] = await parties.GetDepartmentAsync(reference, clientId, cancellationToken);
            }
            else if (Is(custodian, "Vendor") && !vendors.ContainsKey(reference))
            {
                vendors[reference] = await parties.GetSupplierAsync(reference, clientId, cancellationToken);
            }
        }

        return new ComplianceData(active, recent, loans, assets, values, users, sites, open, departments, vendors);
    }

    private static (int Checked, List<Finding> Findings) Evaluate(CustodyComplianceRule rule, ComplianceData data, DateTime now)
    {
        var findings = new List<Finding>();
        Finding For(CustodyRecord record, string details) =>
            new(rule, "Custody Record", record.Id, record.CustodyNumber, record.AssetId, record.Custodian, DepartmentOf(record), details);

        switch (rule.Code)
        {
            case CustodyComplianceRules.HandoverAcknowledged:
            {
                var hours = rule.HoursLimit ?? 24;
                var subjects = data.Recent;
                foreach (var record in subjects.Where(record => record.Status == CustodyStatus.CheckedOut && !record.Acknowledged
                                                                && record.CheckedOutAt.AddHours(hours) < now))
                {
                    findings.Add(For(record, $"Handed over {record.CheckedOutAt:dd MMM yyyy HH:mm} UTC; not acknowledged by {record.Custodian.CustodianName} within {hours}h."));
                }

                return (subjects.Count, findings);
            }

            case CustodyComplianceRules.ActiveCustodian:
            {
                var count = 0;
                foreach (var record in data.Active)
                {
                    var custodian = record.Custodian;
                    string? problem = null;
                    if (IsPerson(custodian))
                    {
                        count++;
                        var user = UserOf(custodian, data.Users);
                        problem = user is null
                            ? PersonKeys(custodian).Any() ? $"{custodian.CustodianName} was not found in User Management." : $"{custodian.CustodianName} is not linked to a user."
                            : !user.IsActive ? $"{user.Name} is {user.Status} in User Management." : null;
                    }
                    else if (Is(custodian, "Department") || Is(custodian, "Vendor"))
                    {
                        count++;
                        var reference = custodian.CustodianId ?? custodian.CustodianCode ?? custodian.CustodianName;
                        var lookup = Is(custodian, "Department") ? data.Departments : data.Vendors;
                        var label = Is(custodian, "Department") ? "department" : "supplier";
                        lookup.TryGetValue(reference ?? "", out var party);
                        problem = party is null
                            ? $"{custodian.CustodianName} is not a {label} in Master Data."
                            : BadPartyStatuses.Contains(party.Status ?? "", StringComparer.OrdinalIgnoreCase) ? $"{party.Name} is {party.Status} in Master Data." : null;
                    }

                    if (problem is not null)
                    {
                        findings.Add(For(record, problem));
                    }
                }

                foreach (var loan in data.Transfers.Where(loan => loan.Borrower.Type == TransferBorrowerTypes.Employee))
                {
                    count++;
                    var user = loan.Borrower.UserId is { } id && data.Users.TryGetValue(id, out var found) ? found : null;
                    if (user is null || !user.IsActive)
                    {
                        findings.Add(new Finding(rule, "Temporary Transfer", loan.Id, loan.TransferNumber, loan.Asset.AssetId, BorrowerOf(loan), loan.Borrower.Department,
                            user is null ? $"Borrower {loan.Borrower.Name} was not found in User Management." : $"Borrower {user.Name} is {user.Status}."));
                    }
                }

                return (count, findings);
            }

            case CustodyComplianceRules.ReturnedByDueDate:
            {
                var returnable = data.Active.Where(record => record.ExpectedReturnDate is not null).ToList();
                foreach (var record in returnable.Where(record => record.ExpectedReturnDate < now))
                {
                    findings.Add(For(record, $"Due back {record.ExpectedReturnDate:dd MMM yyyy}; {Age(now - record.ExpectedReturnDate!.Value)} overdue."));
                }

                foreach (var loan in data.Transfers.Where(loan => loan.ExpectedReturnDate < now))
                {
                    findings.Add(new Finding(rule, "Temporary Transfer", loan.Id, loan.TransferNumber, loan.Asset.AssetId, BorrowerOf(loan), loan.Borrower.Department,
                        $"{loan.TransferType} to {loan.Borrower.Name} due back {loan.ExpectedReturnDate:dd MMM yyyy}; {Age(now - loan.ExpectedReturnDate)} overdue."));
                }

                return (returnable.Count + data.Transfers.Count, findings);
            }

            case CustodyComplianceRules.HandoverEvidence:
            {
                foreach (var record in data.Recent.Where(record => record.HandoverEvidence?.IsComplete != true))
                {
                    var evidence = record.HandoverEvidence;
                    var missing = new List<string>();
                    if (string.IsNullOrWhiteSpace(evidence?.SenderSignatureUrl)) missing.Add("sender signature");
                    if (string.IsNullOrWhiteSpace(evidence?.ReceiverSignatureUrl)) missing.Add("receiver signature");
                    if (evidence is null || evidence.PhotoUrls.Count == 0) missing.Add("condition photo");
                    findings.Add(For(record, $"Missing {string.Join(", ", missing)} for the handover on {record.CheckedOutAt:dd MMM yyyy}."));
                }

                return (data.Recent.Count, findings);
            }

            case CustodyComplianceRules.DualCustody:
            {
                var threshold = rule.ValueThreshold ?? 50000;
                var count = 0;
                foreach (var record in data.Active)
                {
                    if (!data.Assets.TryGetValue(record.AssetId, out var asset) || !data.Values.TryGetValue(asset.Id, out var value) || value < threshold)
                    {
                        continue;
                    }

                    count++;
                    var secondary = record.SecondaryCustodian;
                    var user = secondary is null ? null : UserOf(secondary, data.Users);
                    var problem = secondary is null
                        ? "no secondary custodian"
                        : PersonKeys(secondary).Intersect(PersonKeys(record.Custodian), StringComparer.OrdinalIgnoreCase).Any()
                            ? "the secondary custodian is the primary one"
                            : user is { IsActive: false } ? $"secondary custodian {user.Name} is {user.Status}" : null;
                    if (problem is not null)
                    {
                        findings.Add(For(record, $"Valued at {value.ToString("N0", CultureInfo.InvariantCulture)} (≥ {threshold.ToString("N0", CultureInfo.InvariantCulture)}): {problem}."));
                    }
                }

                return (count, findings);
            }

            case CustodyComplianceRules.PeriodicConfirmation:
            {
                var days = rule.DaysLimit ?? 90;
                var permanent = data.Active.Where(record => record.ExpectedReturnDate is null
                                                            || string.Equals(record.CustodyType, "Permanent", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var record in permanent)
                {
                    var last = record.LastConfirmedAt ?? record.AcknowledgedAt ?? record.CheckedOutAt;
                    if (last.AddDays(days) < now)
                    {
                        findings.Add(For(record, record.LastConfirmedAt is null
                            ? $"Never re-confirmed since {last:dd MMM yyyy}; due every {days} days."
                            : $"Last re-confirmed {last:dd MMM yyyy}; due every {days} days."));
                    }
                }

                return (permanent.Count, findings);
            }

            case CustodyComplianceRules.LocationMatch:
            {
                var count = 0;
                foreach (var record in data.Active.Where(record => IsPerson(record.Custodian)))
                {
                    var user = UserOf(record.Custodian, data.Users);
                    if (user is null || !data.Assets.TryGetValue(record.AssetId, out var asset) || asset.SiteId is null
                        || !data.Sites.TryGetValue(asset.SiteId, out var site) || (user.Location is null && user.SiteScope.Count == 0))
                    {
                        continue;
                    }

                    count++;
                    if (!LocationMatches(user, site))
                    {
                        findings.Add(For(record, $"{user.Name} works at {user.Location ?? "other sites"}; the asset is at {site.Name}."));
                    }
                }

                return (count, findings);
            }

            case CustodyComplianceRules.NoDiscrepancy:
            {
                var types = rule.ExceptionTypes;
                foreach (var record in data.Active)
                {
                    var open = data.Exceptions.Where(exception => (exception.RelatedCustodyId == record.Id || exception.AssetId == record.AssetId
                                                                   || (data.Assets.TryGetValue(record.AssetId, out var asset) && exception.AssetId == asset.Id))
                                                                  && (types.Count == 0 || types.Contains(exception.ExceptionType, StringComparer.OrdinalIgnoreCase)))
                        .ToList();
                    if (open.Count > 0)
                    {
                        findings.Add(For(record, string.Join("; ", open.Select(exception => $"{exception.ExceptionNumber} {exception.ExceptionType}: {exception.Title}"))));
                    }
                }

                return (data.Active.Count, findings);
            }

            default:
                return (0, findings);
        }
    }

    private static bool LocationMatches(ComplianceUser user, VerificationSite site)
    {
        if (user.SiteScope.Contains(site.Id, StringComparer.OrdinalIgnoreCase)
            || (site.Code is not null && user.SiteScope.Contains(site.Code, StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        var location = user.Location?.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            return user.SiteScope.Count == 0;
        }

        return new[] { site.Name, site.Code, site.City, site.Id }.Any(value => !string.IsNullOrWhiteSpace(value)
            && (value.Contains(location, StringComparison.OrdinalIgnoreCase) || location.Contains(value, StringComparison.OrdinalIgnoreCase)));
    }

    private CustodyComplianceViolation NewViolation(Finding finding, ComplianceData data, string key, string? clientId, DateTime now)
    {
        data.Assets.TryGetValue(finding.AssetId, out var asset);
        var site = asset?.SiteId is not null && data.Sites.TryGetValue(asset.SiteId, out var found) ? found : null;
        var loan = finding.SubjectType == "Temporary Transfer" ? data.Transfers.FirstOrDefault(item => item.Id == finding.SubjectId) : null;
        return new CustodyComplianceViolation
        {
            Id = ObjectId.GenerateNewId().ToString(),
            ClientId = clientId,
            RuleCode = finding.Rule.Code,
            RuleName = finding.Rule.Name,
            Severity = finding.Rule.Severity,
            AssetId = asset?.Id ?? finding.AssetId,
            AssetCode = asset?.Code ?? loan?.Asset.AssetCode,
            AssetName = asset?.Name ?? loan?.Asset.AssetName,
            Custodian = finding.Custodian,
            Department = finding.Department,
            SiteId = asset?.SiteId,
            SiteName = site?.Name,
            SubjectType = finding.SubjectType,
            SubjectId = finding.SubjectId,
            SubjectNumber = finding.SubjectNumber,
            Details = finding.Details,
            DetectedAt = now,
            LastSeenAt = now,
            DedupeKey = key,
            ActiveKey = key,
            Status = ComplianceViolationStatus.Open,
            CreatedAt = now,
            CreatedBy = Actor(currentUser)
        };
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(IReadOnlyList<CustodyRecord> Records, IReadOnlyList<CustodyComplianceViolation> Open,
        IReadOnlyDictionary<string, AssetSnapshot> Assets, IReadOnlyDictionary<string, VerificationSite> Sites)> BreakdownDataAsync(
        string? clientId, CancellationToken cancellationToken)
    {
        var rules = await compliance.GetRulesAsync(clientId, cancellationToken);
        var enabled = rules.Where(rule => rule.Enabled).Select(rule => rule.Code).ToHashSet();
        var records = (await custodyRecords.SearchAsync(new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, clientId), cancellationToken)).ToList();
        var open = (await compliance.GetActiveViolationsAsync(clientId, cancellationToken))
            .Where(violation => enabled.Contains(violation.RuleCode) && violation.SubjectType == "Custody Record").ToList();
        var ids = records.Select(record => record.AssetId).Distinct().ToList();
        var assets = ids.Count == 0 ? new Dictionary<string, AssetSnapshot>() : await integration.Assets.GetManyAsync(ids, cancellationToken);
        var sites = (await places.GetSitesAsync(null, clientId, 1000, cancellationToken)).GroupBy(site => site.Id).ToDictionary(group => group.Key, group => group.First());
        return (records, open, assets, sites);
    }

    private static IReadOnlyList<CustodyRecord> FilterSite(IReadOnlyList<CustodyRecord> records, IReadOnlyDictionary<string, AssetSnapshot> assets, string? siteId) =>
        string.IsNullOrWhiteSpace(siteId)
            ? records
            : records.Where(record => assets.TryGetValue(record.AssetId, out var asset) && asset.SiteId == siteId.Trim()).ToList();

    private static string? SiteOf(CustodyRecord record, IReadOnlyDictionary<string, AssetSnapshot> assets, IReadOnlyDictionary<string, VerificationSite> sites) =>
        assets.TryGetValue(record.AssetId, out var asset) && asset.SiteId is not null && sites.TryGetValue(asset.SiteId, out var site) ? site.Name : null;

    private async Task ResolveForRecordAsync(CustodyRecord record, string ruleCode, string resolution, CancellationToken cancellationToken)
    {
        var active = await compliance.GetActiveViolationsAsync(record.ClientId, cancellationToken);
        foreach (var violation in active.Where(item => item.RuleCode == ruleCode && item.SubjectId == record.Id))
        {
            Close(violation, resolution, Actor(currentUser), auto: true);
            await compliance.UpdateViolationAsync(violation, cancellationToken);
            await LogAsync(ViolationEntity, violation.Id, $"{violation.ViolationNumber}: Resolved ({resolution})", "Resolved", cancellationToken);
        }
    }

    private static void Close(CustodyComplianceViolation violation, string resolution, string actor, bool auto)
    {
        violation.Status = ComplianceViolationStatus.Resolved;
        violation.ActiveKey = null;
        violation.ResolvedAt = DateTime.UtcNow;
        violation.ResolvedBy = actor;
        violation.Resolution = resolution;
        violation.AutoResolved = auto;
    }

    private async Task<CustodyRecord?> FindRecordAsync(string id, CancellationToken cancellationToken)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return null;
        }

        var record = await custodyRecords.GetByIdAsync(id, cancellationToken);
        return Visible(record, currentUser) ? record : null;
    }

    private ComplianceRuleResponse MapRule(CustodyComplianceRule rule, CustodyComplianceRun? latest, IReadOnlyList<CustodyComplianceViolation> active)
    {
        var result = latest?.Rules.FirstOrDefault(item => item.Code == rule.Code);
        var checkedCount = result?.Checked ?? 0;
        var violations = rule.Enabled ? active.Count(violation => violation.RuleCode == rule.Code) : 0;
        var percent = Percent(Math.Max(checkedCount, violations), violations);
        return new ComplianceRuleResponse(rule.Id, rule.Code, rule.Name, rule.Description, rule.Scope, rule.Sources, rule.Severity, rule.Enabled,
            rule.HoursLimit, rule.DaysLimit, rule.ValueThreshold, rule.ExceptionTypes, checkedCount, violations, percent,
            percent >= settings.TargetPercent, rule.UpdatedAt, rule.UpdatedBy);
    }

    private static ComplianceRunResponse MapRun(CustodyComplianceRun run) => new(
        run.Id, run.Trigger, run.StartedAt, run.FinishedAt, run.Score, run.Target, run.Opened, run.Resolved, run.OpenTotal,
        run.Rules.Select(rule => new ComplianceRuleRunResponse(rule.Code, rule.Enabled, rule.Checked, rule.Violations, rule.Compliance)).ToList());

    private static ComplianceViolationResponse MapViolation(CustodyComplianceViolation violation, DateTime now)
    {
        var age = (violation.ResolvedAt ?? now) - violation.DetectedAt;
        return new ComplianceViolationResponse(violation.Id, violation.ViolationNumber, violation.RuleCode, violation.RuleName, violation.Severity,
            violation.Status ?? ComplianceViolationStatus.Open, violation.AssetId, violation.AssetCode, violation.AssetName,
            violation.Custodian?.CustodianId, violation.Custodian?.CustodianName, violation.Custodian?.CustodianType, violation.Department,
            violation.SiteId, violation.SiteName, violation.SubjectType, violation.SubjectId, violation.SubjectNumber, violation.Details,
            violation.DetectedAt, violation.LastSeenAt, Math.Round(age.TotalHours, 1), Age(age), violation.AcknowledgedBy, violation.AcknowledgedAt,
            violation.ResolvedBy, violation.ResolvedAt, violation.Resolution, violation.AutoResolved);
    }

    private static double Percent(int checkedCount, int failing) =>
        checkedCount <= 0 ? 100 : Math.Round(100.0 * Math.Max(0, checkedCount - failing) / checkedCount, 1);

    private static string Age(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h" : $"{Math.Max(0, (int)span.TotalMinutes)}m";

    private static int SeverityRank(string severity) => severity switch
    {
        ComplianceSeverity.Critical => 0,
        ComplianceSeverity.High => 1,
        ComplianceSeverity.Medium => 2,
        _ => 3
    };

    private static string? DepartmentOf(CustodyRecord record) =>
        Is(record.Custodian, "Department") ? record.Custodian.CustodianName : Clean(record.Custodian.DepartmentName);

    private static string CustodianKey(Custodian? custodian) =>
        custodian is null ? "" : custodian.CustodianId ?? custodian.CustodianCode ?? custodian.CustodianName;

    private static bool Is(Custodian custodian, string type) => string.Equals(custodian.CustodianType, type, StringComparison.OrdinalIgnoreCase);

    private static bool IsPerson(Custodian custodian) => PersonTypes.Any(type => Is(custodian, type));

    private static IEnumerable<string> PersonKeys(Custodian custodian) =>
        new[] { custodian.CustodianId, custodian.CustodianCode, custodian.Email }.Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => key!.Trim());

    private static ComplianceUser? UserOf(Custodian custodian, IReadOnlyDictionary<string, ComplianceUser> users) =>
        PersonKeys(custodian).Select(key => users.TryGetValue(key, out var user) ? user : null).FirstOrDefault(user => user is not null);

    private static Custodian BorrowerOf(TemporaryTransfer loan) => new()
    {
        CustodianType = loan.Borrower.Type == TransferBorrowerTypes.Employee ? "Employee" : "Other",
        CustodianId = loan.Borrower.UserId,
        CustodianName = loan.Borrower.Name,
        DepartmentName = loan.Borrower.Department,
        Email = loan.Borrower.Email
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Csv(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        if (text.Length > 0 && "=+-@".Contains(text[0]))
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private Task LogAsync(string entity, string id, string name, string action, CancellationToken cancellationToken) =>
        eventLogger?.LogAsync(entity, id, name, action, cancellationToken) ?? Task.CompletedTask;
}

/// <summary>Runs the compliance check on a schedule for every client with custody records.</summary>
public sealed class CustodyComplianceWorker(
    IServiceScopeFactory scopes, IMongoDatabase database, CustodyComplianceSettings settings, ILogger<CustodyComplianceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.RunEveryMinutes <= 0)
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var clients = await database.GetCollection<BsonDocument>(CustodyRecordRepository.CollectionName)
                        .Distinct<string?>("client_id", Builders<BsonDocument>.Filter.Eq("status", CustodyStatus.CheckedOut))
                        .ToListAsync(stoppingToken);
                    foreach (var clientId in clients.Distinct())
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<CustodyComplianceService>().RunForClientAsync(clientId, "Schedule", stoppingToken);
                    }
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Scheduled custody compliance check failed.");
                }

                await Task.Delay(TimeSpan.FromMinutes(Math.Max(5, settings.RunEveryMinutes)), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
