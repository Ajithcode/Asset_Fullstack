using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.NotificationEngine.NotificationEngineHarness;

namespace A360.SharedPlatform.Tests.NotificationEngine;

/// <summary>Templates: placeholders and wording.</summary>
public sealed class NotificationTemplateTests
{
    [Fact]
    public void Placeholders_are_filled_from_data_and_encoded_for_email()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["assetCode"] = "DRL<1>", ["title"] = "Overdue" };

        var (text, missing) = NotificationText.Fill("Asset {{assetCode}} / {{ data.assetCode }}: {{custodian}}", values, false);
        Assert.Equal("Asset DRL<1> / DRL<1>: ", text);
        Assert.Equal(["custodian"], missing);
        Assert.Equal("<b>DRL&lt;1&gt;</b>", NotificationText.Fill("<b>{{AssetCode}}</b>", values, true).Text);
        Assert.True(NotificationText.HasBrokenPlaceholder("Hello {{name"));
        Assert.False(NotificationText.HasBrokenPlaceholder("Hello {{name}}"));
        Assert.Equal(2, NotificationText.SmsSegments(new string('x', 200)));
    }

    [Fact]
    public void Without_a_template_the_events_own_wording_is_used_and_a_prefix_goes_first()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = "Check-out overdue", ["message"] = "Due yesterday", ["severity"] = "High", ["reference"] = "MOV-1", ["link"] = "https://x/y"
        };

        var wording = NotificationWording.For(null, values, "[Escalation L1] ");

        Assert.Equal("[Escalation L1] Check-out overdue", wording.Title);
        Assert.Equal("[Escalation L1] [High] Check-out overdue", wording.EmailSubject);
        Assert.Contains("<a href=\"https://x/y\">", wording.EmailBody);
        Assert.Equal("[Escalation L1] Check-out overdue Due yesterday MOV-1", wording.SmsText);
    }

    [Fact]
    public void A_preview_lists_placeholders_without_a_value()
    {
        var preview = NotificationTemplates.Preview(
            new NotificationEmailContent { Subject = "{{assetCode}} overdue", Body = "<p>{{custodian}}</p>" }, new NotificationSmsContent { Text = "{{assetCode}} {{when}}" },
            null, new Dictionary<string, string> { ["assetCode"] = "DRL-1" });

        Assert.Equal("DRL-1 overdue", preview.EmailSubject);
        Assert.Equal(["custodian", "when"], preview.MissingPlaceholders.Order());
        Assert.Equal(1, preview.SmsSegments);
    }
}

public sealed class NotificationRuleMatcherTests
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["severity"] = "High", ["daysOverdue"] = "3", ["site"] = "North Yard", ["dueAt"] = "2026-12-01"
    };

    [Theory]
    [InlineData("site", NotificationConditionOperators.Equals, "north yard", true)]
    [InlineData("data.site", NotificationConditionOperators.Contains, "yard", true)]
    [InlineData("site", NotificationConditionOperators.In, "South Yard, North Yard", true)]
    [InlineData("site", NotificationConditionOperators.NotEquals, "North Yard", false)]
    [InlineData("daysOverdue", NotificationConditionOperators.GreaterThan, "2", true)]
    [InlineData("daysOverdue", NotificationConditionOperators.GreaterThan, "10", false)]   // as numbers, not text
    [InlineData("dueAt", NotificationConditionOperators.LessThan, "2026-12-10", true)]
    [InlineData("custodian", NotificationConditionOperators.NotExists, null, true)]
    [InlineData("custodian", NotificationConditionOperators.Equals, "x", false)]
    public void Conditions(string field, string op, string? value, bool holds) =>
        Assert.Equal(holds, NotificationRuleMatcher.Holds(new NotificationRuleCondition { Field = field, Operator = op, Value = value }, Values));
}

[Collection(MongoCollection.Name)]
public sealed class NotificationEventTests(MongoFixture mongo)
{
    [Fact]
    public async Task An_event_notifies_through_matching_rules_with_their_template_per_person()
    {
        var engine = await CreateAsync(mongo);
        await engine.Templates.CreateAsync(new NotificationTemplate
        {
            Code = "OVERDUE", Name = "Overdue", Status = NotificationTemplateStatus.Active,
            InApp = new NotificationInAppContent { Title = "{{assetCode}} is overdue", Message = "{{daysOverdue}} days" },
            Email = new NotificationEmailContent { Subject = "{{assetCode}} overdue ({{reference}})", Body = "<p>Dear {{recipient.name}}, see {{link}}</p>" },
            Sms = new NotificationSmsContent { Text = "{{assetCode}} overdue {{daysOverdue}}d" }
        });
        await engine.RuleAsync("Overdue to supervisors", r =>
        {
            r.EventTypes = ["movement-custody.check-out-overdue"];
            r.Channels = [NotificationChannelNames.InApp, NotificationChannelNames.Email, NotificationChannelNames.Sms];
            r.TemplateCode = "OVERDUE";
            r.Recipients = new NotificationRecipients { Roles = ["Supervisor"], DataFields = ["custodian"], Addresses = ["desk@vendor.example"] };
        });
        await engine.RuleAsync("Only critical", r => { r.MinSeverity = "Critical"; r.Recipients.Roles = ["Manager"]; });
        await engine.RuleAsync("Other event", r => { r.EventTypes = ["maintenance.work-order-late"]; r.Recipients.Roles = ["Manager"]; });
        await engine.RuleAsync("Paused", r => { r.Status = NotificationRuleStatus.Inactive; r.Recipients.Roles = ["Manager"]; });

        var result = await engine.PublishAsync("mc:overdue:42");

        Assert.False(result.Duplicate);
        Assert.Equal(NotificationEventStatus.Processed, result.Record.Status);
        var match = Assert.Single(result.Record.Matches);
        // Supervisors sue and sam (no phone), custodian dan, and the vendor desk (email only); suspended old.timer is left out.
        Assert.Equal(("Overdue to supervisors", 4, 2), (match.RuleName, match.Emails, match.Sms));
        var emails = (await engine.AllDeliveriesAsync()).Where(d => d.Channel == NotificationChannelNames.Email).OrderBy(d => d.To).ToList();
        Assert.Equal(["dan@corp.example", "desk@vendor.example", "sam@corp.example", "sue@corp.example"], emails.Select(e => e.To));
        Assert.Equal("DRL-1 overdue (MOV-0042)", emails[0].Subject);
        Assert.Equal("<p>Dear Dan Driver, see https://a360.example/movement-custody/movements/42</p>", emails[0].Body);
        Assert.Contains(await engine.AllDeliveriesAsync(), d => d.Channel == NotificationChannelNames.Sms && d.To == "+15550002" && d.Body == "DRL-1 overdue 3d");
        Assert.DoesNotContain(await engine.AllDeliveriesAsync(), d => d.To == "desk@vendor.example" && d.Channel == NotificationChannelNames.Sms);
        var inApp = Assert.Single(await engine.InAppAsync());
        Assert.Equal(("DRL-1 is overdue", "3 days"), (inApp.Title, inApp.Message));
        Assert.Equal(["dan.driver"], inApp.RecipientUsers);
        Assert.Equal(["Supervisor"], inApp.RecipientRoles);
    }

    [Fact]
    public async Task Publishing_the_same_event_again_even_at_once_notifies_once()
    {
        var engine = await CreateAsync(mongo);
        await engine.RuleAsync("Overdue", r => { r.Channels = [NotificationChannelNames.Email]; r.Recipients.Roles = ["Supervisor"]; });

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => engine.PublishAsync("mc:overdue:7")));

        Assert.Single(results, r => !r.Duplicate);
        Assert.Single(results.Select(r => r.Record.Id).Distinct());
        Assert.Equal(2, (await engine.AllDeliveriesAsync()).Count);
        Assert.True((await engine.PublishAsync("mc:overdue:7")).Duplicate);
    }

    [Fact]
    public async Task Conditions_and_severity_decide_which_rules_fire()
    {
        var engine = await CreateAsync(mongo);
        await engine.RuleAsync("Long overdue", r =>
        {
            r.Conditions = [new NotificationRuleCondition { Field = "daysOverdue", Operator = NotificationConditionOperators.GreaterThan, Value = "5" }];
            r.Recipients.Roles = ["Manager"];
        });
        await engine.RuleAsync("High or worse", r => { r.MinSeverity = "High"; r.Recipients.Roles = ["Supervisor"]; });

        Assert.Equal(["High or worse"], (await engine.PublishAsync("e1")).Record.Matches.Select(m => m.RuleName));
        var low = await engine.PublishAsync("e2", severity: "Low", data: new() { ["daysOverdue"] = "9" });
        Assert.Equal(["Long overdue"], low.Record.Matches.Select(m => m.RuleName));
        Assert.Equal(NotificationEventStatus.NoMatch, (await engine.PublishAsync("e3", severity: "Low")).Record.Status);
    }

    [Fact]
    public async Task Channels_that_are_not_set_up_are_skipped_and_failures_are_retried_then_failed()
    {
        var engine = await CreateAsync(mongo);
        engine.Sms.Configured = false;
        await engine.RuleAsync("Overdue", r =>
        {
            r.Channels = [NotificationChannelNames.Email, NotificationChannelNames.Sms];
            r.Recipients.Users = ["bea.boss"];
        });
        await engine.PublishAsync("e1");
        var sms = Assert.Single(await engine.AllDeliveriesAsync(), d => d.Channel == NotificationChannelNames.Sms);
        Assert.Equal((NotificationDeliveryStatus.Skipped, "Sms isn't set up."), (sms.Status, sms.LastError));
        Assert.Single(await engine.OutboxAsync(NotificationDeliveryHandler.MessageType));   // only the email is queued

        engine.Email.FailuresLeft = 5;
        await engine.DeliverQueuedAsync(attempt: 1);
        var email = Assert.Single(await engine.AllDeliveriesAsync(), d => d.Channel == NotificationChannelNames.Email);
        Assert.Equal((NotificationDeliveryStatus.Retrying, 1, "gateway down"), (email.Status, email.Attempts, email.LastError));
        await engine.DeliverQueuedAsync(attempt: 3);
        Assert.Equal(NotificationDeliveryStatus.Failed, (await engine.Deliveries.GetByIdAsync(email.Id))!.Status);

        engine.Email.FailuresLeft = 0;
        Assert.True(await engine.Deliveries.RequeueAsync(email.Id));
        await engine.Sender.QueueAsync((await engine.Deliveries.GetByIdAsync(email.Id))!, default);
        await engine.DeliverQueuedAsync();
        var sent = (await engine.Deliveries.GetByIdAsync(email.Id))!;
        Assert.Equal((NotificationDeliveryStatus.Sent, 1), (sent.Status, sent.Retries));
        Assert.Single(engine.Email.Sent);
        await engine.DeliverQueuedAsync();
        Assert.Single(engine.Email.Sent);   // already sent: not again
    }
}

[Collection(MongoCollection.Name)]
public sealed class NotificationEscalationTests(MongoFixture mongo)
{
    private static async Task<(NotificationEngineHarness Engine, NotificationAlert Alert)> RaiseAsync(MongoFixture mongo)
    {
        var engine = await CreateAsync(mongo);
        await engine.Policies.CreateAsync(new EscalationPolicy
        {
            Code = "OVERDUE-ESC", Name = "Overdue escalation", Status = EscalationPolicyStatus.Active, RepeatEveryMinutes = 30, MaxRepeats = 1,
            Levels =
            [
                new EscalationLevel { AfterMinutes = 60, Users = ["bea.boss"], Channels = [NotificationChannelNames.InApp, NotificationChannelNames.Sms] },
                new EscalationLevel { AfterMinutes = 30, Roles = ["Supervisor"], Channels = [NotificationChannelNames.InApp, NotificationChannelNames.Email] }
            ]
        });
        await engine.RuleAsync("Overdue to the custodian", r =>
        {
            r.Channels = [NotificationChannelNames.InApp];
            r.Recipients = new NotificationRecipients { DataFields = ["custodian"] };
            r.EscalationPolicyCode = "OVERDUE-ESC";
        });
        var result = await engine.PublishAsync("mc:overdue:42");
        var alert = (await engine.Alerts.GetByIdAsync(result.Record.Matches[0].AlertId!))!;
        return (engine, alert);
    }

    [Fact]
    public async Task An_unacknowledged_alert_escalates_level_by_level_then_repeats_and_stops()
    {
        var (engine, alert) = await RaiseAsync(mongo);
        Assert.StartsWith("NTA-", alert.Number);
        Assert.Equal((NotificationAlertStatus.Open, 0, T0.AddMinutes(30)), (alert.Status, alert.Level, alert.NextEscalationAt));
        Assert.Equal(["user:dan.driver"], alert.RecipientKeys);

        engine.Clock.Now = T0.AddMinutes(10);
        Assert.Equal(0, (await engine.AlertService.ScanAsync(default)).Due);

        engine.Clock.Now = T0.AddMinutes(31);   // level 1 (supervisors, sorted by time) is due
        Assert.Equal(1, (await engine.AlertService.ScanAsync(default)).Escalations);
        Assert.Equal(0, (await engine.AlertService.ScanAsync(default)).Escalations);   // not twice
        var emails = (await engine.AllDeliveriesAsync()).Where(d => d.EscalationLevel == 1).Select(d => d.To).OrderBy(t => t).ToList();
        Assert.Equal(["sam@corp.example", "sue@corp.example"], emails);
        var escalated = (await engine.InAppAsync()).Single(e => e.EventType == NotificationEventTypes.NotificationAlertEscalated);
        Assert.Equal("[Escalation L1] Check-out overdue", escalated.Title);
        Assert.Equal($"/shared-platform/notification-engine/alerts/{alert.Id}", escalated.Link);

        engine.Clock.Now = T0.AddMinutes(200);  // level 2, then the one repeat, in the same scan
        var late = await engine.AlertService.ScanAsync(default);
        Assert.Equal((1, 1), (late.Escalations, late.Repeats));
        alert = (await engine.Alerts.GetByIdAsync(alert.Id))!;
        Assert.Equal((2, 1, (DateTime?)null), (alert.Level, alert.Repeats, alert.NextEscalationAt));
        Assert.Equal(2, (await engine.AllDeliveriesAsync()).Count(d => d.Channel == NotificationChannelNames.Sms && d.To == "+15550004"));
        Assert.Contains("role:supervisor", alert.RecipientKeys);
        Assert.Equal(
            [NotificationAlertActions.Raised, NotificationAlertActions.Escalated, NotificationAlertActions.Escalated, NotificationAlertActions.Repeated],
            alert.History.Select(h => h.Action));
    }

    [Fact]
    public async Task Acknowledging_stops_escalation_and_only_people_told_may_do_it()
    {
        var (engine, alert) = await RaiseAsync(mongo);
        engine.Clock.Now = T0.AddMinutes(31);
        await engine.AlertService.ScanAsync(default);

        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.AlertService.AcknowledgeAsync(alert.Id, null, Person("bea.boss", "Manager"), false, null, default))).StatusCode);
        var acknowledged = await engine.AlertService.AcknowledgeAsync(alert.Id, "On my way", Person("sue.super", "Supervisor"), false, null, default);
        Assert.Equal((NotificationAlertStatus.Acknowledged, "sue.super", (DateTime?)null), (acknowledged.Status, acknowledged.AcknowledgedBy, acknowledged.NextEscalationAt));
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.AlertService.AcknowledgeAsync(alert.Id, null, Person("dan.driver"), false, null, default))).StatusCode);

        engine.Clock.Now = T0.AddMinutes(300);
        Assert.Equal(0, (await engine.AlertService.ScanAsync(default)).Due);
        Assert.DoesNotContain(await engine.AllDeliveriesAsync(), d => d.EscalationLevel == 2);
    }

    [Fact]
    public async Task The_module_resolves_its_events_alerts_once_the_cause_is_fixed()
    {
        var (engine, alert) = await RaiseAsync(mongo);

        var resolved = await engine.AlertService.ResolveForEventAsync("mc:overdue:42", "Asset returned", PlatformActor.System("system (Movement & Custody)"), null, default);

        Assert.Equal(alert.Id, Assert.Single(resolved).Id);
        var stored = (await engine.Alerts.GetByIdAsync(alert.Id))!;
        Assert.Equal((NotificationAlertStatus.Resolved, "Asset returned", (DateTime?)null), (stored.Status, stored.Resolution, stored.NextEscalationAt));
        Assert.Empty(await engine.AlertService.ResolveForEventAsync("mc:overdue:42", "again", PlatformActor.System("x"), null, default));
    }
}
