using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.IssueExceptionEngine.IssueEngineHarness;

namespace A360.SharedPlatform.Tests.IssueExceptionEngine;

/// <summary>What the five screens need beyond the engine's own lists.</summary>
[Collection(MongoCollection.Name)]
public sealed class IssueScreenTests(MongoFixture mongo)
{
    private static async Task<IssueRecordSummary> NewAsync(IssueEngineHarness engine, string title = "Compressor stopped", string priority = "High") =>
        Value<IssueRecordSummary>(await engine.ReportAsync(Stranger, Incident(title, priority: priority)));

    [Fact]
    public async Task A_record_can_wait_be_resolved_and_be_taken_up_again()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        Assert.Equal(IssueStatus.PendingAction, Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, record.Id, Change("pending action"))).Status);

        var resolved = Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, record.Id, Change("Resolved")));
        Assert.Equal(IssueStatus.Resolved, resolved.Status);
        Assert.NotNull(resolved.ResolvedAt);
        var row = await engine.RowAsync(Admin, record.Id);
        Assert.Equal("tech", row.Closure!.ResolvedBy);
        Assert.NotEmpty(row.Blockers);  // still to be verified and approved

        Assert.Equal(400, StatusOf(await engine.ReopenAsync(Admin, record.Id, " ")));
        var again = Value<IssueRecordSummary>(await engine.ReopenAsync(Admin, record.Id, "Stopped again"));
        Assert.Equal((null, 1), (again.ResolvedAt, again.ReopenCount));
        Assert.True(again.Status is IssueStatus.Open or IssueStatus.InProgress);
        Assert.Equal(409, StatusOf(await engine.ReopenAsync(Admin, record.Id, "Not closed")));
        Assert.Equal(403, StatusOf(await engine.UpdateRecordAsync(Stranger, record.Id, Change("Resolved"))));
    }

    [Fact]
    public async Task Files_go_on_a_record_only_with_a_web_address()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        Assert.Equal(400, StatusOf(await engine.AttachAsync(Tech, record.Id, "x.pdf", "javascript:alert(1)")));
        Assert.Equal(400, StatusOf(await engine.AttachAsync(Tech, record.Id, "x.pdf", "file:///c:/x.pdf")));
        var file = Value<IssueAttachment>(await engine.AttachAsync(Stranger, record.Id, "photo.jpg", "http://media.test/uploads/issues/a.jpg", "Mobile App"));  // who reported it
        Assert.Equal(("photo.jpg", "Mobile App"), (file.FileName, file.Source));
        Assert.Equal(403, StatusOf(await engine.AttachAsync(Isha, record.Id, "y.jpg", "http://media.test/y.jpg")));
        Assert.Equal(["photo.jpg"], (await engine.RowAsync(Admin, record.Id)).Attachments.Select(a => a.FileName));
        Assert.Equal(204, StatusOf(await engine.DetachAsync(Tech, record.Id, file.Id)));
        Assert.Equal(404, StatusOf(await engine.DetachAsync(Tech, record.Id, file.Id)));
        Assert.Empty((await engine.RowAsync(Admin, record.Id)).Attachments);
    }

    [Fact]
    public async Task An_investigation_keeps_its_phase_start_and_first_findings()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        var start = DateTime.UtcNow.AddHours(-3);
        Assert.Contains("StartedAt", Errors(await engine.InvestigateAsync(Tech, new SaveIssueInvestigationRequest(record.Id, "isha", "Technical", "High", StartedAt: DateTime.UtcNow.AddHours(2)))).Keys);
        var id = Value<IssueInvestigationResponse>(await engine.InvestigateAsync(Tech, new SaveIssueInvestigationRequest(record.Id, "isha", "Data Quality", "High", StartedAt: start))).Investigation.Id;
        var saved = (await engine.RowAsync(Admin, record.Id)).Investigation!;
        Assert.Equal("Evidence Collection", saved.CurrentPhase);
        Assert.True(Math.Abs((saved.StartedAt - start).TotalSeconds) < 1);

        Assert.Contains("CurrentPhase", Errors(await engine.UpdateInvestigationAsync(Tech, id, new SaveIssueInvestigationRequest(null, null, null, null, CurrentPhase: "Guessing"))).Keys);
        Value<IssueInvestigationResponse>(await engine.UpdateInvestigationAsync(Tech, id, new SaveIssueInvestigationRequest(
            null, null, null, null, CurrentPhase: "data analysis", Preliminary: new IssuePreliminary { FaultCode = " E-42 ", Temperature = "92 C" })));
        Value<IssueInvestigationResponse>(await engine.UpdateInvestigationAsync(Tech, id, new SaveIssueInvestigationRequest(null, null, null, null, "Only notes")));
        saved = (await engine.RowAsync(Admin, record.Id)).Investigation!;
        Assert.Equal(("Data Analysis", "E-42", "92 C", "Only notes"), (saved.CurrentPhase, saved.Preliminary!.FaultCode, saved.Preliminary.Temperature, saved.Notes));
    }

    [Fact]
    public async Task Whys_are_kept_as_question_and_answer_and_older_text_stays_readable()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        var rca = Value<IssueRootCauseResponse>(await engine.RcaAsync(Tech, new SaveIssueRootCauseRequest(record.Id, "isha", null, "Heat", ["Why? Heat"]))).RootCause;
        var row = await engine.RowAsync(Admin, record.Id);
        Assert.Equal((1, 0), (row.RootCause!.FiveWhys.Count, row.RootCause.Whys.Count));

        Assert.Contains("Whys", Errors(await engine.UpdateRcaAsync(Tech, rca.Id, new SaveIssueRootCauseRequest(null, null, null, null, Whys: [new("Why?", "")]))).Keys);
        Value<IssueRootCauseResponse>(await engine.UpdateRcaAsync(Tech, rca.Id, new SaveIssueRootCauseRequest(
            null, null, null, null, Whys: [new("Why did it stop?", "Overheated"), new("", " ")], Downtime: "3 h", ProductionImpact: "Line 2", RecurrenceRisk: "Low")));
        var saved = (await engine.RowAsync(Admin, record.Id)).RootCause!;
        Assert.Equal(["Why did it stop? Overheated"], saved.FiveWhys);
        Assert.Equal("Overheated", Assert.Single(saved.Whys).Answer);
        Assert.Equal(("3 h", "Line 2", "Low"), (saved.Downtime, saved.ProductionImpact, saved.RecurrenceRisk));
    }

    [Fact]
    public async Task Capa_tasks_are_ticked_one_by_one_also_by_their_own_owner()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        var today = DateTime.UtcNow.Date;
        var capa = Value<IssueCapaResponse>(await engine.CapaAsync(Tech, new SaveIssueCapaRequest(record.Id, "Replace filter", "Corrective", "High", "tech", today))).Capa;
        Assert.False((await engine.RowAsync(Admin, record.Id)).Capas.Single().Overdue);  // due today = until the day ends
        Assert.Contains("Label", Errors(await engine.AddTaskAsync(Tech, capa.Id, " ")).Keys);
        Value<IssueCapaResponse>(await engine.AddTaskAsync(Tech, capa.Id, "Order part", "isha"));
        var tasks = Value<IssueCapaResponse>(await engine.AddTaskAsync(Tech, capa.Id, "Fit part")).Tasks;
        Assert.Equal(["Isha Verma K", "Ravi Tech"], tasks.Select(t => t.Owner.Name));

        Assert.Equal(403, StatusOf(await engine.SetTaskAsync(Stranger, capa.Id, tasks[0].Id, true)));
        Assert.Equal(403, StatusOf(await engine.SetTaskAsync(Isha, capa.Id, tasks[1].Id, true)));
        await Task.WhenAll(engine.SetTaskAsync(Isha, capa.Id, tasks[0].Id, true), engine.SetTaskAsync(Tech, capa.Id, tasks[1].Id, true));
        var row = await engine.RowAsync(Admin, record.Id);
        Assert.All(row.Capas.Single().Capa.Tasks, t => Assert.True(t.Done));
        Assert.Equal(2, row.History.Count(h => h.Action.EndsWith("completed")));
        Assert.Equal(404, StatusOf(await engine.SetTaskAsync(Tech, capa.Id, "nope", true)));
        // Saving the CAPA's details leaves its tasks alone.
        Value<IssueCapaResponse>(await engine.UpdateCapaAsync(Tech, capa.Id, new SaveIssueCapaRequest(null, "Replace the filter", null, null, null, null)));
        Assert.Equal(2, (await engine.RowAsync(Admin, record.Id)).Capas.Single().Capa.Tasks.Count);
    }

    [Fact]
    public async Task Closing_needs_every_named_sign_off()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        async Task VerifyAsync(string text) => Value<IssueClosureResponse>(await engine.SaveClosureAsync(Tech, record.Id,
            new SaveIssueClosureRequest(text, "On-site Inspection", "isha", DateTime.UtcNow, "ok")));
        await VerifyAsync("Filter replaced");
        Assert.Equal(400, StatusOf(await engine.DecideAsync(Admin, record.Id, true, role: "Janitor")));
        Assert.Equal(403, StatusOf(await engine.DecideAsync(Tech, record.Id, true, role: "Asset Owner")));
        var one = Value<IssueClosureResponse>(await engine.DecideAsync(Admin, record.Id, true, role: "asset owner"));
        Assert.Equal(IssueApprovalStatus.Pending, one.Closure!.ApprovalStatus);
        Assert.Equal(["Approved", "Pending", "Pending"], one.SignOffs.Select(s => s.State));
        Assert.Equal(409, StatusOf(await engine.DecideAsync(Admin, record.Id, true, role: "Asset Owner")));
        Assert.Equal(422, StatusOf(await engine.CloseAsync(Tech, record.Id)));

        await VerifyAsync("Filter and belt replaced");  // another resolution: signed off anew
        Assert.All((await engine.RowAsync(Admin, record.Id)).SignOffs, s => Assert.Equal("Pending", s.State));
        foreach (var role in engine.Settings.SignOffRoles) Value<IssueClosureResponse>(await engine.DecideAsync(Admin, record.Id, true, role: role));
        Assert.Empty((await engine.RowAsync(Admin, record.Id)).Blockers);
        Value<IssueClosureResponse>(await engine.CloseAsync(Tech, record.Id));
        var row = await engine.RowAsync(Admin, record.Id);
        Assert.NotNull(row.ClosedAt);
        Assert.NotNull(row.TotalClosureTime);

        Value<IssueRecordSummary>(await engine.ReopenAsync(Admin, record.Id, "Came back"));
        Assert.All((await engine.RowAsync(Admin, record.Id)).SignOffs, s => Assert.Equal("Pending", s.State));
    }

    [Fact]
    public async Task People_are_told_when_assigned_close_to_the_target_and_past_it_once_each()
    {
        var engine = await CreateAsync(mongo);
        var record = await NewAsync(engine);
        var due = record.DueAt!.Value;
        Assert.Equal(0, await engine.Escalation.ScanAsync(due.AddHours(-5), default));
        Assert.Equal(1, await engine.Escalation.ScanAsync(due.AddHours(-1), default));
        Assert.Equal(0, await engine.Escalation.ScanAsync(due.AddMinutes(-30), default));
        Assert.Equal(1, await engine.Escalation.ScanAsync(due.AddMinutes(1), default));
        Assert.Equal(0, await engine.Escalation.ScanAsync(due.AddHours(3), default));
        var told = await engine.InAppAsync();
        Assert.Equal([NotificationEventTypes.IssueAssigned, NotificationEventTypes.IssueSlaAtRisk, NotificationEventTypes.IssueSlaBreached], told.Select(t => t.EventType));
        Assert.Equal(["Supervisor"], told[1].RecipientRoles!);
        Assert.Equal(["Manager"], told[2].RecipientRoles!);
        Assert.Equal(3, (await engine.RowAsync(Admin, record.Id)).Record.EscalationLevel);

        Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, record.Id, Change(assignedTo: "isha")));
        Assert.Equal(["isha"], (await engine.InAppAsync())[^1].RecipientUsers!);

        var resolved = await NewAsync(engine, "Other");
        Value<IssueRecordSummary>(await engine.UpdateRecordAsync(Tech, resolved.Id, Change("Resolved")));
        Assert.Equal(0, await engine.Escalation.ScanAsync(due.AddDays(9), default));
    }

    [Fact]
    public async Task The_board_reads_older_documents_and_says_how_many_there_are()
    {
        var engine = await CreateAsync(mongo);
        var first = await NewAsync(engine, "First");
        await NewAsync(engine, "Second");
        // As written before these fields existed.
        await engine.Database.GetCollection<IssueRecord>(IssueRecordRepository.CollectionName).UpdateOneAsync(Builders<IssueRecord>.Filter.Eq(r => r.Id, first.Id), Builders<IssueRecord>.Update
            .Unset("attachments").Unset("resolved_at").Unset("reopen_count").Unset("escalation_level"));
        var board = await engine.BoardAsync(Admin, pageSize: 1);
        Assert.Equal((2L, 1, "Second"), (board.Total, board.Items.Count, board.Items[0].Record.Title));
        Assert.Equal("First", Assert.Single((await engine.BoardAsync(Admin, pageSize: 1, page: 2)).Items).Record.Title);
        Assert.Equal("First", Assert.Single((await engine.BoardAsync(Admin, id: first.Id)).Items).Record.Title);
        Assert.Empty((await engine.BoardAsync(Admin, id: "gone")).Items);
        var old = await engine.RowAsync(Admin, first.Id);
        Assert.Empty(old.Attachments);
        Assert.Equal(0, old.Record.ReopenCount);
        Assert.Empty((await engine.BoardAsync(Admin, DateTimeOffset.UtcNow.AddMinutes(5))).Items);
    }

    [Fact]
    public async Task Locations_come_from_master_data()
    {
        var engine = await CreateAsync(mongo);
        await engine.Database.GetCollection<BsonDocument>("master_sites").InsertManyAsync(
            [new() { ["site_name"] = "Chennai" }, new() { ["site_name"] = "Hidden", ["client_id"] = "other" }, new() { ["site_name"] = "Gone", ["is_deleted"] = true }]);
        await engine.Database.GetCollection<BsonDocument>("master_locations").InsertOneAsync(new() { ["location_name"] = "Store 1", ["client_id"] = "c1" });
        Assert.Equal(["Chennai", "Store 1"], await new IssueLocations(engine.Database).NamesAsync("c1", default));
    }
}

public sealed class IssueRecurrenceTests
{
    private static readonly DateTime Done = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly IssueRecord Record = new() { Id = "r", Asset = "AST-1 (UPS)", Category = "Equipment", CreatedAt = Done.AddDays(-2) };

    private static IssueOccurrence At(string id, int days) => new(id, "AST-1", null, "Equipment", Done.AddDays(days));

    [Fact]
    public void Effectiveness_waits_for_the_observation_time_unless_it_comes_back()
    {
        List<IssueOccurrence> before = [At("r", -2), At("a", -5)];
        Assert.Null(IssueBoardEndpoints.Recurrence(Record, before, null, Done, 30));
        Assert.Null(IssueBoardEndpoints.Recurrence(Record, null, Done, Done, 30));
        Assert.Equal(new IssueRecurrence(0, 2, null), IssueBoardEndpoints.Recurrence(Record, before, Done, Done.AddDays(10), 30));
        Assert.Equal(new IssueRecurrence(0, 2, 100), IssueBoardEndpoints.Recurrence(Record, before, Done, Done.AddDays(31), 30));
        Assert.Equal(new IssueRecurrence(1, 2, 50), IssueBoardEndpoints.Recurrence(Record, [.. before, At("b", 3)], Done, Done.AddDays(10), 30));
    }

    [Fact]
    public void The_same_asset_is_known_with_or_without_its_name() =>
        Assert.Equal(IssueBoardEndpoints.KeyOf("AST-1", null, "equipment"), IssueBoardEndpoints.KeyOf("AST-1 (UPS)", null, "Equipment"));
}
