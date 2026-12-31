using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Certifications;
using A360.AuditCompliance.Api.ComplianceManagement.ExpiryRenewal;
using A360.AuditCompliance.Api.ComplianceManagement.NonConformances;
using A360.AuditCompliance.Api.ComplianceManagement.PermitManagement;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Api.InspectionCompliance;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.AuditCompliance.Domain.CapaManagement;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Domain.InspectionCompliance;
using A360.AuditCompliance.Repository.AssetAudit;

namespace A360.AuditCompliance.Api.Reports;

public enum Outcome { Compliant, InProgress, NonCompliant, NotApplicable }

/// <param name="State">The status its own screen shows.</param>
/// <param name="Outcome">Null for what is listed but not counted: an audit finding, whose asset is counted already.</param>
/// <param name="Date">The day it is from: raised, planned, issued, ...</param>
public sealed record ReportItem(string Group, string Id, string Name, string? Kind, string? Site, string State, Outcome? Outcome, DateTime? Date, DateTime? Due, string? Owner);

/// <summary>What one judged thing adds to a month of the trend; a compliance check of 80% counts for 0.8.</summary>
public sealed record TrendPoint(DateTime Month, double Compliant);

public sealed record ReportFigures(List<ReportItem> Items, List<TrendPoint> Trend);

/// <summary>
/// Collects what a report is about, limited to what the caller may see, and says what counts as compliant:
/// a verified asset, a met requirement, a valid certificate or permit, a passed inspection, a closed action or non-conformance.
/// </summary>
public sealed class ReportData(
    CampaignService campaigns, AuditFindingRepository findings, ComplianceStore<ComplianceStandard> standards, ComplianceStore<RegulatoryAuthority> authorities, ComplianceStore<Certification> certifications,
    ComplianceStore<CompliancePermit> permits, ComplianceStore<ComplianceInspection> inspections, ComplianceStore<CorrectiveAction> correctives, ComplianceStore<PreventiveAction> preventives,
    ComplianceStore<NonConformance> ncs, ComplianceStore<RenewalItem> renewals)
{
    /// <summary>The months of the trend: six, the last one that of the period's end (at most today's).</summary>
    public static List<DateTime> MonthsOf(DateTime to, DateTime today)
    {
        var last = to < today ? to : today;
        last = last.AddDays(1 - last.Day);
        return [.. Enumerable.Range(0, 6).Select(n => last.AddMonths(n - 5))];
    }

    public async Task<ReportFigures> LoadAsync(string group, DateTime from, DateTime to, CancellationToken cancellationToken)
    {
        var clock = standards.Clock;
        var months = MonthsOf(to, clock.Today);
        var figures = new ReportFigures([], []);
        if (group == ReportRules.Analytics)
        {
            // Everything once: what expires is already among the certificates and permits.
            foreach (var part in ReportRules.Groups.Where(g => g.Key is not (ReportRules.Analytics or ReportRules.Expiry))) await AddAsync(part.Key);
        }
        else
        {
            await AddAsync(group);
        }

        return figures with { Trend = figures.Trend.FindAll(p => months.Contains(p.Month)) };

        bool Within(DateTime day) => day.Date >= from && day.Date <= to;
        void Judge(DateTime day, double compliant) => figures.Trend.Add(new TrendPoint(day.Date.AddDays(1 - day.Day), compliant));
        void JudgeOutcome(DateTime day, Outcome outcome)
        {
            if (outcome is Outcome.Compliant or Outcome.NonCompliant) Judge(day, outcome == Outcome.Compliant ? 1 : 0);
        }

        async Task AddAsync(string part)
        {
            var today = clock.Today;
            switch (part)
            {
                case ReportRules.Audit:
                    foreach (var campaign in (await campaigns.ListAsync(cancellationToken)).Where(c => c.Start <= to && c.End >= (from < months[0] ? from : months[0])))
                    {
                        foreach (var asset in (await campaigns.AssetsAsync(campaign, cancellationToken)).Where(a => !a.IsExtra))
                        {
                            var outcome = asset.AuditStatus switch
                            {
                                AuditStatuses.Verified => Outcome.Compliant, AuditStatuses.NotChecked => Outcome.InProgress, AuditStatuses.NotApplicable => Outcome.NotApplicable, _ => Outcome.NonCompliant
                            };
                            DateTime? verified = asset.VerifiedOn is { } on ? clock.Local(on).Date : null;
                            if (campaign.End >= from)
                                figures.Items.Add(new ReportItem(part, $"{campaign.Code} / {asset.RegistrationId ?? asset.Key}", asset.Name, asset.Category, asset.SiteName, asset.AuditStatus, outcome, verified, campaign.End.Date, asset.VerifiedBy ?? campaign.Owner));
                            if (verified is { } day) JudgeOutcome(day, outcome);
                        }

                        // A finding says nothing about its site, so it is only for those who see all of them.
                        if (campaign.End < from || campaigns.Caller.IsLimited) continue;
                        figures.Items.AddRange((await findings.OfCampaignAsync(campaign.Id, cancellationToken)).Select(f =>
                            new ReportItem(part, $"{campaign.Code} / {f.Number}", f.Finding, $"Finding ({f.Severity})", null, f.Status ?? FindingStatuses.Open, null, f.CreatedAt is { } at ? clock.Local(at).Date : null, f.Due.Date, f.Owner)));
                    }

                    break;

                case ReportRules.Compliance:
                    foreach (var standard in await standards.ListAsync(cancellationToken))
                    {
                        foreach (var r in standard.Requirements)
                            figures.Items.Add(new ReportItem(part, $"{standard.Code} {r.Clause}".Trim(), r.Title, standard.Name, standard.SiteName, r.Status,
                                r.Status switch { "Compliant" => Outcome.Compliant, "Partial" => Outcome.InProgress, "Not Applicable" => Outcome.NotApplicable, _ => Outcome.NonCompliant }, standard.Effective, standard.NextReview, standard.Owner));
                        foreach (var check in standard.Checks) Judge(check.Date, check.Score / 100);
                    }

                    var reminder = (await authorities.SettingsAsync(cancellationToken)).ObligationReminderDays;
                    foreach (var authority in (await authorities.ListAsync(cancellationToken)).Where(a => a.Status != "Inactive"))
                    {
                        foreach (var o in authority.Obligations)
                        {
                            var state = ObligationRules.StatusOf(o, today, reminder);
                            figures.Items.Add(new ReportItem(part, $"{authority.Code}-OB-{o.Number:D3}", o.Title, authority.Name, authority.SiteName, state,
                                state switch { ObligationRules.Compliant => Outcome.Compliant, ObligationRules.DueSoon => Outcome.InProgress, _ => Outcome.NonCompliant }, o.LastDone, o.NextDue, o.Owner));
                        }
                    }

                    break;

                case ReportRules.Certification:
                    var window = (await certifications.SettingsAsync(cancellationToken)).ExpiringWindow;
                    foreach (var c in await certifications.ListAsync(cancellationToken))
                    {
                        var state = CertificationRules.StatusOf(c, today, window);
                        figures.Items.Add(new ReportItem(part, c.Code, c.Name, c.Type, c.SiteName, state, Lasting(c.ValidUntil < today, state == CertificationRules.UnderRenewal), c.IssueDate, c.ValidUntil, c.Owner));
                        // What it was before its present dates isn't known, so earlier months don't count.
                        foreach (var month in months)
                        {
                            var end = month.AddMonths(1).AddDays(-1);
                            if (end > today) end = today;
                            if (c.IssueDate <= end) Judge(month, c.ValidUntil >= end ? 1 : 0);
                        }
                    }

                    break;

                case ReportRules.Permit:
                    foreach (var p in await permits.ListAsync(cancellationToken))
                    {
                        var (state, outcome) = PermitState(p);
                        if (p.From.Date <= to && p.To.Date >= from) figures.Items.Add(new ReportItem(part, p.Code, p.Name, p.Type, p.SiteName, state, outcome, p.From.Date, p.To.Date, p.IssuedBy));
                        JudgeOutcome(p.From, outcome);
                    }

                    break;

                case ReportRules.Inspection:
                    foreach (var i in await inspections.ListAsync(cancellationToken))
                    {
                        var state = InspectionRules.ComplianceOf(i);
                        var outcome = state switch { InspectionRules.Compliant => Outcome.Compliant, InspectionRules.NonCompliant => Outcome.NonCompliant, _ => Outcome.InProgress };
                        if (Within(i.Planned)) figures.Items.Add(new ReportItem(part, i.Code, i.Title, i.Type, i.SiteName, InspectionRules.IsWaiting(i) && i.Planned < today ? InspectionRules.Overdue : state, outcome, i.Actual, i.Planned, i.Inspector));
                        JudgeOutcome(i.Actual ?? i.Planned, outcome);
                    }

                    break;

                case ReportRules.Capa:
                    foreach (var a in (await correctives.ListAsync(cancellationToken)).Cast<CapaRecord>().Concat(await preventives.ListAsync(cancellationToken)))
                        AddAction(part, a, a.Name, a is CorrectiveAction ? "Corrective" : "Preventive", a.StatusOn(today), a.StartedOn, a.Due, a.Owner);
                    break;

                case ReportRules.Nc:
                    foreach (var n in await ncs.ListAsync(cancellationToken)) AddAction(part, n, n.Name, n.Category, NonConformanceRules.StatusOf(n, today), n.RaisedOn, n.Due, n.Owner);
                    break;

                case ReportRules.Expiry:
                    foreach (var i in await renewals.ListAsync(cancellationToken))
                        figures.Items.Add(new ReportItem(part, i.Code, i.Name, i.ExpiryType, i.SiteName, RenewalRules.LabelOf(RenewalRules.BucketOf(i, today)), Lasting(i.Expiry < today, i.InRenewal), i.IssueDate, i.Expiry, i.Authority));
                    await AddAsync(ReportRules.Certification);
                    figures.Items.AddRange((await permits.ListAsync(cancellationToken)).Where(p => p.Status == PermitRules.Active)
                        .Select(p => (Permit: p, Now: PermitState(p))).Select(p => new ReportItem(ReportRules.Permit, p.Permit.Code, p.Permit.Name, p.Permit.Type, p.Permit.SiteName, p.Now.State, p.Now.Outcome, p.Permit.From.Date, p.Permit.To.Date, p.Permit.IssuedBy)));
                    break;
            }
        }

        void AddAction(string part, ComplianceRecord record, string name, string kind, string state, DateTime started, DateTime due, string? owner)
        {
            var outcome = state switch { CapaStatus.Closed => Outcome.Compliant, CapaStatus.Overdue => Outcome.NonCompliant, _ => Outcome.InProgress };
            if (Within(started)) figures.Items.Add(new ReportItem(part, record.Code, name, kind, record.SiteName, state, outcome, started.Date, due.Date, owner));
            JudgeOutcome(started, outcome);
        }

        (string State, Outcome Outcome) PermitState(CompliancePermit p)
        {
            var state = PermitRules.StatusOf(p, clock.Now);
            return (state, state switch { PermitRules.Expired or PermitRules.Rejected => Outcome.NonCompliant, PermitRules.Pending or PermitRules.OnHold => Outcome.InProgress, _ => Outcome.Compliant });
        }

        // Expiring soon is still compliant; being renewed doesn't make an expired one valid.
        static Outcome Lasting(bool expired, bool inRenewal) => expired ? Outcome.NonCompliant : inRenewal ? Outcome.InProgress : Outcome.Compliant;
    }
}
