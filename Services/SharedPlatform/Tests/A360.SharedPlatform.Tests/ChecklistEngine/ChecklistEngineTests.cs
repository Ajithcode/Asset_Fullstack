using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.ChecklistEngine.ChecklistEngineHarness;

namespace A360.SharedPlatform.Tests.ChecklistEngine;

/// <summary>Checklist Items: definitions and how answers are judged.</summary>
public sealed class ChecklistItemRuleTests
{
    [Theory]
    [InlineData(ChecklistResponseTypes.PassFail, "pass", "Pass", ChecklistItemOutcomes.Pass)]
    [InlineData(ChecklistResponseTypes.PassFail, "FAIL", "Fail", ChecklistItemOutcomes.Fail)]
    [InlineData(ChecklistResponseTypes.YesNo, "no", "No", ChecklistItemOutcomes.Fail)]
    [InlineData(ChecklistResponseTypes.Numeric, "1.5", "1.5", ChecklistItemOutcomes.Fail)]     // below 1.6
    [InlineData(ChecklistResponseTypes.Numeric, "4", "4", ChecklistItemOutcomes.Pass)]
    [InlineData(ChecklistResponseTypes.Choice, "low", "Low", ChecklistItemOutcomes.Fail)]
    [InlineData(ChecklistResponseTypes.Choice, "half", "Half", ChecklistItemOutcomes.Pass)]
    [InlineData(ChecklistResponseTypes.Text, "Scratch on door", "Scratch on door", ChecklistItemOutcomes.Recorded)]
    [InlineData(ChecklistResponseTypes.Date, "2026-12-01", "2026-12-01T00:00:00.0000000Z", ChecklistItemOutcomes.Recorded)]
    [InlineData(ChecklistResponseTypes.PassFail, " ", null, null)]                              // cleared
    public void Answers_are_read_and_judged_by_type(string type, string answer, string? canonical, string? outcome)
    {
        var item = ChecklistItemRules.Normalize(new ChecklistItemDefinition
        {
            Text = "Q", ResponseType = type, MinValue = 1.6m, MaxValue = 10, Options = ["Full", "Half", "Low"], PassOptions = ["full", "Half"]
        });

        Assert.Equal((canonical, outcome), ChecklistItemRules.Judge(item, answer, false, []));
    }

    [Fact]
    public void Wrong_answers_and_not_applicable_are_refused_unless_allowed()
    {
        var numeric = new ChecklistItemDefinition { Text = "Pressure", ResponseType = ChecklistResponseTypes.Numeric };
        Assert.Equal(400, Assert.Throws<PlatformException>(() => ChecklistItemRules.Judge(numeric, "high", false, [])).StatusCode);
        Assert.Throws<PlatformException>(() => ChecklistItemRules.Judge(numeric, null, true, []));
        Assert.Equal(("12.5", ChecklistItemOutcomes.Recorded), ChecklistItemRules.Judge(numeric, "12.5", false, []));   // no limits: only recorded

        numeric.AllowNotApplicable = true;
        Assert.Equal((null, ChecklistItemOutcomes.NotApplicable), ChecklistItemRules.Judge(numeric, "ignored", true, []));
        var photo = new ChecklistItemDefinition { Text = "Photo of damage", ResponseType = ChecklistResponseTypes.Photo };
        Assert.Equal((null, ChecklistItemOutcomes.Recorded), ChecklistItemRules.Judge(photo, null, false, ["media-1"]));
    }

    [Fact]
    public void Definitions_are_checked()
    {
        Assert.Empty(ChecklistItemRules.Validate(ChecklistItemRules.Normalize(Def("Lights work", critical: true, failureAction: "raiseissue"))));
        Assert.Contains(ChecklistItemRules.Validate(new ChecklistItemDefinition { Text = "Fuel", ResponseType = ChecklistResponseTypes.Choice, Options = ["Full"] }),
            e => e.Contains("two options"));
        Assert.Contains(ChecklistItemRules.Validate(Def("Notes", ChecklistResponseTypes.Text, critical: true)), e => e.Contains("critical"));
        Assert.Contains(ChecklistItemRules.Validate(new ChecklistItemDefinition { Text = "x", ResponseType = ChecklistResponseTypes.Numeric, MinValue = 5, MaxValue = 1 }),
            e => e.Contains("lowest"));
        Assert.Contains(ChecklistItemRules.Validate(Def("", "Rating")), e => e.Contains("Response type"));
    }
}

[Collection(MongoCollection.Name)]
public sealed class ChecklistTemplateTests(MongoFixture mongo)
{
    [Fact]
    public async Task Library_items_are_copied_in_with_code_and_revision_and_keys_are_filled()
    {
        var engine = await CreateAsync(mongo);
        var content = await engine.VehicleContentAsync();

        Assert.Empty(await ChecklistTemplateContentRules.ComposeAsync(content, engine.Library, null, false, default));

        var lights = content.Sections[0].Items[0];
        Assert.Equal("LIGHTS", lights.LibraryItemCode);
        Assert.Equal("lights", lights.Key);
        Assert.Equal(1, lights.LibraryRevision);
        Assert.True(lights.Definition!.Critical);
        Assert.Empty(ChecklistTemplateContentRules.Validate(content));
    }

    [Fact]
    public async Task Unknown_or_inactive_library_items_and_duplicate_keys_are_refused()
    {
        var engine = await CreateAsync(mongo);
        var inactive = await engine.LibraryItemAsync("OLD", Def("Old check"));
        inactive.Status = ChecklistItemStatus.Inactive;
        await engine.Library.UpdateAsync(inactive.Id, inactive);
        var content = new ChecklistTemplateContent
        {
            Sections =
            [
                new ChecklistSection
                {
                    Title = "A",
                    Items =
                    [
                        new ChecklistTemplateItem { LibraryItemId = "64b000000000000000000001" },
                        new ChecklistTemplateItem { LibraryItemId = inactive.Id },
                        new ChecklistTemplateItem { Key = "x", Definition = Def("One") },
                        new ChecklistTemplateItem { Key = "X", Definition = Def("Two") }
                    ]
                }
            ]
        };

        var problems = await ChecklistTemplateContentRules.ComposeAsync(content, engine.Library, null, false, default);

        Assert.Contains(problems, p => p.Contains("doesn't exist"));
        Assert.Contains(problems, p => p.Contains("OLD is inactive"));
        Assert.Contains(ChecklistTemplateContentRules.Validate(content), i => i.Message.Contains("\"X\" is used more than once"));
    }

    [Fact]
    public async Task Library_changes_reach_a_template_only_when_refreshed_and_never_a_started_checklist()
    {
        var engine = await CreateAsync(mongo);
        var content = await engine.VehicleContentAsync();
        var template = await engine.PublishAsync("VEH", content);
        var run = (await engine.StartAsync(Person("driver"), "VEH")).Run;

        var lights = (await engine.Library.SearchAsync(new(null, Search: "LIGHTS"))).Single();
        lights.Definition.Text = "Head and tail lights work";
        lights.Revision++;
        await engine.Library.UpdateAsync(lights.Id, lights);

        Assert.Equal("Lights work", (await engine.Templates.GetByIdAsync(template.Id))!.Draft.Sections[0].Items[0].Definition!.Text);
        await ChecklistTemplateContentRules.ComposeAsync(template.Draft, engine.Library, null, true, default);
        Assert.Equal("Head and tail lights work", template.Draft.Sections[0].Items[0].Definition!.Text);
        Assert.Equal(2, template.Draft.Sections[0].Items[0].LibraryRevision);
        Assert.Equal("Lights work", (await engine.Runs.GetByIdAsync(run.Id))!.Items[0].Definition.Text);
        Assert.Equal(["VEH"], await engine.Templates.CodesUsingItemAsync(lights.Id));
    }
}

[Collection(MongoCollection.Name)]
public sealed class ChecklistReuseTests(MongoFixture mongo)
{
    private static readonly PlatformActor Driver = Person("dan.driver", "Driver");

    [Fact]
    public async Task A_module_point_resolves_to_its_linked_template_the_category_link_first()
    {
        var engine = await CreateAsync(mongo);
        var general = await engine.PublishAsync("GEN", new ChecklistTemplateContent
        {
            Sections = [new ChecklistSection { Key = "s", Title = "S", Items = [new ChecklistTemplateItem { Key = "ok", Definition = Def("Looks fine") }] }]
        });
        var vehicle = await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        await engine.LinkAsync("Movement & Custody", "Check-Out", null, general);
        await engine.LinkAsync("Movement & Custody", "Check-Out", "Vehicle", vehicle);
        await engine.LinkAsync("Maintenance", "Work Order Close", null, vehicle);   // the same template reused by another module

        Assert.Equal("VEH", (await engine.StartAsync(Driver, sourceId: "M-1", category: "vehicle")).Run.TemplateCode);
        Assert.Equal("GEN", (await engine.StartAsync(Driver, sourceId: "M-2", category: "Laptop")).Run.TemplateCode);
        Assert.Equal("VEH", (await engine.StartAsync(Driver, sourceId: "WO-1", module: "Maintenance", context: "work order close")).Run.TemplateCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<PlatformException>(() => engine.StartAsync(Driver, sourceId: "M-3", context: "Check-In"))).StatusCode);
    }

    [Fact]
    public async Task One_open_checklist_per_record_and_template_even_when_started_at_once()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("VEH", await engine.VehicleContentAsync());

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => engine.StartAsync(Driver, "VEH", "MOV-7")));

        Assert.Single(results.Select(r => r.Run.Id).Distinct());
        Assert.Single(results, r => r.Created);
        var run = results[0].Run;
        Assert.StartsWith("CLR-", run.Number);
        Assert.Equal(["lights", "tyres", "fuel", "notes"], run.Items.Select(i => i.Key));
    }

    [Fact]
    public async Task Only_published_templates_are_used()
    {
        var engine = await CreateAsync(mongo);
        var template = await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        template.Status = ChecklistTemplateStatus.Archived;
        await engine.Templates.UpdateAsync(template.Id, template);

        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() => engine.StartAsync(Driver, "VEH"))).StatusCode);
    }

    [Fact]
    public async Task Submitting_lists_what_is_missing_and_saves_nothing()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        var run = (await engine.StartAsync(Driver, "VEH")).Run;

        var result = await engine.Runner.SubmitAsync(run.Id, [Answer("lights", "Fail")], null, null, null, Driver, false, null, default);

        Assert.Null(result.Run);
        Assert.Equal(["lights", "tyres", "fuel"], result.Problems.Select(p => p.ItemKey));   // lights: no remarks; tyres, fuel: unanswered
        var stored = (await engine.Runs.GetByIdAsync(run.Id))!;
        Assert.Equal((ChecklistRunStatus.InProgress, 1L), (stored.Status, stored.Revision));
        Assert.All(stored.Items, i => Assert.Null(i.Answer));
    }

    [Fact]
    public async Task A_failed_critical_item_fails_the_checklist_lists_follow_ups_and_notifies()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        var run = (await engine.StartAsync(Driver, "VEH", assignedTo: "Sam.Supervisor")).Run;

        run = await engine.Runner.SaveAnswersAsync(run.Id, [Answer("tyres", "4"), Answer("fuel", "Full")], 1, Driver, false, null, default);
        Assert.Equal(2, run.Revision);
        engine.Clock.Now = T0.AddMinutes(10);
        var done = (await engine.Runner.SubmitAsync(run.Id, [Answer("lights", "Fail", "Left headlight out")], "Parked in bay 4", null, 2, Driver, false, null, default)).Run!;

        Assert.Equal((ChecklistRunStatus.Completed, ChecklistResults.Fail), (done.Status, done.Result));
        Assert.Equal((1, 1), (done.FailedCount, done.CriticalFailedCount));
        Assert.Equal(75, done.Score);                                       // weights: lights 1 (fail), tyres 2, fuel 1 → 3 / 4
        var followUp = Assert.Single(done.FollowUps);
        Assert.Equal((ChecklistFailureActions.CreateWorkOrder, ChecklistFollowUpStatus.Pending), (followUp.Action, followUp.Status));
        var notice = Assert.Single(await engine.NotificationsAsync());
        Assert.Equal(NotificationEventTypes.ChecklistFailed, notice.EventType);
        Assert.Equal(NotificationSeverities.High, notice.Severity);
        Assert.Equal(["dan.driver", "Sam.Supervisor"], notice.RecipientUsers);

        var handled = await engine.Runner.CompleteFollowUpAsync(done.Id, "LIGHTS", "WO-2026-014", PlatformActor.System("system (Maintenance)"), null, default);
        Assert.Equal(("WO-2026-014", ChecklistFollowUpStatus.Done), (handled.FollowUps[0].Reference, handled.FollowUps[0].Status));
        Assert.Empty(await engine.Runs.SearchAsync(new(null, PendingFollowUpsOnly: true)));
    }

    [Fact]
    public async Task Weighted_scoring_passes_at_the_pass_percent_and_not_applicable_counts_neither_way()
    {
        var engine = await CreateAsync(mongo);
        var content = await engine.VehicleContentAsync(ChecklistScoringMethods.Weighted);
        content.Settings.CriticalFailureFails = false;
        content.Sections[1].Items[0].Definition!.AllowNotApplicable = true;
        await engine.PublishAsync("VEH", content);

        // lights fails (weight 1), tyres passes (2), fuel not applicable: 2 / 3 = 66.7% < 75% → Fail
        var first = (await engine.StartAsync(Driver, "VEH", "M-1")).Run;
        var failed = (await engine.Runner.SubmitAsync(first.Id,
            [Answer("lights", "Fail", "Dim"), Answer("tyres", "5"), Answer("fuel", null, notApplicable: true)], null, null, null, Driver, false, null, default)).Run!;
        Assert.Equal((ChecklistResults.Fail, 66.7), (failed.Result, failed.Score));

        // lights fails (1), tyres (2) and fuel (1) pass: 3 / 4 = 75% → Pass, although an item (not critical here) failed
        var second = (await engine.StartAsync(Driver, "VEH", "M-2")).Run;
        var passed = (await engine.Runner.SubmitAsync(second.Id,
            [Answer("lights", "Fail", "Dim"), Answer("tyres", "5"), Answer("fuel", "Half")], null, null, null, Driver, false, null, default)).Run!;
        Assert.Equal((ChecklistResults.Pass, 75.0, 1), (passed.Result, passed.Score, passed.FailedCount));
    }

    [Fact]
    public async Task Only_the_starter_the_assignee_or_a_manager_fills_in_and_stale_saves_are_refused()
    {
        var engine = await CreateAsync(mongo);
        await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        var run = (await engine.StartAsync(Driver, "VEH", assignedTo: "amy.assignee")).Run;

        Assert.Equal(403, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.SaveAnswersAsync(run.Id, [Answer("tyres", "4")], null, Person("other"), false, null, default))).StatusCode);
        await engine.Runner.SaveAnswersAsync(run.Id, [Answer("tyres", "4")], 1, Person("Amy.Assignee"), false, null, default);
        await engine.Runner.SaveAnswersAsync(run.Id, [Answer("fuel", "Low")], null, Person("manager"), true, null, default);
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.SaveAnswersAsync(run.Id, [Answer("tyres", "5")], 1, Driver, false, null, default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.SaveAnswersAsync(run.Id, [Answer("nope", "Pass")], null, Driver, false, null, default))).StatusCode);

        var cancelled = await engine.Runner.CancelAsync(run.Id, "Trip called off", Driver, false, null, default);
        Assert.Equal(ChecklistRunStatus.Cancelled, cancelled.Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() =>
            engine.Runner.SaveAnswersAsync(run.Id, [Answer("tyres", "5")], null, Driver, false, null, default))).StatusCode);
        Assert.True((await engine.StartAsync(Driver, "VEH")).Created);   // the record can have a new one now
    }
}
