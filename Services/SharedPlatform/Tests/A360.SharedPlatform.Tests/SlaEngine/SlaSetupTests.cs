using System.Text;
using System.Text.Json;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.IssueExceptionEngine;
using Microsoft.AspNetCore.Http;
using static A360.SharedPlatform.Tests.SlaEngine.SlaEngineHarness;

namespace A360.SharedPlatform.Tests.SlaEngine;

/// <summary>The tabs the SLA screens share: Rules &amp; Targets, Applicability, Escalation Matrix, SLA Calendar, and what they make the engine do.</summary>
[Collection(MongoCollection.Name)]
public sealed class SlaSetupTests(MongoFixture mongo)
{
    private static readonly IssueActor Admin = new("admin", true);
    private static readonly IssueActor Viewer = new("viewer", false, "View");
    private static readonly NullEventLogger Log = new();
    private static readonly PlatformActor AdminPerson = Person("admin");
    private static HttpContext Http => new DefaultHttpContext();

    // The harness starts clocks without a client; the endpoints act for client c1, so these tests save the shared setup directly.
    private static async Task SetupAsync(SlaEngineHarness engine, Action<SlaSetup> change)
    {
        var setup = new SlaSetup();
        change(setup);
        await engine.Setups.CreateAsync(setup);
    }

    private static List<SlaEscalationLevel> Levels(params (int Trigger, string Notify, string Channel)[] levels) =>
        levels.Select((l, i) => new SlaEscalationLevel { Level = i + 1, Trigger = l.Trigger, Notify = l.Notify, Channel = l.Channel, Action = $"Do step {i + 1}" }).ToList();

    private static async Task<List<SlaEscalationMessage>> ToldAsync(SlaEngineHarness engine) =>
        (await engine.OutboxAsync(SlaEscalationHandler.MessageType)).Select(m => m.PayloadAs<SlaEscalationMessage>()).OrderBy(m => m.Level).ToList();

    [Fact]
    public async Task The_tabs_show_defaults_until_saved_and_keep_what_is_saved()
    {
        var engine = await CreateAsync(mongo);
        var calendars = new CalendarSettingsRepository(engine.Database);
        async Task<JsonElement> View() => Json(await SlaSetupEndpoints.GetAsync(Http, engine.Setups, calendars, engine.Settings, Admin, Admin, default));

        var fresh = await View();
        Assert.False(fresh.GetProperty("targetsSaved").GetBoolean());
        Assert.Equal(SlaPriorityLevels.All, fresh.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("priority").GetString()));
        Assert.Equal((0, 7, false), (fresh.GetProperty("escalation").GetArrayLength(), fresh.GetProperty("week").GetArrayLength(), fresh.GetProperty("pauseOutsideHours").GetBoolean()));

        Task<IResult> Targets(SlaPriorityTarget row, IssueActor? actor = null) => SlaSetupEndpoints.SaveTargetsAsync(new SaveSlaTargetsRequest([row]), Http, engine.Setups,
            engine.Settings, actor ?? Admin, actor ?? Admin, Log, default);
        SlaPriorityTarget Row(int response, int resolution, int atRisk = 70) =>
            new() { Priority = "high", ResponseMinutes = response, ResolutionMinutes = resolution, AtRiskPercent = atRisk, PauseOnHold = false };
        Assert.Equal(403, Status(await Targets(Row(10, 60), Viewer)));
        Json(await Targets(Row(60, 10)), 400);
        Json(await Targets(Row(10, 60, 5)), 400);
        Json(await Targets(Row(10, 60)));

        Task<IResult> Level(int trigger, string? notify = "Team Lead", string? channel = "Email") => SlaSetupEndpoints.AddLevelAsync(
            new AddSlaEscalationLevelRequest(trigger, notify, channel, "Look at it"), Http, engine.Setups, engine.Settings, Admin, Admin, Log, default);
        Json(await Level(80));
        Json(await Level(80), 400);                  // must rise
        Json(await Level(100, channel: "Pigeon"), 400);
        Json(await Level(100));
        Json(await Level(150, "Head of Operations"));
        var removed = Json(await SlaSetupEndpoints.RemoveLevelAsync(2, Http, engine.Setups, engine.Settings, Admin, Admin, Log, default));
        Assert.Equal([(1, 80), (2, 150)], removed.GetProperty("escalation").EnumerateArray().Select(l => (l.GetProperty("level").GetInt32(), l.GetProperty("trigger").GetInt32())));
        Json(await SlaSetupEndpoints.RemoveLevelAsync(9, Http, engine.Setups, engine.Settings, Admin, Admin, Log, default), 404);

        Task<IResult> Hours(SlaWorkDay day, string? zone = "Asia/Kolkata") => SlaSetupEndpoints.SaveCalendarAsync(new SaveSlaCalendarRequest([day], true, zone), Http,
            engine.Setups, engine.Settings, Admin, Admin, Log, default);
        Json(await Hours(new SlaWorkDay { Day = "Monday", Working = true, Start = "18:00", End = "09:00" }), 400);
        Json(await Hours(new SlaWorkDay { Day = "Monday", Working = false, Start = "09:00", End = "18:00" }), 400);  // no open day at all
        Json(await Hours(new SlaWorkDay { Day = "Monday", Working = true, Start = "09:00", End = "18:00" }, "Mars/Base"), 400);
        Json(await Hours(new SlaWorkDay { Day = "Monday", Working = true, Start = "09:00", End = "18:00" }));

        Task<IResult> Holiday(string date) => SlaSetupEndpoints.AddHolidayAsync(new AddSlaHolidayRequest(date, "Founders Day"), Http, engine.Setups, engine.Settings, Admin,
            Admin, Log, default);
        Json(await Holiday("2027-02-30"), 400);
        Json(await Holiday("2027-03-01"));
        Json(await Holiday("2027-03-01"), 400);
        Json(await Holiday("2027-01-26"));
        Json(await SlaSetupEndpoints.RemoveHolidayAsync("2027-03-01", Http, engine.Setups, engine.Settings, Admin, Admin, Log, default));

        var saved = await View();
        Assert.True(saved.GetProperty("targetsSaved").GetBoolean());
        var high = saved.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("priority").GetString() == "High");
        Assert.Equal((10, 60, 70, false), (high.GetProperty("responseMinutes").GetInt32(), high.GetProperty("resolutionMinutes").GetInt32(),
            high.GetProperty("atRiskPercent").GetInt32(), high.GetProperty("pauseOnHold").GetBoolean()));
        Assert.Equal((true, "Asia/Kolkata"), (saved.GetProperty("pauseOutsideHours").GetBoolean(), saved.GetProperty("timeZone").GetString()));
        Assert.Equal("2027-01-26", Assert.Single(saved.GetProperty("holidays").EnumerateArray()).GetProperty("date").GetString());
    }

    [Fact]
    public async Task Saved_priority_targets_time_records_no_sla_covers()
    {
        var engine = await CreateAsync(mongo);
        Assert.False((await engine.StartAsync("1", "High")).Tracked);

        await SetupAsync(engine, s => s.Targets = [new SlaPriorityTarget { Priority = "High", ResponseMinutes = 20, ResolutionMinutes = 100, AtRiskPercent = 50 }]);
        var high = (await engine.StartAsync("1", "high")).Tracker!;
        Assert.Equal((SlaTrackerService.DefaultCode, "High"), (high.DefinitionCode, high.PriorityLevel));
        Assert.Equal([20, 100], high.Timers.Select(t => t.TargetMinutes));
        Assert.Equal(T0.AddMinutes(10), high.Timers[0].AtRiskAt);
        Assert.False((await engine.StartAsync("2", "Low")).Tracked);                 // no targets saved for Low

        await engine.WorkOrderSlasAsync();
        var own = (await engine.StartAsync("3", "High")).Tracker!;
        Assert.Equal("SLA-002", own.DefinitionCode);                                 // an SLA goes before the defaults
        Assert.Equal(50, own.Timers[0].AtRiskPercent);                               // …which say when it is at risk
    }

    [Fact]
    public async Task A_priority_that_does_not_pause_on_hold_keeps_its_clock_running()
    {
        var engine = await CreateAsync(mongo);
        await SetupAsync(engine, s => s.Targets = [new SlaPriorityTarget { Priority = "High", ResponseMinutes = 60, ResolutionMinutes = 100, AtRiskPercent = 80, PauseOnHold = false }]);
        var tracker = (await engine.StartAsync("1", "High")).Tracker!;

        engine.Clock.Now = T0.AddMinutes(10);
        tracker = await engine.ActAsync(tracker, "pause", reason: "Parts");
        Assert.Equal(SlaTrackerStatus.Running, tracker.Status);
        engine.Clock.Now = T0.AddMinutes(30);
        tracker = await engine.ActAsync(tracker, "resume");

        Assert.Equal(T0.AddMinutes(60), tracker.Timers[0].DueAt);
        Assert.Contains(tracker.History, h => h.Action == SlaTrackerActions.OnHold && h.Remarks!.Contains("Parts"));
        Assert.Contains(tracker.History, h => h.Action == SlaTrackerActions.OffHold);
    }

    [Fact]
    public async Task Sla_hours_count_only_when_switched_on_and_not_on_holidays()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync();
        await SetupAsync(engine, s =>
        {
            s.Week = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" }
                .Select(d => new SlaWorkDay { Day = d, Working = true, Start = "08:00", End = "12:00" }).ToList();
            s.Holidays = [new SlaHoliday { Date = "2026-12-02", Name = "Day off" }];
            s.TimeZone = "UTC";
        });
        Assert.Equal(T0.AddMinutes(480), (await engine.StartAsync("1")).Tracker!.Timers[1].DueAt);

        var setup = (await engine.Setups.GetForAsync(null))!;
        setup.PauseOutsideHours = true;
        await engine.Setups.UpdateAsync(setup.Id, setup);
        var tracker = (await engine.StartAsync("2")).Tracker!;
        Assert.Equal(SlaSetup.CalendarCode, tracker.CalendarCode);
        Assert.Equal(new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc), tracker.Timers[1].DueAt);  // 4 h on Tuesday, none on the holiday, 4 h on Thursday
    }

    [Fact]
    public async Task Alerts_climb_the_escalation_matrix_as_time_goes_by()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);                          // response 60 min, at risk at 80%
        await SetupAsync(engine, s => s.Escalation = Levels((80, SlaEscalationLevel.Assignees, "Email"), (100, "Team Lead", "Email + In-app"), (150, "Head of Operations", "SMS")));
        var tracker = (await engine.StartAsync("1")).Tracker!;

        await engine.ScanAtAsync(T0.AddMinutes(50));                                 // at risk: level 1, though the SLA itself gives no warning
        var warning = Assert.Single(await engine.AlertsAsync(tracker.Id));
        Assert.Equal((SlaBreachKinds.AtRisk, 1), (warning.Kind, warning.EscalationLevel));
        Assert.Null(warning.NextEscalationAt);                                       // level 2 comes with the breach
        Assert.Equal(["dan.tech"], Assert.Single(await ToldAsync(engine)).Users);
        Assert.Empty(await engine.InAppAsync());

        await engine.ScanAtAsync(T0.AddMinutes(60));
        var breach = (await engine.AlertsAsync(tracker.Id)).Single(a => a.Kind == SlaBreachKinds.Breached);
        Assert.Equal((2, T0.AddMinutes(90)), (breach.EscalationLevel, breach.NextEscalationAt));
        Assert.Contains("role:team lead", breach.RecipientKeys);                     // they may act on it

        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(80))).Escalated);
        Assert.Equal(1, (await engine.ScanAtAsync(T0.AddMinutes(91))).Escalated);
        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(200))).Escalated);
        breach = (await engine.Breaches.GetByIdAsync(breach.Id))!;
        Assert.Equal(3, breach.EscalationLevel);
        Assert.Null(breach.NextEscalationAt);
        Assert.Equal([1, 2, 3], (await ToldAsync(engine)).Select(m => m.Level));
        Assert.Equal(["Sms"], SlaEscalationHandler.ChannelsOf((await ToldAsync(engine))[2].Channel));

        var top = await Assert.ThrowsAsync<PlatformException>(() => engine.BreachService.EscalateAsync(breach.Id, AdminPerson, true, null, default));
        Assert.Equal(409, top.StatusCode);
    }

    [Fact]
    public async Task A_paused_clock_and_a_resolved_alert_are_not_escalated()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        await SetupAsync(engine, s => s.Escalation = Levels((100, "Team Lead", "Email"), (150, "Service Manager", "Email"), (200, "Head of Operations", "Email")));
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(60));

        engine.Clock.Now = T0.AddMinutes(70);
        await engine.ActAsync(tracker, "pause", reason: "Parts");
        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(100))).Escalated);
        engine.Clock.Now = T0.AddMinutes(170);
        await engine.ActAsync(tracker, "resume");
        var held = (await engine.AlertsAsync(tracker.Id)).Single();
        Assert.Equal(1, held.EscalationLevel);
        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(185))).Escalated);    // only 85 of the 90 minutes have counted
        Assert.Equal(1, (await engine.ScanAtAsync(T0.AddMinutes(192))).Escalated);

        await engine.BreachService.UpdateAsync(held.Id, new SlaBreachUpdate("Resolved", null, null, null, "Done"), AdminPerson, true, null, default);
        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(400))).Escalated);
        Assert.Equal(2, (await ToldAsync(engine)).Count);
    }

    [Fact]
    public async Task Records_and_alerts_are_escalated_by_hand()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;
        var none = await Assert.ThrowsAsync<PlatformException>(() => engine.Service.EscalateAsync(tracker.Id, AdminPerson, null, default));
        Assert.Equal(409, none.StatusCode);                                          // no matrix yet

        await SetupAsync(engine, s => s.Escalation = Levels((100, "Team Lead", "Email"), (200, "Service Manager", "Email")));
        Assert.Equal(1, (await engine.Service.EscalateAsync(tracker.Id, AdminPerson, null, default)).Level.Level);  // still in time: on the clock
        Assert.Equal(1, (await engine.ReloadAsync(tracker)).EscalationLevel);

        await engine.ScanAtAsync(T0.AddMinutes(61));                                 // now it has an alert, at level 1
        Assert.Equal(2, (await engine.Service.EscalateAsync(tracker.Id, AdminPerson, null, default)).Level.Level);
        var breach = Assert.Single(await engine.AlertsAsync(tracker.Id));
        Assert.Equal(2, breach.EscalationLevel);
        Assert.Contains(breach.History, h => h.Action == SlaBreachActions.Escalated && h.By == "admin");
        await Assert.ThrowsAsync<PlatformException>(() => engine.BreachService.EscalateAsync(breach.Id, Person("stranger"), false, null, default));

        var rows = Json(await SlaMonitoringEndpoints.SearchAsync(null, null, null, null, null, null, true, null, null, null, Http, engine.Trackers, engine.Breaches,
            new SlaTimeSource(new CalendarService(engine.Calendars, new HolidayListRepository(engine.Database)), engine.Setups), new PlatformUsers(engine.Database), Admin, Admin, default));
        Assert.All(rows.EnumerateArray(), r => Assert.Equal(2, r.GetProperty("escalationLevel").GetInt32()));
    }

    [Fact]
    public async Task An_alert_is_acknowledged_then_in_progress_and_never_goes_back()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync();
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(50));
        var alert = Assert.Single(await engine.AlertsAsync(tracker.Id));
        Assert.Equal(SlaBreachBoardStatus.AtRisk, SlaBreachBoardStatus.Of(alert));

        Task<SlaBreach> Set(string status) => engine.BreachService.UpdateAsync(alert.Id, new SlaBreachUpdate(status, null, null, null, null), AdminPerson, true, null, default);
        Assert.Equal("Acknowledged", SlaBreachBoardStatus.Of(await Set("Acknowledged")));
        async Task<int> Shown(string status) => (await engine.Breaches.SearchAsync(new SlaBreachQuery(null, BoardStatus: status))).Count;
        Assert.Equal((1, 0, 0), (await Shown("Acknowledged"), await Shown("At Risk"), await Shown("In Progress")));
        Assert.Equal(SlaBreachStatus.InProgress, (await Set("In Progress")).Status);
        Assert.Equal((0, 1), (await Shown("Acknowledged"), await Shown("In Progress")));
        foreach (var back in new[] { "Acknowledged", "Open", "At Risk" }) await Assert.ThrowsAsync<PlatformException>(() => Set(back));
    }

    [Fact]
    public async Task Applicability_is_saved_for_all_slas_or_none()
    {
        var engine = await CreateAsync(mongo);
        var first = await engine.Definitions.CreateAsync(new SlaPolicy { Code = "A", Name = "A", RecordType = "Incident", ApplicableTo = ["Incident"], ClientId = "c1" });
        var second = await engine.Definitions.CreateAsync(new SlaPolicy { Code = "B", Name = "B", RecordType = "Incident", ApplicableTo = ["Incident"], ClientId = "c1" });
        Task<IResult> Save(List<string> a, List<string> b) => SlaDefinitionEndpoints.SaveApplicabilityAsync(
            new SaveSlaApplicabilityRequest([new SlaApplicability(first.Id, a), new SlaApplicability(second.Id, b)]), Http, engine.Definitions, engine.Settings, Admin, Admin, Log, default);

        Json(await Save(["Defect"], []), 400);
        Assert.Equal(["Incident"], (await engine.Definitions.GetByIdAsync(first.Id))!.ApplicableTo);
        Json(await Save(["defect"], ["Incident", "Defect"]));
        var changed = (await engine.Definitions.GetByIdAsync(first.Id))!;
        Assert.Equal(changed.RecordType, Assert.Single(changed.ApplicableTo));
        Assert.Equal("Defect", changed.RecordType);
        Assert.Equal("Incident", (await engine.Definitions.GetByIdAsync(second.Id))!.RecordType);

        var draft = Json(await SlaDefinitionEndpoints.BulkAsync(new SlaDefinitionBulkRequest([first.Id], "Draft"), Http, engine.Definitions, engine.Trackers, Admin, Admin, Log, default));
        Assert.Equal(0, draft.GetProperty("skipped").GetArrayLength());
        Assert.Equal(SlaPolicyStatus.Draft, (await engine.Definitions.GetByIdAsync(first.Id))!.Status);
    }

    [Fact]
    public void The_trend_has_a_point_for_every_step_so_far()
    {
        SlaTracker At(double hours, bool late = false) => new()
        {
            StartedAt = T0.Date.AddHours(hours), Status = SlaTrackerStatus.Completed,
            Timers = [new SlaTimer { Outcome = late ? SlaOutcomes.Breached : SlaOutcomes.Met, State = late ? SlaStates.Breached : SlaStates.OnTrack }]
        };
        var today = SlaStatistics.Trend([At(1), At(2, late: true), At(9)], new SlaPeriod(T0.Date, T0.Date.AddDays(1)), T0.Date.AddHours(10));
        Assert.Equal([(2, 1, (double?)50.0), (0, 0, null), (1, 0, 100.0)], today.Select(p => (p.Total, p.Breached, p.CompliancePercent)));
        Assert.Equal(30, SlaStatistics.Trend([], new SlaPeriod(T0.Date, T0.Date.AddDays(30)), T0.AddYears(1)).Count);
        Assert.Equal(13, SlaStatistics.Trend([], new SlaPeriod(T0.Date, T0.Date.AddDays(90)), T0.AddYears(1)).Count);
    }

    [Fact]
    public async Task Reports_cover_several_services_and_come_as_pdf()
    {
        var engine = await CreateAsync(mongo);
        foreach (var service in new[] { "Incident Management", "Maintenance", "Procurement" })
        {
            await engine.Definitions.CreateAsync(new SlaPolicy
            {
                Code = service, Name = service, SourceModule = service, RecordType = "WorkOrder", BusinessService = service, Status = SlaPolicyStatus.Active,
                Targets = [new SlaTargetDefinition { Key = "response", Name = "Response", TargetMinutes = 60 }]
            });
            await engine.Service.StartAsync(new StartSlaCommand(service, "WorkOrder", "1", service, null, null, null, null, null, null, null, null), Module, "c1", null, default);
        }

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var users = new PlatformUsers(engine.Database);
        var runs = new SlaReportRunRepository(engine.Database);
        var builder = new SlaReportBuilder(engine.Trackers, engine.Breaches, users, engine.Settings);
        var period = new SlaPeriod(T0.Date, T0.Date.AddDays(1));
        var table = await builder.BuildAsync(SlaStandardReports.CustomKind, period, "c1", null, null, null, T0, default, ["maintenance", "Procurement"]);
        var text = JsonSerializer.Serialize(table.Rows);
        Assert.Contains("Maintenance", text);
        Assert.DoesNotContain("Incident Management", text);

        var run = Json(await SlaReportEndpoints.GenerateAsync(new GenerateSlaReportRequest("custom", T0.Date, T0.Date, "pdf", null, null, null, "Ops – août",
            ["Maintenance", "Procurement"]), Http, builder, runs, users, Admin, Admin, Log, default), 201);
        Assert.EndsWith(".pdf", run.GetProperty("fileName").GetString());
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(SlaReportBuilder.Write(table, SlaReportFormats.Pdf, "1 Dec 2026"), 0, 4));
    }

    private static int Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;

    private static JsonElement Json(IResult result, int status = 200)
    {
        var value = (result as IValueHttpResult)?.Value;
        Assert.True(Status(result) == status, $"Expected {status}, got {Status(result)}: {JsonSerializer.Serialize(value)}");
        return JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
