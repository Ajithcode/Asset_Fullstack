using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Api.Common;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.NotificationEngine.NotificationEngineHarness;

namespace A360.SharedPlatform.Tests.NotificationEngine;

/// <summary>What the screens' conditions mean: symbols, units, other fields, "Today", windows and summaries.</summary>
public sealed class NotificationScreenConditionTests
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["temperature"] = "31.5 °C", ["usage"] = "85%", ["currentQty"] = "4", ["reorderLevel"] = "5", ["dueDate"] = "2020-01-01", ["assetType"] = "Vehicle"
    };

    [Theory]
    [InlineData("temperature", ">", "30 °C", true)]
    [InlineData("temperature", "<=", "30", false)]
    [InlineData("usage", ">=", "85%", true)]
    [InlineData("currentQty", "<=", "{{reorderLevel}}", true)]
    [InlineData("currentQty", ">", "{{data.reorderLevel}}", false)]
    [InlineData("dueDate", "<=", "Today", true)]
    [InlineData("assetType", "=", "vehicle", true)]
    [InlineData("assetType", "!=", "Vehicle", false)]
    public void Screen_operators_units_and_field_values(string field, string symbol, string value, bool holds)
    {
        var op = NotificationConditionOperators.Canonical(symbol);
        Assert.NotNull(op);
        Assert.Equal(holds, NotificationRuleMatcher.Holds(new NotificationRuleCondition { Field = field, Operator = op!, Value = value }, Values));
    }

    [Fact]
    public void Windows_and_condition_summaries_read_as_on_the_screen()
    {
        Assert.Equal([5, 60, 120, 1440], new[] { "5 min", "1 hr", "2 hrs", "1 day" }.Select(w => NotificationWindows.Minutes(w)!.Value));
        Assert.Null(NotificationWindows.Minutes("soon"));
        Assert.Equal("Asset Type = Vehicle AND Zone = Yard", NotificationConditionText.Summary(
        [
            new NotificationRuleCondition { Field = "assetType", Operator = NotificationConditionOperators.Equals, Value = "Vehicle" },
            new NotificationRuleCondition { Field = "zone", Operator = NotificationConditionOperators.Equals, Value = "Yard" }
        ]));
        Assert.Equal("Temperature > 30 °C (5 min)", NotificationConditionText.Summary(
            [new NotificationRuleCondition { Field = "temperature", Operator = NotificationConditionOperators.GreaterThan, Value = "30 °C", Window = "5 min" }]));
        Assert.Equal("3 retries (5 min, 15 min, 30 min)", NotificationRetryPresets.Label(new NotificationRetryPolicy { DelaysMinutes = [5, 15, 30] }));
    }
}

[Collection(MongoCollection.Name)]
public sealed class NotificationScreenTests(MongoFixture mongo)
{
    private static readonly PlatformCaller Caller = new(new PlatformActor("admin", [], [], true, false), null, null, null);

    private static Dictionary<string, string> Data(params (string Key, string Value)[] more)
    {
        var data = new Dictionary<string, string> { ["assetCode"] = "DRL-1", ["custodian"] = "dan.driver", ["daysOverdue"] = "3" };
        foreach (var (key, value) in more) data[key] = value;
        return data;
    }

    [Fact]
    public async Task An_event_rule_sends_each_channel_to_its_own_recipients_and_notes_when_it_ran()
    {
        var engine = await CreateAsync(mongo);
        var users = new PlatformUsers(engine.Database);
        var rule = new NotificationRule { Kind = NotificationRuleKinds.Event };
        var errors = await NotificationEventEndpoints.ApplyAsync(rule, new SaveNotificationRuleRequest(
            "Overdue check-out", null, "Active", ["Check-out Overdue"], null, null,
            [new NotificationRuleCondition { Field = "daysOverdue", Operator = ">=", Value = "3", Window = "1 hr" }], null, null, null, null,
            Module: "Movement & Custody", Priority: "high", Execution: "Real-time (immediate)",
            Actions:
            [
                new NotificationRuleActionRequest("Email", true, ["sue.super, desk@vendor.example"]),
                new NotificationRuleActionRequest("SMS", false, ["bea.boss"]),
                new NotificationRuleActionRequest("In-App", true, ["Assignee", "Head of Maintenance"])
            ]), engine.Rules, engine.Templates, engine.Policies, users, Caller, default);

        Assert.Empty(errors);
        Assert.Equal(["movement-custody.check-out-overdue"], rule.EventTypes);
        Assert.Equal([NotificationChannelNames.Email, NotificationChannelNames.InApp], rule.Channels);
        Assert.Equal(["sue.super"], rule.Actions[0].Users);
        Assert.Equal(["desk@vendor.example"], rule.Actions[0].Addresses);
        Assert.Equal(["Assignee", "Head of Maintenance"], rule.Actions[1].Groups);
        Assert.Equal((NotificationConditionOperators.GreaterOrEqual, 60), (rule.Conditions[0].Operator, rule.Conditions[0].WindowMinutes));
        Assert.Equal("High", rule.Priority);
        rule = await engine.Rules.CreateAsync(rule);

        var result = await engine.PublishAsync("e1", data: Data(("assignee", "dan.driver")));

        Assert.Equal(2, Assert.Single(result.Record.Matches).Emails);
        Assert.Equal(["desk@vendor.example", "sue@corp.example"], (await engine.AllDeliveriesAsync()).Select(d => d.To).Order());
        var inApp = Assert.Single(await engine.InAppAsync());
        Assert.Equal(["dan.driver"], inApp.RecipientUsers);
        Assert.Equal(["Head of Maintenance"], inApp.RecipientRoles);
        var stored = (await engine.Rules.GetByIdAsync(rule.Id))!;
        Assert.Equal((T0, 1L), (stored.LastExecutedAt, stored.ExecutionCount));

        // Condition no longer holds: nothing fires.
        Assert.Equal(NotificationEventStatus.NoMatch, (await engine.PublishAsync("e2", data: Data(("daysOverdue", "1")))).Record.Status);
    }

    [Fact]
    public async Task An_event_rule_form_is_refused_when_it_cannot_work()
    {
        var engine = await CreateAsync(mongo);
        var errors = await NotificationEventEndpoints.ApplyAsync(new NotificationRule(), new SaveNotificationRuleRequest(
            "Bad", null, "Sleeping", ["x"], null, null,
            [
                new NotificationRuleCondition { Field = "usage", Operator = "~", Value = "1" },
                new NotificationRuleCondition { Field = "usage", Operator = ">", Value = "80", Window = "soon" },
                new NotificationRuleCondition { Field = "", Value = "" }   // a blank row is ignored
            ], null, null, null, null, Priority: "Urgent",
            Actions: [new NotificationRuleActionRequest("Email", false, ["sue.super"])]), engine.Rules, engine.Templates, engine.Policies,
            new PlatformUsers(engine.Database), Caller, default);

        Assert.Equal(["Actions", "Conditions", "Priority", "Status"], errors.Keys.Order());
        Assert.Equal(2, errors["Conditions"].Length);
    }

    [Fact]
    public async Task Recipient_groups_resolve_from_the_event_and_a_single_channel_template_serves_every_channel()
    {
        var engine = await CreateAsync(mongo);
        var template = await engine.Templates.CreateAsync(new NotificationTemplate
        {
            Code = "WO_Created_v1", Name = "Overdue", Status = NotificationTemplateStatus.Active,
            Email = new NotificationEmailContent { Subject = "Overdue {{assetCode}}", Body = "<p>{{daysOverdue}} days</p>" }
        });
        await engine.RuleAsync("Overdue", r =>
        {
            r.Kind = NotificationRuleKinds.Notification;
            r.Channels = [NotificationChannelNames.Email, NotificationChannelNames.Sms];
            r.TemplateCode = "WO_Created_v1";
            r.Recipients = new NotificationRecipients { Groups = [NotificationRecipientGroups.Supervisor], IncludeEventRecipients = false };
        });

        await engine.PublishAsync("e1", data: Data(("supervisor", "bea.boss")));

        var sent = await engine.AllDeliveriesAsync();
        Assert.Equal(("bea@corp.example", "Overdue DRL-1"), sent.Where(d => d.Channel == NotificationChannelNames.Email).Select(d => (d.To, d.Subject)).Single());
        Assert.Equal(("+15550004", "Overdue DRL-1"), sent.Where(d => d.Channel == NotificationChannelNames.Sms).Select(d => (d.To, d.Body)).Single());

        // A draft template is never sent: the event's own wording is.
        template.Status = NotificationTemplateStatus.Draft;
        await engine.Templates.UpdateAsync(template.Id, template);
        await engine.PublishAsync("e2", data: Data(("supervisor", "bea.boss")));
        Assert.Contains(await engine.AllDeliveriesAsync(), d => d.EventId == "e2" && d.Subject == "[High] Check-out overdue");
    }

    [Fact]
    public async Task A_rules_retry_policy_decides_when_a_failed_email_is_tried_again()
    {
        var engine = await CreateAsync(mongo);
        await engine.RuleAsync("Overdue", r =>
        {
            r.Channels = [NotificationChannelNames.Email];
            r.Recipients.Users = ["bea.boss"];
            r.RetryPolicy = new NotificationRetryPolicy { DelaysMinutes = [5, 15] };
        });
        var handled = new HashSet<string>();
        async Task DeliverNewAsync()
        {
            foreach (var message in (await engine.OutboxAsync(NotificationDeliveryHandler.MessageType)).Where(m => handled.Add(m.Id)))
            {
                // Under a retry policy a failure is recorded, not thrown back to the outbox.
                await NotificationDeliveryHandler.DeliverAsync(message.PayloadAs<NotificationDeliveryMessage>().DeliveryId, 1, engine.Deliveries,
                    [engine.Email, engine.Sms], 10, default, engine.Clock);
            }
        }

        engine.Email.FailuresLeft = 5;
        await engine.PublishAsync("e1");
        await DeliverNewAsync();
        var email = Assert.Single(await engine.AllDeliveriesAsync());
        Assert.Equal((NotificationDeliveryStatus.Retrying, 1, (DateTime?)T0.AddMinutes(5)), (email.Status, email.Attempts, email.NextAttemptAt));

        Assert.Equal(0, await engine.Sender.RetryDueAsync(default));   // not yet
        engine.Clock.Now = T0.AddMinutes(6);
        Assert.Equal(1, await engine.Sender.RetryDueAsync(default));
        Assert.Equal(0, await engine.Sender.RetryDueAsync(default));   // queued once
        await DeliverNewAsync();
        email = (await engine.Deliveries.GetByIdAsync(email.Id))!;
        Assert.Equal((NotificationDeliveryStatus.Retrying, 2, (DateTime?)T0.AddMinutes(21)), (email.Status, email.Attempts, email.NextAttemptAt));

        engine.Clock.Now = T0.AddMinutes(30);
        await engine.Sender.RetryDueAsync(default);
        await DeliverNewAsync();
        email = (await engine.Deliveries.GetByIdAsync(email.Id))!;
        Assert.Equal((NotificationDeliveryStatus.Failed, 3, (DateTime?)null), (email.Status, email.Attempts, email.NextAttemptAt));
        Assert.Empty(engine.Email.Sent);
    }

    [Fact]
    public async Task An_escalation_rule_with_a_triggering_event_raises_its_own_alert_and_tells_L1_at_once()
    {
        var engine = await CreateAsync(mongo);
        var users = new PlatformUsers(engine.Database);
        var policy = new EscalationPolicy { Status = EscalationPolicyStatus.Active };
        var errors = await NotificationEscalationEndpoints.ApplyAsync(policy, new SaveEscalationPolicyRequest(
            null, "Overdue escalation", null, null,
            [
                new EscalationLevel { AfterMinutes = 240, EscalateTo = ["Plant Manager", "ops@corp.example"], Channels = ["Email"] },
                new EscalationLevel { AfterMinutes = 0, UntilMinutes = 240, EscalateTo = ["Supervisor, sue.super"], Channels = ["Email", "In-App"] }
            ], null, null, "Movement & Custody", "High", "Not returned within 4 hours", "Check-out Overdue", "Hours"),
            engine.Policies, engine.Rules, engine.Templates, users, Caller, default);

        Assert.Empty(errors);
        Assert.Equal("movement-custody.check-out-overdue", policy.TriggeringEvent);
        var (first, second) = (policy.Levels[0], policy.Levels[1]);
        Assert.Equal((0, (int?)240), (first.AfterMinutes, first.UntilMinutes));
        Assert.Equal(["Supervisor"], first.Groups);
        Assert.Equal(["sue.super"], first.Users);
        Assert.Equal([NotificationChannelNames.Email, NotificationChannelNames.InApp], first.Channels);
        Assert.Equal(["Plant Manager"], second.Roles);
        Assert.Equal(["ops@corp.example"], second.Addresses);
        Assert.Null(second.UntilMinutes);
        policy.Code = "ESC-001";
        await engine.Policies.CreateAsync(policy);

        var result = await engine.PublishAsync("e1", data: Data(("supervisor", "bea.boss")));

        var match = Assert.Single(result.Record.Matches);
        Assert.Equal("Escalation: Overdue escalation", match.RuleName);
        var alert = (await engine.Alerts.GetByIdAsync(match.AlertId!))!;
        Assert.Equal((1, (DateTime?)T0.AddMinutes(240)), (alert.Level, alert.NextEscalationAt));
        Assert.Equal(["bea@corp.example", "sue@corp.example"], (await engine.AllDeliveriesAsync()).Select(d => d.To).Order());

        engine.Clock.Now = T0.AddMinutes(241);
        Assert.Equal(1, (await engine.AlertService.ScanAsync(default)).Escalations);
        Assert.Contains(await engine.AllDeliveriesAsync(), d => d.EscalationLevel == 2 && d.To == "ops@corp.example");
        Assert.Equal(1, await engine.Alerts.CountBreachedAsync(null, T0.AddDays(-1)));
    }

    [Fact]
    public async Task Escalation_levels_must_follow_on_and_the_unit_must_be_known()
    {
        var engine = await CreateAsync(mongo);
        var errors = await NotificationEscalationEndpoints.ApplyAsync(new EscalationPolicy(), new SaveEscalationPolicyRequest(
            null, "Gaps", null, "Paused",
            [
                new EscalationLevel { AfterMinutes = 0, UntilMinutes = 120, EscalateTo = ["sue.super"], Channels = ["Email"] },
                new EscalationLevel { AfterMinutes = 240, EscalateTo = ["bea.boss"], Channels = ["Email"] }
            ], null, null, WaitTimeUnit: "Weeks"),
            engine.Policies, engine.Rules, engine.Templates, new PlatformUsers(engine.Database), Caller, default);

        Assert.Equal(["Levels", "WaitTimeUnit"], errors.Keys.Order());
        Assert.Contains("ends at 2 hrs but level 2 starts at 4 hrs", errors["Levels"][0]);
    }

    [Fact]
    public async Task The_templates_form_saves_one_channel_and_numbers_it_by_channel()
    {
        var engine = await CreateAsync(mongo);
        var template = new NotificationTemplate();

        var missing = await NotificationTemplates.ApplyAsync(template, new SaveNotificationTemplateRequest(
            null, "Inspection due", null, null, null, "Draft", null, null, null, null, Channel: "SMS", Subject: "Due", Message: ""),
            engine.Templates, engine.Rules, engine.Policies, Caller, default);
        Assert.Equal(["Category", "Message"], missing.Keys.Order());

        Assert.Empty(await NotificationTemplates.ApplyAsync(template, new SaveNotificationTemplateRequest(
            null, "Inspection due", null, null, "Inspection", "Draft", null, null, null, null, Channel: "SMS", Subject: "Inspection due",
            Message: "Inspection {{INSP_No}} is due on {{Due_Date}}."), engine.Templates, engine.Rules, engine.Policies, Caller, default));
        Assert.Equal((null, NotificationTemplateStatus.Draft), (template.Email, template.Status));
        Assert.Equal((NotificationChannelNames.Sms, "Inspection due", "Inspection {{INSP_No}} is due on {{Due_Date}}."), NotificationTemplates.ScreenFields(template));
        Assert.Equal("Inspection {{INSP_No}} is due on {{Due_Date}}.", NotificationTemplateRow.From(template).Preview);

        var numbers = new NotificationNumbers(new NumberingService(engine.Database, new MongoSequenceGenerator(engine.Database)));
        Assert.Equal("TPL-SMS-001", await numbers.TemplateAsync(null, NotificationChannelNames.Sms, default));
        Assert.Equal("TPL-EMAIL-002", await numbers.TemplateAsync(null, NotificationChannelNames.Email, default));
        Assert.Equal("TPL-APP-003", await numbers.TemplateAsync(null, NotificationChannelNames.InApp, default));
    }
}
