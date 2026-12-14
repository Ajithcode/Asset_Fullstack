using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.NotificationEngine;
using static A360.SharedPlatform.Tests.SlaEngine.SlaEngineHarness;

namespace A360.SharedPlatform.Tests.SlaEngine;

/// <summary>SLA Definition: conditions and the clock arithmetic, without a database.</summary>
public sealed class SlaDefinitionRuleTests
{
    private static readonly Dictionary<string, string> Data = new(StringComparer.OrdinalIgnoreCase)
    {
        ["priority"] = "High", ["site"] = "North Yard", ["hours"] = "12", ["reportedOn"] = "2026-12-01"
    };

    [Theory]
    [InlineData("priority", SlaConditionOperators.Equals, "high", true)]
    [InlineData("priority", SlaConditionOperators.In, "Critical, High", true)]
    [InlineData("priority", SlaConditionOperators.NotEquals, "High", false)]
    [InlineData("site", SlaConditionOperators.Contains, "yard", true)]
    [InlineData("hours", SlaConditionOperators.GreaterThan, "9", true)]      // as numbers, not text
    [InlineData("reportedOn", SlaConditionOperators.LessThan, "2026-12-10", true)]
    [InlineData("customer", SlaConditionOperators.NotExists, null, true)]
    [InlineData("customer", SlaConditionOperators.NotEquals, "x", true)]
    [InlineData("customer", SlaConditionOperators.Equals, "x", false)]
    public void Conditions(string field, string op, string? value, bool holds) =>
        Assert.Equal(holds, SlaConditionMatcher.Holds(new SlaCondition { Field = field, Operator = op, Value = value }, Data));

    [Fact]
    public void A_pause_moves_due_times_later_and_a_late_meet_stays_a_breach()
    {
        var tracker = new SlaTracker { Status = SlaTrackerStatus.Running, StartedAt = T0 };
        tracker.Timers.Add(SlaClock.NewTimer(new SlaTargetDefinition { Key = "response", Name = "Response", TargetMinutes = 60 }, T0, 80, SlaTime.AllHours));
        var timer = tracker.Timers[0];
        Assert.Equal(T0.AddMinutes(48), timer.AtRiskAt);

        SlaClock.Pause(tracker, T0.AddMinutes(10), "Waiting for customer");
        Assert.Empty(SlaClock.Evaluate(tracker, T0.AddHours(5)));     // paused: nothing happens
        Assert.Null(tracker.NextCheckAt);
        SlaClock.Resume(tracker, T0.AddMinutes(40), SlaTime.AllHours);
        Assert.Equal(T0.AddMinutes(90), timer.DueAt);
        Assert.Equal(T0.AddMinutes(78), timer.AtRiskAt);
        Assert.Equal(T0.AddMinutes(78), tracker.NextCheckAt);

        var changes = SlaClock.Evaluate(tracker, T0.AddMinutes(100));  // straight past At Risk to Breached: one change
        Assert.Equal(SlaStates.Breached, Assert.Single(changes).State);
        Assert.Equal(T0.AddMinutes(90), timer.BreachedAt);

        SlaClock.Meet(tracker, timer, T0.AddMinutes(110), SlaTime.AllHours);
        Assert.Equal(SlaOutcomes.Breached, timer.Outcome);
        Assert.Equal(80, timer.ElapsedMinutes);                         // 110 minutes less 30 paused
        Assert.Equal(SlaStates.Breached, tracker.State);
    }
}

[Collection(MongoCollection.Name)]
public sealed class SlaMonitoringTests(MongoFixture mongo)
{
    [Fact]
    public async Task A_record_gets_the_best_matching_sla_and_starting_twice_returns_the_running_clock()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync();

        var normal = await engine.StartAsync("1");
        var urgent = await engine.StartAsync("2", priority: "Critical");
        var again = await engine.StartAsync("1");
        var none = await engine.Service.StartAsync(new StartSlaCommand("Maintenance", "Inspection", "9", null, null, null, null, null, null, null, null, null),
            Module, null, null, default);

        Assert.Equal("SLA-001", normal.Tracker!.DefinitionCode);
        Assert.Equal(["response", "resolution"], normal.Tracker.Timers.Select(t => t.Key));
        Assert.Equal(T0.AddMinutes(60), normal.Tracker.Timers[0].DueAt);
        Assert.Equal("SLA-002", urgent.Tracker!.DefinitionCode);
        Assert.Equal(T0.AddMinutes(15), urgent.Tracker.Timers[0].DueAt);
        Assert.True(again.AlreadyRunning);
        Assert.Equal(normal.Tracker.Id, again.Tracker!.Id);
        Assert.False(none.Tracked);
        Assert.StartsWith("SLT-", normal.Tracker.Number);
    }

    [Fact]
    public async Task The_monitor_warns_at_risk_then_raises_a_breach_once_and_tells_people()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync();
        var tracker = (await engine.StartAsync("1")).Tracker!;

        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddMinutes(30))).Due);
        var atRisk = await engine.ScanAtAsync(T0.AddMinutes(50));
        var breached = await engine.ScanAtAsync(T0.AddMinutes(61));
        var quiet = await engine.ScanAtAsync(T0.AddMinutes(62));

        Assert.Equal((1, 0), (atRisk.AtRisk, atRisk.Breached));
        Assert.Equal((0, 1), (breached.AtRisk, breached.Breached));
        Assert.Equal(0, quiet.Changed);

        var alerts = await engine.AlertsAsync(tracker.Id);
        Assert.Equal(2, alerts.Count);
        var breach = alerts.Single(a => a.Kind == SlaBreachKinds.Breached);
        Assert.Equal(("response", "High", SlaBreachStatus.Open), (breach.TargetKey, breach.Severity, breach.Status));
        Assert.Equal(["user:sue.super", "user:dan.tech", "role:supervisor"], breach.RecipientKeys);

        var reloaded = await engine.ReloadAsync(tracker);
        Assert.Equal(SlaStates.Breached, reloaded.State);
        Assert.Equal(T0.AddMinutes(360), reloaded.NextCheckAt);         // resolution's At Risk time is next

        var inApp = await engine.InAppAsync();
        Assert.Equal([NotificationEventTypes.SlaAtRisk, NotificationEventTypes.SlaBreached], inApp.Select(e => e.EventType).Order());
        Assert.Contains("SLA breached: Response — WO-1", inApp.Single(e => e.EventType == NotificationEventTypes.SlaBreached).Title);
        Assert.Equal(2, (await engine.OutboxAsync(SlaNotificationEngineHandler.MessageType)).Count);
    }

    [Fact]
    public async Task A_paused_clock_is_not_breached_and_resuming_moves_the_due_time()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;

        engine.Clock.Now = T0.AddMinutes(20);
        tracker = await engine.ActAsync(tracker, "pause", reason: "Waiting for parts");
        Assert.Equal(0, (await engine.ScanAtAsync(T0.AddHours(3))).Due);
        tracker = await engine.ActAsync(tracker, "resume");

        Assert.Equal(SlaTrackerStatus.Running, tracker.Status);
        Assert.Equal(T0.AddMinutes(60 + 160), tracker.Timers[0].DueAt);
        Assert.Equal(160, tracker.Timers[0].PausedMinutes);
        Assert.Empty(await engine.AlertsAsync(tracker.Id));
        Assert.Contains(tracker.History, h => h.Action == SlaTrackerActions.Resumed && h.Remarks!.Contains("Waiting for parts"));
    }

    [Fact]
    public async Task Meeting_targets_resolves_their_alerts_and_completes_the_clock()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(75));

        tracker = await engine.ActAsync(await engine.ReloadAsync(tracker), "meet", "response");
        var responseAlert = Assert.Single(await engine.AlertsAsync(tracker.Id));
        Assert.Equal(SlaBreachStatus.Resolved, responseAlert.Status);
        Assert.Contains("15 min late", responseAlert.Resolution);
        Assert.Equal(SlaOutcomes.Breached, tracker.Timers[0].Outcome);
        Assert.True(tracker.IsOpen);

        engine.Clock.Now = T0.AddHours(4);
        tracker = await engine.ActAsync(tracker, "meet", "resolution");
        Assert.Equal((SlaTrackerStatus.Completed, false), (tracker.Status, tracker.IsOpen));
        Assert.Equal(SlaOutcomes.Met, tracker.Timers[1].Outcome);
        Assert.Equal(240, tracker.Timers[1].ElapsedMinutes);

        var again = await Assert.ThrowsAsync<PlatformException>(() => engine.ActAsync(tracker, "pause"));
        Assert.Equal(409, again.StatusCode);
        Assert.False((await engine.StartAsync("1")).AlreadyRunning);    // a closed clock doesn't block a new one
    }

    [Fact]
    public async Task A_target_reported_met_in_time_counts_as_met_even_after_the_monitor_called_it_breached()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(70));

        tracker = await engine.ActAsync(await engine.ReloadAsync(tracker), "meet", "response", at: T0.AddMinutes(55));

        Assert.Equal(SlaOutcomes.Met, tracker.Timers[0].Outcome);
        Assert.Null(tracker.Timers[0].BreachedAt);
        Assert.Contains("in time", Assert.Single(await engine.AlertsAsync(tracker.Id)).Resolution);
        await Assert.ThrowsAsync<PlatformException>(() => engine.ActAsync(tracker, "meet", "resolution", at: T0.AddHours(5)));  // future
    }

    [Fact]
    public async Task Cancelling_closes_the_clock_and_resolves_its_alerts()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync();
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(50));

        tracker = await engine.ActAsync(await engine.ReloadAsync(tracker), "cancel", reason: "Raised by mistake");

        Assert.Equal(SlaTrackerStatus.Cancelled, tracker.Status);
        Assert.All(tracker.Timers, t => Assert.Equal(SlaOutcomes.Cancelled, t.Outcome));
        Assert.All(await engine.AlertsAsync(tracker.Id), a => Assert.Equal(SlaBreachStatus.Resolved, a.Status));
    }

    [Fact]
    public async Task A_clock_started_in_the_past_is_breached_at_once()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        engine.Clock.Now = T0.AddHours(2);

        var tracker = (await engine.StartAsync("1", startedAt: T0)).Tracker!;

        Assert.Equal(SlaStates.Breached, tracker.Timers[0].State);
        Assert.Equal(SlaStates.OnTrack, tracker.Timers[1].State);
        Assert.Equal("response", Assert.Single(await engine.AlertsAsync(tracker.Id)).TargetKey);
    }
}

[Collection(MongoCollection.Name)]
public sealed class SlaBreachAlertTests(MongoFixture mongo)
{
    [Fact]
    public async Task Only_people_told_may_acknowledge_and_an_excluded_breach_counts_as_met()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(61));
        var breach = Assert.Single(await engine.AlertsAsync(tracker.Id));

        var stranger = await Assert.ThrowsAsync<PlatformException>(() => engine.BreachService.AcknowledgeAsync(breach.Id, null, Person("eve"), false, null, default));
        Assert.Equal(403, stranger.StatusCode);
        var acknowledged = await engine.BreachService.AcknowledgeAsync(breach.Id, "On it", Person("sam", "Supervisor"), false, null, default);
        Assert.Equal((SlaBreachStatus.Acknowledged, "sam"), (acknowledged.Status, acknowledged.AcknowledgedBy));

        var excluded = await engine.BreachService.ExcludeAsync(breach.Id, "Customer kept the site closed", Person("bea"), null, default);
        Assert.True(excluded.Excluded);
        Assert.True((await engine.ReloadAsync(tracker)).Timers[0].Excluded);

        var report = await engine.Reports.ComplianceAsync(new SlaReportQuery(null, T0.Date, T0.Date.AddDays(1), SlaReportGroups.Target));
        var response = report.Single(r => r.Group == "response");
        Assert.Equal((1, 1, 0, 1, 100.0), (response.Total, response.Met, response.Breached, response.Excluded, response.CompliancePercent));

        await engine.BreachService.ReinstateAsync(breach.Id, null, Person("bea"), null, default);
        report = await engine.Reports.ComplianceAsync(new SlaReportQuery(null, T0.Date, T0.Date.AddDays(1), SlaReportGroups.Target));
        Assert.Equal(0.0, report.Single(r => r.Group == "response").CompliancePercent);
    }

    [Fact]
    public async Task An_alert_becomes_a_notification_engine_event_its_rules_accept()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);
        var tracker = (await engine.StartAsync("1")).Tracker!;
        await engine.ScanAtAsync(T0.AddMinutes(61));
        var breach = Assert.Single(await engine.AlertsAsync(tracker.Id));

        var command = SlaNotificationEngineHandler.Command(breach, await engine.ReloadAsync(tracker), engine.Settings);
        var notifications = await NotificationEngineHarness.CreateAsync(mongo);
        await notifications.RuleAsync("SLA breaches by email", r =>
        {
            r.EventTypes = [NotificationEventTypes.SlaBreached];
            r.Channels = [NotificationChannelNames.Email];
            r.Recipients.IncludeEventRecipients = true;
        });
        var published = await notifications.Processor.PublishAsync(command, default);
        var duplicate = await notifications.Processor.PublishAsync(command, default);

        Assert.Equal(("sla-engine.sla-breached", "High", "WO-1"), (published.Record.EventType, published.Record.Severity, published.Record.Reference));
        Assert.Equal("North Yard", published.Record.Data["site"]);
        Assert.Equal("response", published.Record.Data["targetKey"]);
        Assert.True(duplicate.Duplicate);
        Assert.Single(published.Record.Matches);
    }
}

[Collection(MongoCollection.Name)]
public sealed class SlaReportingTests(MongoFixture mongo)
{
    [Fact]
    public async Task Compliance_is_grouped_by_sla_and_day_and_breach_figures_count_alerts()
    {
        var engine = await CreateAsync(mongo);
        await engine.WorkOrderSlasAsync(warnAtRisk: false);

        var onTime = (await engine.StartAsync("1")).Tracker!;
        var late = (await engine.StartAsync("2")).Tracker!;
        var urgent = (await engine.StartAsync("3", priority: "High")).Tracker!;
        engine.Clock.Now = T0.AddMinutes(30);
        await engine.ActAsync(onTime, "complete");
        await engine.ScanAtAsync(T0.AddMinutes(90));                   // 2's response and 3's response breached
        await engine.ActAsync(await engine.ReloadAsync(late), "meet", "response");
        engine.Clock.Now = T0.AddDays(1).AddHours(1);
        var nextDay = (await engine.StartAsync("4")).Tracker!;

        var query = new SlaReportQuery(null, T0.Date, T0.Date.AddDays(2), SlaReportGroups.Definition);
        var byDefinition = await engine.Reports.ComplianceAsync(query);
        var standard = byDefinition.Single(r => r.Group == "SLA-001");
        Assert.Equal("Work order standard", standard.Label);
        Assert.Equal((6, 2, 1, 3), (standard.Total, standard.Met, standard.Breached, standard.Pending));   // 1: 2 met; 2: 1 late + 1 pending; 4: 2 pending
        Assert.Equal(66.7, standard.CompliancePercent);
        var fast = byDefinition.Single(r => r.Group == "SLA-002");
        Assert.Equal((2, 0, 1, 1), (fast.Total, fast.Met, fast.Breached, fast.Pending));  // 3: response breached (still open), resolution pending

        var byDay = await engine.Reports.ComplianceAsync(query with { GroupBy = SlaReportGroups.Day });
        Assert.Equal(["2026-12-01", "2026-12-02"], byDay.Select(r => r.Group));
        Assert.Equal(2, byDay[1].Total);

        var overall = Assert.Single(await engine.Reports.ComplianceAsync(query with { GroupBy = SlaReportGroups.Overall }));
        Assert.Equal((8, 2, 2), (overall.Total, overall.Met, overall.Breached));

        var breaches = Assert.Single(await engine.Reports.BreachesAsync(query with { GroupBy = SlaReportGroups.Overall }));
        Assert.Equal((2, 0, 1), (breaches.Breaches, breaches.Warnings, breaches.Unresolved));  // 2's was resolved by meeting it

        var counts = await engine.Trackers.CountsAsync(null, null);
        Assert.Equal((3, 2, 1), (counts.Open, counts.OnTrack, counts.Breached));
        Assert.NotNull(nextDay);
    }
}

/// <summary>SLAs counted in a working calendar's hours (Calendar Engine).</summary>
public sealed class SlaWorkingHoursClockTests
{
    private static readonly DateTime Friday4pm = new(2026, 12, 4, 16, 0, 0, DateTimeKind.Utc);

    private static SlaTime OfficeHours() => SlaTime.Working(new CalendarSchedule(new WorkCalendar
    {
        Code = "CAL-001", Name = "Office", TimeZone = "UTC", Status = WorkCalendarStatus.Active,
        Week = CalendarText.Days.Select(d => new WorkingDay
        {
            Day = d, Shifts = d is "Saturday" or "Sunday" ? [] : [new WorkingShift { Start = "09:00", End = "17:00" }]
        }).ToList()
    }, []));

    [Fact]
    public void Due_times_pauses_and_elapsed_time_count_working_hours_only()
    {
        var time = OfficeHours();
        var tracker = new SlaTracker { Status = SlaTrackerStatus.Running, StartedAt = Friday4pm, CalendarCode = "CAL-001" };
        tracker.Timers.Add(SlaClock.NewTimer(new SlaTargetDefinition { Key = "fix", Name = "Fix", TargetMinutes = 120 }, Friday4pm, 50, time));
        var timer = tracker.Timers[0];
        Assert.Equal(Friday4pm.AddHours(1), timer.AtRiskAt);                    // 1 working hour: Friday 17:00
        Assert.Equal(new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc), timer.DueAt);   // 1 h Friday + 1 h Monday

        // Paused Friday 16:30, resumed Monday 09:30: 60 working minutes paused, 90 were left, so due Monday 11:00.
        SlaClock.Pause(tracker, Friday4pm.AddMinutes(30), "Waiting for customer");
        SlaClock.Resume(tracker, new DateTime(2026, 12, 7, 9, 30, 0, DateTimeKind.Utc), time);
        Assert.Equal(60, timer.PausedMinutes);
        Assert.Equal(new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc), timer.DueAt);
        Assert.Equal(30, SlaClock.RemainingMinutes(tracker, timer, new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc), time));

        SlaClock.Meet(tracker, timer, new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc), time);
        Assert.Equal((SlaOutcomes.Met, 90.0), (timer.Outcome, timer.ElapsedMinutes));   // 150 working minutes less 60 paused
    }

    [Fact]
    public void All_hours_time_matches_the_wall_clock()
    {
        Assert.Equal(Friday4pm.AddHours(2), SlaTime.AllHours.Add(Friday4pm, 120));
        Assert.Equal(-30, SlaTime.AllHours.Between(Friday4pm, Friday4pm.AddMinutes(-30)));
        Assert.Null(SlaTime.AllHours.CalendarCode);
    }
}

[Collection(MongoCollection.Name)]
public sealed class SlaWorkingHoursMonitoringTests(MongoFixture mongo)
{
    [Fact]
    public async Task An_sla_with_a_calendar_is_due_in_working_hours_and_its_alert_says_so()
    {
        var engine = await CreateAsync(mongo);
        await engine.Calendars.CreateAsync(new WorkCalendar
        {
            Code = "CAL-001", Name = "Office", TimeZone = "UTC", Status = WorkCalendarStatus.Active,
            Week = CalendarText.Days.Select(d => new WorkingDay
            {
                Day = d, Shifts = d is "Saturday" or "Sunday" ? [] : [new WorkingShift { Start = "09:00", End = "17:00" }]
            }).ToList()
        });
        var (standard, _) = await engine.WorkOrderSlasAsync(warnAtRisk: false);
        standard.CalendarCode = "CAL-001";
        await engine.Definitions.UpdateAsync(standard.Id, standard);

        engine.Clock.Now = new DateTime(2026, 12, 4, 16, 0, 0, DateTimeKind.Utc);   // Friday 16:00
        var tracker = (await engine.StartAsync("1")).Tracker!;

        Assert.Equal("CAL-001", tracker.CalendarCode);
        Assert.Equal(new DateTime(2026, 12, 4, 17, 0, 0, DateTimeKind.Utc), tracker.Timers[0].DueAt);    // response: the last working hour
        Assert.Equal(new DateTime(2026, 12, 7, 16, 0, 0, DateTimeKind.Utc), tracker.Timers[1].DueAt);    // resolution: 1 h + 7 h Monday
        Assert.Equal(new DateTime(2026, 12, 7, 14, 0, 0, DateTimeKind.Utc), tracker.Timers[1].AtRiskAt); // 75% = 6 working hours

        await engine.ScanAtAsync(new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc));                // Saturday
        var breach = Assert.Single(await engine.AlertsAsync(tracker.Id));
        Assert.Equal(("response", "CAL-001"), (breach.TargetKey, breach.CalendarCode));
        Assert.Contains("working time", SlaNotifier.MessageOf(breach));
        Assert.Equal(new DateTime(2026, 12, 7, 14, 0, 0, DateTimeKind.Utc), (await engine.ReloadAsync(tracker)).NextCheckAt);
    }

    [Fact]
    public async Task A_missing_calendar_falls_back_to_every_hour_and_says_so()
    {
        var engine = await CreateAsync(mongo);
        var (standard, _) = await engine.WorkOrderSlasAsync(warnAtRisk: false);
        standard.CalendarCode = "GONE";
        await engine.Definitions.UpdateAsync(standard.Id, standard);

        var tracker = (await engine.StartAsync("1")).Tracker!;

        Assert.Null(tracker.CalendarCode);
        Assert.Equal(T0.AddMinutes(60), tracker.Timers[0].DueAt);
        Assert.Contains("GONE no longer exists", tracker.History[0].Remarks);
    }
}
