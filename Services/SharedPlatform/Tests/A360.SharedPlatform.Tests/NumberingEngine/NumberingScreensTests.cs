using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.IssueExceptionEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.NumberingEngine;

public sealed class NumberingScreenTokenTests
{
    private static readonly DateTime Local = new(2026, 12, 16, 10, 0, 0);

    [Fact]
    public void Screen_tokens_render_with_padding_and_context_synonyms()
    {
        const string pattern = "WO-{SITE}-{####}";
        Assert.Empty(NumberFormatTemplate.Check(pattern, null, null)); // {SITE} needs no default
        var values = NumberFormatTemplate.ContextValues(pattern, new Dictionary<string, string> { ["siteCode"] = "s03" }, null);
        Assert.Equal("WO-S03-000001", NumberFormatTemplate.Render(pattern, null, 1, Local, values, padding: 6));
        Assert.Equal("WO-S03-0042", NumberFormatTemplate.Render(pattern, null, 42, Local, values)); // one digit per #

        var issue = NumberFormatTemplate.ContextValues("ISS-{WH}-{#####}", new Dictionary<string, string> { ["warehouse"] = "ma1" }, null);
        Assert.Equal("ISS-MA1-07521", NumberFormatTemplate.Render("ISS-{WH}-{#####}", null, 7521, Local, issue));
        Assert.Equal("INSP-202612-00398", NumberFormatTemplate.Render("INSP-{YYYYMM}-{#####}", null, 398, Local, issue));
        Assert.Equal("VIS-20261216-0064", NumberFormatTemplate.Render("VIS-{YYYYMMDD}-{####}", null, 64, Local, issue));
        Assert.Equal(6, NumberFormatTemplate.SequenceDigits("MOD-{YYYY}-{######}"));
    }

    [Fact]
    public void The_sequence_scope_decides_which_context_splits_the_counter()
    {
        var context = new Dictionary<string, string> { ["site"] = "S03", ["dept"] = "MNT" };
        Assert.Equal("numbering-format:f1:2026", NumberFormatTemplate.CounterName("f1", "2026", context, false, NumberFormatTemplate.Scopes.KeysOf("Global")));
        Assert.Equal("numbering-format:f1:site=S03", NumberFormatTemplate.CounterName("f1", null, context, false, NumberFormatTemplate.Scopes.KeysOf("By Site")));
        Assert.Equal("numbering-format:f1:dept=MNT|site=S03", NumberFormatTemplate.CounterName("f1", null, context, false));
    }

    [Theory]
    [InlineData("{####}-{SEQ}", "exactly once")]
    [InlineData("WO-{SITE:x}-{####}", "takes no argument")]
    public void Bad_screen_patterns_are_explained(string pattern, string problem) =>
        Assert.Contains(NumberFormatTemplate.Check(pattern, null, null), message => message.Contains(problem));

    [Fact]
    public void Builder_segments_round_trip()
    {
        var segments = FormatSegments.Parse("WO-{SITE}-{YYYY}-{######}");
        Assert.Equal(["Text", "Token", "Text", "Token", "Text", "Sequence"], segments.Select(s => s.Type));
        Assert.Equal("Site Code", segments[1].Label);
        Assert.Equal("WO-{SITE}-{YYYY}-{######}", FormatSegments.Build(segments.Select(s => new FormatSegment(s.Type, s.Value))));
        Assert.Equal("GR-{YYYY}-{#####}", FormatSegments.Build([new("Text", "GR-"), new("Token", "YYYY"), new("Text", "-"), new("Sequence", "5")]));
    }

    [Theory]
    [InlineData("Work Order No.", "Work Order")]
    [InlineData("Employee ID", "Employee")]
    [InlineData("Access Card Number", "Access Card")]
    [InlineData("Goods Return", "Goods Return")]
    public void The_entity_comes_from_the_rule_name(string name, string entity) => Assert.Equal(entity, NumberingText.EntityFromName(name));
}

[Collection(MongoCollection.Name)]
public sealed class NumberingScreensTests(MongoFixture mongo)
{
    private static readonly PlatformCaller Caller = new(new PlatformActor("planner", [], [], true, false), null, "c1", "t1");

    private sealed record Harness(
        IMongoDatabase Database, NumberingService Numbering, NumberFormatRepository Formats, NumberedRecordTypeRepository Catalog, NumberFormatCommands Commands,
        NumberingCatalog Modules)
    {
        public Task<string> NextAsync(string recordType = "Work Order", Dictionary<string, string>? context = null) =>
            Numbering.NextAsync("Maintenance", recordType, new NumberingDefault("work_order_number", n => $"WO-{n:000}"), "c1", context);
    }

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database), () => new DateTime(2026, 12, 16, 5, 0, 0, DateTimeKind.Utc));
        var formats = new NumberFormatRepository(database);
        var catalog = new NumberedRecordTypeRepository(database);
        await formats.CreateIndexesAsync();
        await catalog.CreateIndexesAsync();
        return new Harness(database, numbering, formats, catalog, new NumberFormatCommands(formats, new NumberingNumbers(numbering), new NullEventLogger()),
            new NumberingCatalog(catalog, formats, numbering));
    }

    private static NumberingRuleRequest Rule(
        string name = "Work Order No.", string format = "WO-{SITE}-{YYYY}-{####}", string reset = "Yearly", string? scope = "By Site", string? status = null) =>
        new(name, "Maintenance", null, format, null, "S03", status, 1, 6, reset, scope);

    [Fact]
    public async Task A_rule_from_the_screen_numbers_the_module_per_site_with_padding()
    {
        var h = await HarnessAsync();
        var saved = await h.Commands.CreateAsync(Rule().ToSave(), Caller, default);
        Assert.Empty(saved.Errors);
        Assert.Equal(("Work Order", NumberFormatStatus.Active, 6, "By Site"), (saved.Format!.RecordType, saved.Format.Status, saved.Format.PaddingLength, saved.Format.SequenceScope));

        Assert.Equal("WO-S03-2026-000001", await h.NextAsync()); // the rule's site code when the module passes none
        Assert.Equal("WO-CHN-2026-000001", await h.NextAsync(context: new() { ["site"] = "chn" }));
        Assert.Equal("WO-S03-2026-000002", await h.NextAsync(context: new() { ["siteCode"] = "S03", ["dept"] = "MNT" })); // dept doesn't split a By Site counter

        var view = NumberingViews.Rule(saved.Format, null);
        Assert.Equal("WO-S03-2026-000001", view.FormatPreview);
        Assert.EndsWith("WO-S03-2026-999999", view.ExampleOutput);
    }

    [Fact]
    public async Task A_global_rule_counts_once_for_every_site()
    {
        var h = await HarnessAsync();
        Assert.Empty((await h.Commands.CreateAsync(Rule(scope: "Global").ToSave(), Caller, default)).Errors);
        Assert.Equal("WO-CHN-2026-000001", await h.NextAsync(context: new() { ["site"] = "chn" }));
        Assert.Equal("WO-BLR-2026-000002", await h.NextAsync(context: new() { ["site"] = "blr" }));
    }

    [Fact]
    public async Task Rules_that_would_repeat_numbers_are_refused()
    {
        var h = await HarnessAsync();
        Assert.Contains("needs {SITE}", (await h.Commands.CreateAsync(Rule(format: "WO-{YYYY}-{####}").ToSave(), Caller, default)).Errors["SequenceScope"][0]);
        Assert.Contains("needs the period", (await h.Commands.CreateAsync(Rule(format: "WO-{SITE}-{####}").ToSave(), Caller, default)).Errors["Pattern"][0]);
        Assert.Empty((await h.Commands.CreateAsync(Rule(format: "WO-{SITE}-{####}", reset: "Never").ToSave(), Caller, default)).Errors);
        Assert.Contains("needs the period", (await h.Commands.CreateAsync(Rule(format: "INSP-{YYYY}-{####}", reset: "Monthly", scope: "Global").ToSave(), Caller, default)).Errors["Pattern"][0]);
        Assert.Empty((await h.Commands.CreateAsync(Rule("Inspection No.", "INSP-{YYYYMM}-{####}", "Monthly", "Global").ToSave(), Caller, default)).Errors);
    }

    [Fact]
    public async Task Duplicate_deactivate_activate_and_edit_keep_one_active_rule()
    {
        var h = await HarnessAsync();
        var first = (await h.Commands.CreateAsync(Rule().ToSave(), Caller, default)).Format!;

        var second = (await h.Commands.CreateAsync(Rule(format: "MWO-{SITE}-{YY}-{####}").ToSave(), Caller, default)).Format!;
        Assert.Equal(NumberFormatStatus.Inactive, second.Status); // left out: inactive while another rule numbers Work Order

        var copy = (await h.Commands.DuplicateAsync(first.Id, null, null, null, Caller, default)).Format!;
        Assert.Equal(("Work Order No. (Copy)", NumberFormatStatus.Inactive, first.Pattern), (copy.Name, copy.Status, copy.Pattern));
        Assert.NotEqual(first.Code, copy.Code);

        await Assert.ThrowsAsync<PlatformException>(() => h.Commands.SetStatusAsync(second.Id, NumberFormatStatus.Active, Caller, default));
        await h.Commands.SetStatusAsync(first.Id, NumberFormatStatus.Inactive, Caller, default);
        await h.Commands.SetStatusAsync(second.Id, NumberFormatStatus.Active, Caller, default);
        Assert.Equal("MWO-S03-26-000001", await h.NextAsync());

        // An edit changes only what it names.
        var edited = (await h.Commands.UpdateAsync(second.Id, new NumberingRuleRequest(null, null, null, null, null, null, null, null, 4, null, null).ToSave(), Caller, default)).Format!;
        Assert.Equal(("MWO-{SITE}-{YY}-{####}", 4, "By Site", "S03"), (edited.Pattern, edited.PaddingLength, edited.SequenceScope, edited.ContextDefaults["site"]));
        Assert.Equal("MWO-S03-26-0002", await h.NextAsync());

        Assert.NotNull(await h.Commands.DeleteAsync(second.Id, Caller, default));
        Assert.Equal("WO-001", await h.NextAsync()); // no active rule: the module's own default
    }

    [Fact]
    public async Task Create_format_starts_blank_or_from_another_format()
    {
        var h = await HarnessAsync();
        var blank = (await h.Commands.CreateAsync(new SaveNumberFormatRequest(null, "Goods Receipt No.", null, null, "Inventory", null, null, null, null, null, null, null, null, null),
            Caller, default)).Format!;
        Assert.Equal(("Goods Receipt", NumberFormatCommands.BlankPattern), (blank.RecordType, blank.Pattern));

        var source = (await h.Commands.CreateAsync(Rule().ToSave(), Caller, default)).Format!;
        var started = (await h.Commands.CreateAsync(new SaveNumberFormatRequest(null, "Service Request No.", null, null, "Maintenance", null, null, null, null, null, null, null,
            null, null, StartFrom: source.Id), Caller, default)).Format!;
        Assert.Equal(("Service Request", source.Pattern, 6, "Yearly", "S03"), (started.RecordType, started.Pattern, started.PaddingLength, started.ResetFrequency, started.ContextDefaults["site"]));
    }

    [Fact]
    public async Task Module_configuration_shows_active_inactive_and_pending_entities()
    {
        var h = await HarnessAsync();
        await h.Catalog.RegisterAsync("Inventory", "Goods Return", "c1", "Goods returns", null, null, "test");
        var rule = (await h.Commands.CreateAsync(Rule().ToSave(), Caller, default)).Format!;
        await h.Commands.CreateAsync(new NumberingRuleRequest("Inspection No.", "Inspection", null, "INSP-{SITE}-{#####}", null, "S03", "Inactive", 1, 6, "Never", "By Site").ToSave(),
            Caller, default);

        var rows = await ModuleConfigurationEndpoints.RowsAsync("c1", h.Modules, h.Formats, h.Numbering, default);
        var workOrder = rows.Single(r => r.Entity == "Work Order");
        Assert.Equal((rule.Id, "Active", "WO-S03-2026-000001", 6, "Work Order (Maintenance)"), (workOrder.Id, workOrder.Status, workOrder.NextNumber, workOrder.Sequence, workOrder.ModuleEntity));
        Assert.Equal("Inactive", rows.Single(r => r.Entity == "Inspection").Status);
        Assert.Equal(("Pending", NumberingRule.DefaultSource), (rows.Single(r => r.Entity == "Goods Return").Status, rows.Single(r => r.Entity == "Goods Return").Source));
    }
}
