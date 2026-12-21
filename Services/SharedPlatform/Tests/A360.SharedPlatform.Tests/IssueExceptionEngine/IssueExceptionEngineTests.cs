using Microsoft.AspNetCore.Http;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.IssueExceptionEngine.IssueEngineHarness;

namespace A360.SharedPlatform.Tests.IssueExceptionEngine;

public sealed class IssueRuleTests
{
    [Fact]
    public void Capa_status_rolls_up_for_the_closure_list()
    {
        Assert.Equal(IssueClosureEndpoints.CapaNone, IssueClosureEndpoints.CapaStatusOf([]));
        Assert.Equal(IssueCapaStatus.Completed, IssueClosureEndpoints.CapaStatusOf([IssueCapaStatus.Completed, IssueCapaStatus.Cancelled]));
        Assert.Equal(IssueCapaStatus.InProgress, IssueClosureEndpoints.CapaStatusOf([IssueCapaStatus.Completed, IssueCapaStatus.Open]));
        Assert.Equal(IssueCapaStatus.Open, IssueClosureEndpoints.CapaStatusOf([IssueCapaStatus.Open]));
    }

    [Fact]
    public void Times_and_numbers_read_like_the_screens()
    {
        Assert.Equal("3 h 47 min", IssueTimes.Duration(TimeSpan.FromMinutes(227)));
        Assert.Equal("2 d 4 h", IssueTimes.Duration(TimeSpan.FromHours(52)));
        Assert.Equal("100478", IssueNumbers.Suffix("INC-100478"));
        Assert.Equal("Root Cause", IssueStages.Advance(IssueStages.RootCause, IssueStages.Investigation));   // never goes back

        var settings = new IssueExceptionEngineSettings();
        var opened = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var record = new IssueRecord { CreatedAt = opened, Priority = "High", DueAt = IssueTimes.DueAt(opened, "High", settings) };
        Assert.Equal(opened.AddHours(24), record.DueAt);
        Assert.Equal(IssueTimes.WithinSla, IssueTimes.SlaStatus(record, opened.AddHours(2), settings));
        Assert.Equal(IssueTimes.AtRisk, IssueTimes.SlaStatus(record, opened.AddHours(20), settings));
        Assert.Equal(IssueTimes.Breached, IssueTimes.SlaStatus(record, opened.AddHours(25), settings));
    }
}

[Collection(MongoCollection.Name)]
public sealed class IssueExceptionEngineTests(MongoFixture mongo)
{
    private static string Csv(IResult result) =>
        System.Text.Encoding.UTF8.GetString(Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult>(result).FileContents.ToArray()).TrimStart('\uFEFF');

    [Fact]
    public async Task Lists_export_with_their_filters_or_only_the_ticked_rows()
    {
        var engine = await CreateAsync(mongo);
        var incident = Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident()));
        var defect = Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident("Vibration sensor, out of range", "Defect", "Medium")));
        Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident("Incorrect asset location on map", "Issue", "Low")));

        IResult Records(string? ids = null, string? type = null) => IssueExportEndpoints.RecordsAsync(
            "csv", ids, type, null, null, null, null, null, null, IssueEngineHarness.Http, engine.Records, engine.Settings, Admin, Admin, default).Result;
        var all = Csv(Records()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, all.Length);
        Assert.StartsWith("\"Ref. No.\",\"Title / Summary\",\"Type\",\"Category\",\"Priority\",\"Status\"", all[0]);
        Assert.Equal(["\"DEF-100002\""], Csv(Records(type: "Defect")).Split("\r\n").Skip(1).Where(l => l.Length > 0).Select(l => l.Split(',')[0]));
        var ticked = Csv(Records($"{incident.Id}, {defect.Number}")).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, ticked.Length);
        Assert.Contains("\"Vibration sensor, out of range\"", ticked[2] + ticked[1]);

        var xlsx = await IssueExportEndpoints.ClosuresAsync("xlsx", null, null, null, null, null, IssueEngineHarness.Http, engine.Records, engine.Capas, engine.Settings, Admin, Admin, default);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult>(xlsx).ContentType);
        Assert.StartsWith("\"CAPA Ref.\",\"Title / Summary\"", Csv(await IssueExportEndpoints.CapasAsync("csv", null, null, null, null, null, null, null, null, IssueEngineHarness.Http, engine.Capas, Admin, Admin, default)));
    }

    [Fact]
    public async Task A_record_goes_from_incident_to_closure()
    {
        var engine = await CreateAsync(mongo);

        // Incident / Defect / Issue: anyone signed in may report; numbers share one sequence.
        var incident = Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident()));
        var defect = Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident("Vibration sensor out of range", "Defect", "Medium")));
        Assert.Equal(("INC-100001", "DEF-100002"), (incident.Number, defect.Number));
        Assert.Equal((IssueStatus.Open, IssueStages.Reported, "Ravi Tech"), (incident.Status, incident.Stage, incident.AssignedTo.Name));
        Assert.Equal(incident.CreatedAt!.Value.AddHours(24), incident.DueAt);

        // Investigation: the assignee may start it; one open per record.
        var investigation = Value<IssueInvestigationResponse>(await engine.InvestigateAsync(Tech,
            new SaveIssueInvestigationRequest(incident.Number, "isha", "technical", "High", "Check the air filter"))).Investigation;
        Assert.Equal(("INV-100001", "Technical", "Isha Verma K"), (investigation.Number, investigation.InvestigationType, investigation.Owner.Name));
        Assert.Equal(409, StatusOf(await engine.InvestigateAsync(Tech, new SaveIssueInvestigationRequest(incident.Id, "isha", "Technical", "High"))));
        var record = Value<IssueRecordResponse>(await engine.GetRecordAsync(Tech, incident.Id));
        Assert.Equal((IssueStatus.InProgress, IssueStages.Investigation), (record.Record.Status, record.Record.Stage));

        // Root cause: one per record, with the analysis tabs.
        var rca = Value<IssueRootCauseResponse>(await engine.RcaAsync(Tech, new SaveIssueRootCauseRequest(
            incident.Id, "isha", null, "Clogged air filter overheated the compressor", ["Why did it stop? Overheated", "Why? Filter clogged"],
            [new IssueFishboneBranchRequest("machine", ["Worn-out component"]), new IssueFishboneBranchRequest("Man", ["Insufficient training"])],
            ["No preventive schedule"])));
        Assert.Equal(("RCA-100001", IssueRootCauseStatus.InProgress), (rca.RootCause.Number, rca.RootCause.Status));
        Assert.Equal(["Machine", "Man (People)"], rca.Fishbone.Select(b => b.Category));
        Assert.Equal(409, StatusOf(await engine.RcaAsync(Tech, new SaveIssueRootCauseRequest(incident.Id, "isha", null, "Again"))));

        // CAPA: many per record, linked to the RCA.
        var due = DateTime.UtcNow.Date.AddDays(10);
        var corrective = Value<IssueCapaResponse>(await engine.CapaAsync(Tech, new SaveIssueCapaRequest(
            incident.Number, "Replace air filter & update maintenance schedule", "corrective", "High", "tech", due))).Capa;
        var preventive = Value<IssueCapaResponse>(await engine.CapaAsync(Tech, new SaveIssueCapaRequest(
            null, "Add filter checks to PM", "Preventive", "Medium", "isha", due, RootCause: rca.RootCause.Number))).Capa;
        Assert.Equal(("CAPA-100001", "CAPA-100001-2"), (corrective.Number, preventive.Number));
        Assert.Equal(rca.RootCause.Id, corrective.RootCauseId);

        // Closure: nothing can close yet.
        var blocked = await engine.CloseAsync(Tech, incident.Id);
        Assert.Equal(422, StatusOf(blocked));

        var closure = Value<IssueClosureResponse>(await engine.SaveClosureAsync(Tech, incident.Id,
            new SaveIssueClosureRequest("Compressor restarted after replacing air filter.", "on-site inspection", "isha", DateTime.UtcNow,
                "Issue resolved and verified.")));
        Assert.Equal((IssueStatus.Resolved, IssueResolutionStatus.Resolved, IssueApprovalStatus.Pending), (closure.Record.Status, closure.Closure!.ResolutionStatus, closure.Closure.ApprovalStatus));
        Assert.Equal(["Completed", "Completed", "Current", "Pending"], closure.Workflow.Select(s => s.State));
        Assert.Contains(closure.Blockers, b => b.Contains("waiting for approval"));
        Assert.Contains(closure.Blockers, b => b.Contains("INV-100001"));
        Assert.Contains(closure.Blockers, b => b.Contains("RCA-100001"));
        Assert.Contains(closure.Blockers, b => b.Contains("CAPA-100001, CAPA-100001-2"));

        Assert.Equal(403, StatusOf(await engine.DecideAsync(Tech, incident.Id, true)));     // approving needs the permission
        Value<IssueClosureResponse>(await engine.DecideAsync(Admin, incident.Id, true, "Looks good"));

        Value<IssueInvestigationResponse>(await engine.UpdateInvestigationAsync(Tech, investigation.Id,
            new SaveIssueInvestigationRequest(null, null, null, null, Findings: "Filter clogged", Status: "Completed")));
        Value<IssueRootCauseResponse>(await engine.UpdateRcaAsync(Tech, rca.RootCause.Id, new SaveIssueRootCauseRequest(null, null, "completed", null)));
        Value<IssueCapaResponse>(await engine.CompleteCapaAsync(Tech, corrective.Id, "Filter replaced"));
        Value<IssueCapaResponse>(await engine.UpdateCapaAsync(Admin, preventive.Id, new SaveIssueCapaRequest(null, null, null, null, null, null, Status: "Cancelled")));

        var closed = Value<IssueClosureResponse>(await engine.CloseAsync(Tech, incident.Id));
        Assert.Equal((IssueStatus.Closed, IssueStages.Closed, IssueTimes.WithinSla), (closed.Record.Status, closed.Record.Stage, closed.Summary.SlaStatus));
        Assert.Empty(closed.Blockers);
        Assert.Equal(["Reported", "Investigation started", "RCA created", "CAPA created", "CAPA created"], closed.History.Take(5).Select(h => h.Action));
        Assert.Equal("Closed", closed.History[^1].Action);

        // Closed records leave the To Close list and count on the cards; work on them is refused until reopened.
        Assert.Equal(0, Value<IssuePage<IssueClosureRow>>(await engine.ClosuresAsync(Admin)).Total);
        Assert.Equal(1, Value<IssueClosureCards>(await engine.ClosureCardsAsync(Admin)).ClosedWithinSla);
        Assert.Equal((2, 1, 1), Value<IssueRecordCards>(await engine.RecordCardsAsync(Admin)) is var cards ? (cards.TotalRecords, cards.Open, cards.Closed) : default);
        Assert.Equal(409, StatusOf(await engine.UpdateRecordAsync(Admin, incident.Id, new SaveIssueRecordRequest(null, null, "New title", null, null))));
        Assert.Equal(400, StatusOf(await engine.ReopenAsync(Admin, incident.Id, " ")));
        var reopened = Value<IssueRecordSummary>(await engine.ReopenAsync(Admin, incident.Id, "Compressor stopped again"));
        Assert.Equal((IssueStatus.InProgress, IssueStages.Closure), (reopened.Status, reopened.Stage));
    }

    [Fact]
    public async Task Records_are_checked_and_only_their_people_work_on_them()
    {
        var engine = await CreateAsync(mongo);
        var errors = Errors(await engine.ReportAsync(Stranger, new SaveIssueRecordRequest(null, null, null, null, "ghost")));
        Assert.Equal(["AssignedTo", "Category", "Priority", "Title", "Type"], errors.Keys.Order());
        Assert.Contains("isn't an active user", errors["AssignedTo"][0]);

        var issue = Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident("Incorrect asset location on map", "issue", "low")));
        Assert.Equal(("ISS-100001", "Issue", "Low"), (issue.Number, issue.Type, issue.Priority));

        // The reporter isn't the assignee: no permission, no work.
        Assert.Equal(403, StatusOf(await engine.InvestigateAsync(Stranger, new SaveIssueInvestigationRequest(issue.Id, "isha", "Technical", "Low"))));
        Assert.Equal(403, StatusOf(await engine.UpdateRecordAsync(Stranger, issue.Id, new SaveIssueRecordRequest(null, null, "x", null, null))));

        // The type is part of the number.
        Assert.Contains("Type", Errors(await engine.UpdateRecordAsync(Tech, issue.Id, new SaveIssueRecordRequest("Incident", null, null, null, null))).Keys);

        var updated = Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, issue.Id, new SaveIssueRecordRequest(null, null, null, "Critical", "isha")));
        Assert.Equal(("Critical", "Isha Verma K", "Incorrect asset location on map"), (updated.Priority, updated.AssignedTo.Name, updated.Title));
        Assert.Equal(issue.CreatedAt!.Value.AddHours(4), updated.DueAt);   // new priority, new target

        Assert.Equal(1, Value<IssuePage<IssueRecordSummary>>(await engine.RecordsAsync(Admin, type: "Issue", search: "map")).Total);
        Assert.Equal(0, Value<IssuePage<IssueRecordSummary>>(await engine.RecordsAsync(Admin, type: "Incident")).Total);
    }

    [Fact]
    public async Task A_record_with_work_is_cancelled_not_deleted()
    {
        var engine = await CreateAsync(mongo);
        var fresh = Value<IssueRecordSummary>(await engine.ReportAsync(Tech, Incident("Logged by mistake")));
        Assert.Equal(403, StatusOf(await engine.DeleteRecordAsync(Tech, fresh.Id)));      // delete needs the permission
        Assert.Equal(204, StatusOf(await engine.DeleteRecordAsync(Admin, fresh.Id)));

        var worked = Value<IssueRecordSummary>(await engine.ReportAsync(Tech, Incident()));
        Value<IssueInvestigationResponse>(await engine.InvestigateAsync(Tech, new SaveIssueInvestigationRequest(worked.Id, "tech", "Process", "Medium")));
        Assert.Equal(409, StatusOf(await engine.DeleteRecordAsync(Admin, worked.Id)));
        var cancelled = Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, worked.Id, new SaveIssueRecordRequest(null, null, null, null, null, Status: "cancelled")));
        Assert.Equal(IssueStatus.Cancelled, cancelled.Status);
        Assert.Equal(409, StatusOf(await engine.CapaAsync(Admin, new SaveIssueCapaRequest(worked.Id, "Fix", "Corrective", "Low", "tech", DateTime.UtcNow.AddDays(1)))));
    }

    [Fact]
    public async Task A_rejected_closure_goes_back_to_verification()
    {
        var engine = await CreateAsync(mongo);
        var record = Value<IssueRecordSummary>(await engine.ReportAsync(Tech, Incident()));

        // Verification is all three fields or none.
        Assert.Contains("VerifiedBy", Errors(await engine.SaveClosureAsync(Tech, record.Id, new SaveIssueClosureRequest("Fixed", "On-site Inspection"))).Keys);
        var resolution = Value<IssueClosureResponse>(await engine.SaveClosureAsync(Tech, record.Id, new SaveIssueClosureRequest("Fixed")));
        Assert.Equal((IssueStatus.InProgress, IssueResolutionStatus.UnderValidation, "Current"), (resolution.Record.Status, resolution.Closure!.ResolutionStatus, resolution.Workflow[1].State));
        Assert.Equal(IssueClosureSteps.Verify, Value<IssuePage<IssueClosureRow>>(await engine.ClosuresAsync(Admin)).Items.Single().ClosureStep);

        Value<IssueClosureResponse>(await engine.SaveClosureAsync(Tech, record.Id, new SaveIssueClosureRequest("Fixed", "Remote Monitoring", "isha", DateTime.UtcNow)));
        Assert.Equal(400, StatusOf(await engine.DecideAsync(Admin, record.Id, false)));    // a reason is needed
        var rejected = Value<IssueClosureResponse>(await engine.DecideAsync(Admin, record.Id, false, "Need test evidence"));
        Assert.Equal((IssueStatus.InProgress, IssueApprovalStatus.Rejected, (IssuePerson?)null), (rejected.Record.Status, rejected.Closure!.ApprovalStatus, rejected.Closure.VerifiedBy));
        Assert.Equal(409, StatusOf(await engine.DecideAsync(Admin, record.Id, true)));     // not verified any more

        Value<IssueClosureResponse>(await engine.SaveClosureAsync(Tech, record.Id, new SaveIssueClosureRequest("Fixed", "Test / Validation", "isha", DateTime.UtcNow)));
        Value<IssueClosureResponse>(await engine.DecideAsync(Admin, record.Id, true));
        Assert.Equal(IssueStatus.Closed, Value<IssueClosureResponse>(await engine.CloseAsync(Tech, record.Id)).Record.Status);
    }
}
