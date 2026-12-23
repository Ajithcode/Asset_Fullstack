using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.SharedPlatform.Domain.CalendarEngine.WorkingCalendar;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;

namespace A360.SharedPlatform.Tests.NotificationEngine;

/// <summary>Batches, digests, quiet hours, limits, repeats, schedules and escalation settings (T0 is Tuesday 1 Dec 2026, 08:00 UTC).</summary>
[Collection(MongoCollection.Name)]
public sealed class NotificationDeliveryRulesTests(MongoFixture mongo)
{
    private static readonly DateTime T0 = NotificationEngineHarness.T0;
    private const string Email = NotificationChannelNames.Email, Sms = NotificationChannelNames.Sms, InApp = NotificationChannelNames.InApp;

    private static void To(NotificationRule rule, params string[] users) => rule.Recipients = new NotificationRecipients { Users = [.. users], IncludeEventRecipients = false };

    private static void MoveTo(NotificationEngineHarness engine, DateTime at) => engine.Clock.Now = at;

    [Fact]
    public async Task A_batched_rule_sends_one_email_per_person_at_the_next_quarter()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.RuleAsync("Batched", r => { To(r, "dan.driver"); r.Channels = [Email, Sms, InApp]; r.Execution.Mode = NotificationExecutionModes.Batched; });
        await engine.PublishAsync("e1");
        await engine.PublishAsync("e2");

        var held = await engine.LogAsync();
        Assert.Equal(6, held.Count);
        Assert.All(held, d => Assert.Equal((NotificationDeliveryStatus.Held, T0.AddMinutes(15)), (d.Status, d.HoldUntil)));
        Assert.Empty(await engine.InAppAsync());
        Assert.Equal(0, await engine.Sender.ReleaseDueAsync(default));

        engine.Clock.Now += TimeSpan.FromMinutes(15);
        Assert.Equal(4, await engine.Sender.ReleaseDueAsync(default));  // one email, one SMS, two in-app
        Assert.Equal(0, await engine.Sender.ReleaseDueAsync(default));
        await engine.DeliverQueuedAsync();

        var email = Assert.Single(engine.Email.Sent);
        Assert.Equal("Batched: 2 notifications", email.Subject);
        Assert.Equal(2, email.Body.Split("<h3>").Length - 1);
        Assert.Single(engine.Sms.Sent);
        Assert.Equal(2, (await engine.InAppAsync()).Count);
        Assert.All(await engine.AllDeliveriesAsync(), d => Assert.Equal(NotificationDeliveryStatus.Sent, d.Status));
        Assert.Equal(1, await engine.Deliveries.CountSmsAsync(null, T0.AddDays(-1)));
    }

    [Fact]
    public async Task A_failed_combined_email_fails_all_and_is_sent_again_once()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.RuleAsync("Digest", r => { To(r, "dan.driver"); r.Channels = [Email]; r.Execution.Mode = NotificationExecutionModes.Daily; r.RetryPolicy = new NotificationRetryPolicy(); });
        await engine.PublishAsync("e1");
        await engine.PublishAsync("e2");
        Assert.All(await engine.LogAsync(), d => Assert.Equal(T0.AddDays(1), d.HoldUntil));  // 08:00 is now: tomorrow's digest

        MoveTo(engine, T0.AddDays(1));
        await engine.Sender.ReleaseDueAsync(default);
        engine.Email.FailuresLeft = 1;
        await engine.DeliverQueuedAsync();
        Assert.All(await engine.LogAsync(), d => Assert.Equal(NotificationDeliveryStatus.Failed, d.Status));

        var lead = (await engine.LogAsync()).Single(d => d.CombinedInto is null);
        Assert.True(await engine.Deliveries.RequeueAsync(lead.Id));
        await engine.Sender.QueueAsync((await engine.Deliveries.GetByIdAsync(lead.Id))!, default);
        await engine.DeliverQueuedAsync();
        Assert.Single(engine.Email.Sent);
        Assert.All(await engine.LogAsync(), d => Assert.Equal(NotificationDeliveryStatus.Sent, d.Status));
    }

    [Fact]
    public async Task Quiet_hours_hold_in_app_notifications_except_critical_ones()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Setups.CreateAsync(new NotificationChannelSetup { QuietStart = "22:00", QuietEnd = "09:30", RetentionDays = 30 });
        await engine.RuleAsync("Quiet", r => { To(r, "dan.driver"); r.Channels = [Email, InApp]; });
        await engine.PublishAsync("calm");
        await engine.PublishAsync("fire", severity: "Critical");

        var log = await engine.LogAsync();
        var waiting = Assert.Single(log, d => d.Status == NotificationDeliveryStatus.Held);
        Assert.Equal(("calm", InApp, T0.AddMinutes(90)), (waiting.EventId, waiting.Channel, waiting.HoldUntil));
        Assert.Equal(T0.AddDays(30), Assert.Single(await engine.InAppAsync()).ExpiresAt);

        MoveTo(engine, T0.AddMinutes(90));
        await engine.Sender.ReleaseDueAsync(default);
        var sent = await engine.InAppAsync();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, e => Assert.Equal(("dan.driver", "/movement-custody/movements/42"), (Assert.Single(e.RecipientUsers), e.Link)));
    }

    [Fact]
    public async Task Switched_off_channels_and_the_sms_limit_skip_with_a_reason()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Setups.CreateAsync(new NotificationChannelSetup { EmailEnabled = false, InAppEnabled = false, SmsDailyLimit = 2, SmsSenderId = "A360" });
        await engine.RuleAsync("All", r => { To(r, "dan.driver", "bea.boss", "sue.super"); r.Channels = [Email, Sms, InApp]; });
        await engine.PublishAsync("e1");

        Assert.Empty(await engine.InAppAsync());
        var log = await engine.LogAsync();
        Assert.All(log.Where(d => d.Channel != Sms), d => Assert.Equal(NotificationDeliveryStatus.Skipped, d.Status));
        Assert.Contains("switched off", log.First(d => d.Channel == InApp).LastError);
        var overLimit = Assert.Single(log, d => d.Channel == Sms && d.Status == NotificationDeliveryStatus.Skipped);
        Assert.Contains("limit of 2", overLimit.LastError);
        Assert.Contains("limit of 2", await engine.Sender.BlockedAsync(overLimit, default));
        await engine.DeliverQueuedAsync();
        Assert.Equal(2, engine.Sms.Sent.Count);
        Assert.All(engine.Sms.Sent, d => Assert.Equal("A360", d.SenderAddress));

        MoveTo(engine, T0.AddDays(1));
        Assert.Null(await engine.Sender.BlockedAsync(overLimit, default));
    }

    [Fact]
    public async Task In_app_rows_follow_their_outbox_message_and_can_be_sent_again()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.RuleAsync("Tell", r => r.Recipients = new NotificationRecipients { Users = ["dan.driver"], Roles = ["Supervisor"], IncludeEventRecipients = false });
        await engine.PublishAsync("e1");
        Assert.Equal(["dan.driver", "Supervisor"], (await engine.LogAsync()).Select(d => d.To).Order());
        Assert.Equal(0, await engine.Sender.SyncInAppAsync(default));

        await engine.AnswerInAppAsync(OutboxStatus.Failed, "inbox down");
        await engine.Sender.SyncInAppAsync(default);
        var log = await engine.LogAsync();
        Assert.All(log, d => Assert.Equal((NotificationDeliveryStatus.Failed, "inbox down"), (d.Status, d.LastError)));

        var role = log.Single(d => d.RecipientType == "Role");
        Assert.True(await engine.Deliveries.RequeueAsync(role.Id));
        await engine.Sender.QueueAsync((await engine.Deliveries.GetByIdAsync(role.Id))!, default);
        await engine.AnswerInAppAsync(OutboxStatus.Done);
        await engine.Sender.SyncInAppAsync(default);
        Assert.Equal(NotificationDeliveryStatus.Sent, (await engine.Deliveries.GetByIdAsync(role.Id))!.Status);
        var messages = await engine.InAppAsync();
        Assert.Equal(2, messages.Count);
        Assert.Single(messages.Select(m => m.EventId).Distinct());  // the inbox tells nobody twice
        Assert.Equal((0, 1), (messages[1].RecipientUsers.Count, messages[1].RecipientRoles.Count));
    }

    [Fact]
    public async Task Repeats_for_the_same_record_are_suppressed_for_the_rules_time()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        var rule = await engine.RuleAsync("Throttled", r => { To(r, "dan.driver"); r.Channels = [Email]; r.ThrottleMinutes = 60; });
        await engine.PublishAsync("e1");
        engine.Clock.Now += TimeSpan.FromMinutes(59);
        var second = await engine.PublishAsync("e2");
        Assert.True(Assert.Single(second.Record.Matches).Suppressed);
        engine.Clock.Now += TimeSpan.FromMinutes(1);
        var third = await engine.PublishAsync("e3");
        Assert.False(Assert.Single(third.Record.Matches).Suppressed);
        Assert.Equal(2, (await engine.AllDeliveriesAsync()).Count);
        Assert.Equal(2, (await engine.Events.FiredByRuleAsync(null, T0.AddDays(-1)))[rule.Id]);
    }

    [Fact]
    public async Task A_schedule_runs_once_per_time_and_plans_the_next()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Schedules.CreateAsync(new NotificationSchedule
        {
            Number = "SCH-001", Name = "Morning check", Module = "Maintenance", Time = "09:00", Channels = [Email, InApp], Recipients = ["dan.driver", "Head of Maintenance"],
            Message = "Check the pumps", Status = NotificationScheduleStatus.Active, NextRunAt = T0.AddHours(1)
        });
        Assert.Equal(0, await engine.ScheduleService.RunDueAsync(default));
        MoveTo(engine, T0.AddHours(1).AddMinutes(1));
        await Task.WhenAll(engine.ScheduleService.RunDueAsync(default), engine.ScheduleService.RunDueAsync(default));

        var log = await engine.LogAsync();
        Assert.Equal(3, log.Count);
        Assert.All(log, d => Assert.Equal(NotificationDeliveryOrigins.Schedule, d.Origin));
        var schedule = Assert.Single(await engine.Schedules.SearchAsync(null));
        Assert.Equal((T0.AddDays(1).AddHours(1), 1L, "3 notification(s)"), (schedule.NextRunAt, schedule.RunCount, schedule.LastResult));
    }

    [Theory]
    [InlineData("Daily", null, null, "2026-12-01T18:00", "2026-12-02T18:00")]   // 23:30 in Kolkata: 18:00 there is over, tomorrow's is next
    [InlineData("Weekly", "Friday", null, "2026-12-01T18:00", "2026-12-04T18:00")]
    [InlineData("Monthly", null, 1, "2026-12-01T18:00", "2027-01-01T18:00")]
    public void The_next_run_is_in_the_clients_time_zone(string frequency, string? weekday, int? day, string nowUtc, string nextLocal)
    {
        var zone = CalendarText.Zone("Asia/Kolkata");
        var schedule = new NotificationSchedule { Number = "S", Frequency = frequency, DayOfWeek = weekday, DayOfMonth = day, Time = "18:00" };
        var next = NotificationScheduleService.NextRun(schedule, zone, DateTime.SpecifyKind(DateTime.Parse(nowUtc), DateTimeKind.Utc));
        Assert.Equal(DateTime.Parse(nextLocal), NotificationChannelRules.Local(next, zone));
    }

    private static EscalationPolicy Policy(EscalationSettings settings) => new()
    {
        Code = "ESC-1", Name = "Escalate", Status = EscalationPolicyStatus.Active, TriggeringEvent = "movement-custody.check-out-overdue", Settings = settings,
        Levels =
        [
            new EscalationLevel { Level = 1, AfterMinutes = 0, Users = ["dan.driver"], Channels = [Email] },
            new EscalationLevel { Level = 2, AfterMinutes = 60, Users = ["sue.super"], Channels = [Email] },
            new EscalationLevel { Level = 3, AfterMinutes = 120, Users = ["bea.boss"], Channels = [Email] }
        ]
    };

    private static async Task<NotificationAlert> OnlyAlertAsync(NotificationEngineHarness engine) =>
        Assert.Single(await engine.Alerts.SearchAsync(new NotificationAlertQuery(null)));

    [Fact]
    public async Task Until_resolution_an_acknowledged_alert_goes_on_and_copies_earlier_levels()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Policies.CreateAsync(Policy(new EscalationSettings { ResetOn = EscalationResets.Resolution, NotifyPrevious = true }));
        await engine.PublishAsync("e1");
        var alert = await OnlyAlertAsync(engine);
        Assert.Equal(1, alert.Level);
        await engine.AlertService.AcknowledgeAsync(alert.Id, null, NotificationEngineHarness.Person("dan.driver"), false, null, default);
        engine.Clock.Now += TimeSpan.FromMinutes(60);
        Assert.Equal(1, (await engine.AlertService.ScanAsync(default)).Escalations);
        Assert.Equal(3, (await engine.AllDeliveriesAsync()).Count);  // dan; then sue and dan

        Assert.True(Assert.Single(await engine.AlertService.ResolveForEventAsync("e1", "Returned", NotificationEngineHarness.Person("module"), null, default)).AutoResolved);
        engine.Clock.Now += TimeSpan.FromMinutes(60);
        Assert.Equal(0, (await engine.AlertService.ScanAsync(default)).Escalations);
    }

    [Fact]
    public async Task Acknowledging_stops_the_escalation_by_default_and_a_manual_reset_ignores_the_module()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Policies.CreateAsync(Policy(new EscalationSettings { ResetOn = EscalationResets.Manual }));
        await engine.PublishAsync("e1");
        Assert.Empty(await engine.AlertService.ResolveForEventAsync("e1", "Returned", NotificationEngineHarness.Person("module"), null, default));

        var other = await NotificationEngineHarness.CreateAsync(mongo);
        await other.Policies.CreateAsync(Policy(new EscalationSettings()));
        await other.PublishAsync("e1");
        var alert = await OnlyAlertAsync(other);
        Assert.Null((await other.AlertService.AcknowledgeAsync(alert.Id, null, NotificationEngineHarness.Person("dan.driver"), false, null, default)).NextEscalationAt);
    }

    [Fact]
    public async Task An_event_based_policy_moves_on_when_the_event_comes_again()
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Policies.CreateAsync(Policy(new EscalationSettings { Type = EscalationTypes.EventBased }));
        await engine.PublishAsync("e1");
        engine.Clock.Now += TimeSpan.FromDays(2);
        Assert.Equal(0, (await engine.AlertService.ScanAsync(default)).Escalations);
        await engine.PublishAsync("e2");
        var alert = await OnlyAlertAsync(engine);
        Assert.Equal((2, (DateTime?)null), (alert.Level, alert.NextEscalationAt));
        Assert.Contains(alert.History, h => h.Action == NotificationAlertActions.Again);
        await engine.PublishAsync("e3");
        await engine.PublishAsync("e4");
        Assert.Equal(3, (await OnlyAlertAsync(engine)).Level);
        Assert.Equal(3, (await engine.AllDeliveriesAsync()).Count);
    }

    private static WorkCalendar Office() => new()
    {
        Code = "OFFICE", Name = "Office", TimeZone = "UTC", IsDefault = true, Status = WorkCalendarStatus.Active,
        Week = new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }.Select((d, i) => new WorkingDay
        {
            Day = d, Shifts = i < 5 ? [new WorkingShift { Start = "08:00", End = "17:00" }] : []
        }).ToList()
    };

    [Theory]
    [InlineData(EscalationWorkHours.Business, true, "2026-12-07T08:30")]   // Friday 16:30 + 1 working hour: Monday 08:30
    [InlineData(EscalationWorkHours.Always, true, "2026-12-04T17:30")]
    [InlineData(EscalationWorkHours.Always, false, "2026-12-04T17:30")]
    public async Task Wait_times_count_the_policys_hours(string hours, bool skip, string due)
    {
        var engine = await NotificationEngineHarness.CreateAsync(mongo);
        await engine.Calendars.CreateAsync(Office());
        await engine.Policies.CreateAsync(Policy(new EscalationSettings { WorkHours = hours, SkipWeekends = skip }));
        MoveTo(engine, new DateTime(2026, 12, 4, 16, 30, 0, DateTimeKind.Utc));
        await engine.PublishAsync("e1");
        Assert.Equal(DateTime.Parse(due), (await OnlyAlertAsync(engine)).NextEscalationAt);
    }

    [Fact]
    public void Skipping_weekends_counts_whole_working_days()
    {
        var schedule = new CalendarSchedule(Office(), []);
        var friday = new DateTime(2026, 12, 4, 22, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc), EscalationClock.AddOnWorkingDays(schedule, friday, 180));
        Assert.Equal(new DateTime(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc), EscalationClock.AddOnWorkingDays(schedule, friday.AddDays(1), 60));
    }

    [Fact]
    public void Channel_settings_are_checked()
    {
        var setup = new NotificationChannelSetup();
        var bad = NotificationChannelSetupEndpoints.Apply(setup, new SaveNotificationChannelSetupRequest(
            true, "Name\nBcc: x@y.z", "not an address", true, "WAY-TOO-LONG-ID", 0, true, 0, "22:00", null));
        Assert.Equal(["QuietStart", "RetentionDays", "SenderAddress", "SenderName", "SmsDailyLimit", "SmsSenderId"], bad.Keys.Order());
        Assert.Null(setup.SenderName);
        Assert.Empty(NotificationChannelSetupEndpoints.Apply(setup, new SaveNotificationChannelSetupRequest(false, " Asset360 ", "no-reply@corp.example", null, "ASSET360", 5000, null, 90, "22:00", "06:00")));
        Assert.Equal((false, "Asset360", true, 5000, "06:00"), (setup.EmailEnabled, setup.SenderName, setup.SmsEnabled, setup.SmsDailyLimit, setup.QuietEnd));
    }

    [Fact]
    public void Screen_labels_are_understood_and_readable_placeholders_filled()
    {
        Assert.Equal(NotificationExecutionModes.Batched, NotificationExecutionLabels.Canonical("Batched (every 15 min)"));
        Assert.Equal(NotificationExecutionModes.Daily, NotificationExecutionLabels.Canonical("Daily digest (08:00)"));
        Assert.Equal([10], NotificationRetryPresets.Find("1 retry (10 min)")!.DelaysMinutes);
        Assert.Equal(5, NotificationWindows.Minutes("5 min sustained"));
        Assert.Equal(NotificationConditionOperators.Equals, NotificationConditionOperators.Canonical("is"));
        var values = NotificationPlaceholders.WithNames(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["reference"] = "WO-7", ["assetCode"] = "P-101", ["WO_No"] = "own" });
        Assert.Equal(("own", "P-101", "WO-7"), (values["WO_No"], values["Asset_Name"], values["Request_No"]));
        Assert.Equal(NotificationPlaceholders.All.Length, NotificationPlaceholders.All.Select(p => p.Token.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void An_event_queued_before_expiry_existed_is_still_read()
    {
        var saved = new NotificationEvent("k", "t", "m", "Title", null, "Info", null, null, null, ["dan"], [], null, T0) { ExpiresAt = T0.AddDays(1) }.ToBsonDocument();
        Assert.Equal(T0.AddDays(1), MongoDB.Bson.Serialization.BsonSerializer.Deserialize<NotificationEvent>(saved).ExpiresAt);
        saved.Remove("ExpiresAt");
        Assert.Equal((null, "Title"), (MongoDB.Bson.Serialization.BsonSerializer.Deserialize<NotificationEvent>(saved).ExpiresAt, "Title"));
    }

    [Fact]
    public async Task Saving_one_channel_on_the_templates_screen_keeps_the_others()
    {
        var database = mongo.NewDatabase();
        var template = new NotificationTemplate
        {
            Code = "T", Name = "Both", Category = "General", Description = "kept", Email = new NotificationEmailContent { Subject = "s", Body = "b" }, Sms = new NotificationSmsContent { Text = "short" }
        };
        async Task<int> Save(string channel, string message) => (await NotificationTemplates.ApplyAsync(
            template, new SaveNotificationTemplateRequest(null, "Both", null, null, "General", null, null, null, null, null, channel, "Subject", message),
            new NotificationTemplateRepository(database), new NotificationRuleRepository(database), new EscalationPolicyRepository(database),
            new PlatformCaller(NotificationEngineHarness.Person("sue"), null, null, null), default)).Count;
        Assert.Equal(0, await Save("Email", "new"));
        Assert.Equal(("new", "short", "kept"), (template.Email!.Body, template.Sms!.Text, template.Description));
        Assert.Equal(0, await Save("In-App", "moved"));
        Assert.True(template.Email is null && template.Sms is null && template.InApp!.Message == "moved");
    }

    [Fact]
    public async Task Versions_and_categories_are_kept()
    {
        var database = mongo.NewDatabase();
        var versions = new NotificationTemplateVersionRepository(database);
        var template = new NotificationTemplate { Id = ObjectId.GenerateNewId().ToString(), Code = "T", Name = "One", Revision = 1, Sms = new NotificationSmsContent { Text = "a" } };
        var first = NotificationTemplateVersions.Of(template, "Initial version", "sue", T0);
        await versions.AddAsync(first);
        await versions.AddAsync(NotificationTemplateVersions.Of(template, "again", "sue", T0));
        Assert.Equal("Initial version", Assert.Single(await versions.SearchAsync(null, 10)).Note);
        Assert.Null(NotificationTemplateVersions.Difference(first, template));
        template.Name = "Two";
        Assert.Equal("Details edited", NotificationTemplateVersions.Difference(first, template));
        template.Sms = new NotificationSmsContent { Text = "b" };
        Assert.Equal("Content updated", NotificationTemplateVersions.Difference(first, template));

        var categories = new NotificationTemplateCategoryRepository(database);
        await categories.CreateIndexesAsync();
        var templates = new NotificationTemplateRepository(database);
        var caller = new PlatformCaller(NotificationEngineHarness.Person("sue"), null, null, null);
        Assert.Contains("already", await NotificationTemplateCategories.AddAsync(categories, "maintenance", null, caller, default));
        Assert.Null(await NotificationTemplateCategories.AddAsync(categories, "Fleet", "Vehicles", caller, default));
        await templates.CreateAsync(new NotificationTemplate { Code = "F", Name = "F", Category = "Fleet" });
        await Assert.ThrowsAsync<PlatformException>(() => NotificationTemplateCategories.RemoveAsync(categories, templates, "fleet", caller, default));
        Assert.True(await NotificationTemplateCategories.RemoveAsync(categories, templates, "Workflow", caller, default));
        var names = (await NotificationTemplateCategories.ListAsync(categories, null, default)).Select(c => c.Name).ToList();
        Assert.Contains("Fleet", names);
        Assert.DoesNotContain("Workflow", names);
        Assert.Equal(NotificationCatalog.TemplateCategories.Length, names.Count);
    }
}
