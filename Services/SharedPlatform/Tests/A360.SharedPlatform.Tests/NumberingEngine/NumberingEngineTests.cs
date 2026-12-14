using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.NumberingEngine;

public sealed class NumberFormatTemplateTests
{
    [Fact]
    public void A_pattern_renders_dates_context_and_a_padded_counter()
    {
        var local = new DateTime(2026, 12, 11, 10, 0, 0);
        var context = NumberFormatTemplate.ContextValues("WO-{YYYY}-{CTX:site}-{SEQ:5}", new Dictionary<string, string> { ["Site"] = "chn 01" }, null);

        Assert.Equal("WO-2026-CHN01-00042", NumberFormatTemplate.Render("WO-{YYYY}-{CTX:site}-{SEQ:5}", null, 42, local, context));
        Assert.Equal("AST/2612/Q4/7", NumberFormatTemplate.Render("{PREFIX}/{YY}{MM}/Q{Q}/{SEQ}", "AST", 7, local, context));
    }

    [Theory]
    [InlineData("WO-{YYYY}", "{SEQ} exactly once")]
    [InlineData("{SEQ}-{SEQ}", "{SEQ} exactly once")]
    [InlineData("WO-{WEEK}-{SEQ}", "isn't a known token")]
    [InlineData("WO {SEQ}", "Text outside tokens")]
    [InlineData("{CTX:site}-{SEQ}", "default value for {CTX:site}")]
    [InlineData("{PREFIX}-{SEQ}", "give a prefix")]
    [InlineData("WO-{SEQ:30}", "1 to 18 digits")]
    public void Bad_patterns_are_explained(string pattern, string problem) =>
        Assert.Contains(NumberFormatTemplate.Check(pattern, null, null), message => message.Contains(problem));
}

[Collection(MongoCollection.Name)]
public sealed class NumberingEngineTests(MongoFixture mongo)
{
    private static readonly PlatformCaller Caller = new(new PlatformActor("planner", [], [], true, false), null, "c1", "t1");

    private sealed class Harness
    {
        public required IMongoDatabase Database { get; init; }
        public required NumberingService Numbering { get; init; }
        public required NumberFormatRepository Formats { get; init; }
        public required IssuedNumberRepository Issued { get; init; }
        public required NumberedRecordTypeRepository Catalog { get; init; }
        public required AutoNumberingService Auto { get; init; }
        public required NumberingCatalog Modules { get; init; }
        public DateTime Now { get; set; } = new(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);

        public Task<string> NextAsync(string recordType = "Work Order", string? clientId = "c1", Dictionary<string, string>? context = null) =>
            Numbering.NextAsync("Maintenance", recordType, new NumberingDefault("work_order_number", n => $"WO-{n:000}"), clientId, context);

        public async Task<NumberFormat> FormatAsync(string pattern, string? clientId = "c1", string reset = "Never", string? timeZone = null,
            Dictionary<string, string>? defaults = null, bool shared = false, string status = "Active", string recordType = "Work Order")
        {
            var format = new NumberFormat { ClientId = clientId, Status = NumberFormatStatus.Active };
            var errors = await ConfigurableFormatEndpoints.ApplyAsync(format,
                new SaveNumberFormatRequest(null, "Work orders", null, status, "Maintenance", recordType, pattern, null, 1, 1, reset, timeZone, defaults, shared),
                Formats, default);
            Assert.Empty(errors);
            format.Code = "NF-" + Guid.NewGuid().ToString("N")[..6];
            return await Formats.CreateAsync(format);
        }
    }

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        Harness? harness = null;
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database), () => harness!.Now);
        var formats = new NumberFormatRepository(database);
        var issued = new IssuedNumberRepository(database);
        var catalog = new NumberedRecordTypeRepository(database);
        await formats.CreateIndexesAsync();
        await issued.CreateIndexesAsync();
        await catalog.CreateIndexesAsync();
        var modules = new NumberingCatalog(catalog, formats, numbering);
        harness = new Harness
        {
            Database = database, Numbering = numbering, Formats = formats, Issued = issued, Catalog = catalog, Modules = modules,
            Auto = new AutoNumberingService(numbering, issued, modules)
        };
        return harness;
    }

    private static Task AdministrationSequenceAsync(Harness h, string? clientId = "c1") =>
        h.Database.GetCollection<BsonDocument>(NumberingService.SequencesCollection).InsertOneAsync(new BsonDocument
        {
            { "sequence_id", "SEQ-1" }, { "sequence_code", "MNT-WO" }, { "module", "Maintenance" }, { "record_type", "Work Order" }, { "prefix", "MWO" },
            { "separator", "-" }, { "number_length", 4 }, { "start_number", 1 }, { "increment_by", 1 }, { "reset_frequency", "Never" },
            { "status", "Active" }, { "client_id", clientId is null ? BsonNull.Value : clientId }, { "is_deleted", false }
        });

    [Fact]
    public async Task A_format_wins_over_the_Administration_sequence_which_wins_over_the_module_default()
    {
        var h = await HarnessAsync();
        Assert.Equal("WO-001", await h.NextAsync());

        await AdministrationSequenceAsync(h);
        Assert.Equal("MWO-0001", await h.NextAsync());

        var shared = await h.FormatAsync("SH-{SEQ:3}", clientId: null);
        Assert.Equal("SH-001", await h.NextAsync());
        Assert.Equal("SH-002", await h.NextAsync(clientId: "c2")); // a shared format has one counter for every client

        var own = await h.FormatAsync("C1-{YYYY}-{SEQ:4}");
        Assert.Equal("C1-2026-0001", await h.NextAsync());
        Assert.Equal("SH-003", await h.NextAsync(clientId: "c2"));

        own.Status = NumberFormatStatus.Inactive;
        await h.Formats.UpdateAsync(own.Id, own);
        Assert.Equal("SH-004", await h.NextAsync());

        shared.IsDeleted = true;
        await h.Formats.UpdateAsync(shared.Id, shared);
        Assert.Equal("MWO-0002", await h.NextAsync());
    }

    [Fact]
    public async Task A_yearly_format_restarts_in_its_own_time_zone()
    {
        var h = await HarnessAsync();
        await h.FormatAsync("WO-{YYYY}-{SEQ:4}", reset: "Yearly", timeZone: "Asia/Kolkata");
        h.Now = new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc);
        Assert.Equal("WO-2026-0001", await h.NextAsync());
        Assert.Equal("WO-2026-0002", await h.NextAsync());

        h.Now = new DateTime(2026, 12, 31, 18, 31, 0, DateTimeKind.Utc); // 00:01 on 1 January in India
        Assert.Equal("WO-2027-0001", await h.NextAsync());
    }

    [Fact]
    public async Task Each_site_counts_on_its_own_unless_the_counter_is_shared()
    {
        var h = await HarnessAsync();
        await h.FormatAsync("WO-{CTX:site}-{SEQ:3}", defaults: new() { ["site"] = "HQ" });
        Assert.Equal("WO-CHN-001", await h.NextAsync(context: new() { ["site"] = "chn" }));
        Assert.Equal("WO-BLR-001", await h.NextAsync(context: new() { ["site"] = "blr" }));
        Assert.Equal("WO-CHN-002", await h.NextAsync(context: new() { ["site"] = "CHN" }));
        Assert.Equal("WO-HQ-001", await h.NextAsync());

        await h.FormatAsync("INS-{CTX:site}-{SEQ:3}", defaults: new() { ["site"] = "HQ" }, shared: true, recordType: "Inspection");
        Assert.Equal("INS-CHN-001", await h.NextAsync("Inspection", context: new() { ["site"] = "chn" }));
        Assert.Equal("INS-BLR-002", await h.NextAsync("Inspection", context: new() { ["site"] = "blr" }));
    }

    [Fact]
    public async Task Formats_are_checked_before_they_are_saved()
    {
        var h = await HarnessAsync();
        await h.FormatAsync("WO-{SEQ}");

        async Task<Dictionary<string, string[]>> Try(string pattern, string reset = "Never", string status = "Inactive", string? zone = null) =>
            await ConfigurableFormatEndpoints.ApplyAsync(new NumberFormat { ClientId = "c1" },
                new SaveNumberFormatRequest(null, "x", null, status, "Maintenance", "Work Order", pattern, null, 1, 1, reset, zone, null, null), h.Formats, default);

        Assert.Contains("already numbers", (await Try("WO2-{SEQ}", status: "Active"))["Status"][0]);
        Assert.Contains("needs the period", (await Try("WO-{SEQ}", "Yearly"))["Pattern"][0]);
        Assert.Contains("needs the period", (await Try("WO-{YYYY}-{SEQ}", "Monthly"))["Pattern"][0]);
        Assert.Empty(await Try("WO-{YY}{MM}-{SEQ}", "Monthly"));
        Assert.Contains("characters long", (await Try("ABCDEFGHIJ-ABCDEFGHIJ-ABCDEFGHIJ-ABCDEFGHIJ-ABCDEFGHIJ-{SEQ:6}"))["Pattern"][0]);
        Assert.True((await Try("WO-{SEQ}", zone: "Mars/Olympus")).ContainsKey("TimeZone"));
    }

    [Fact]
    public async Task Previews_take_nothing_and_counters_can_be_moved_forward()
    {
        var h = await HarnessAsync();
        var format = await h.FormatAsync("WO-{YYYY}-{SEQ:4}", reset: "Yearly");
        Assert.Equal("WO-2026-0001", (await h.Numbering.PeekFormatAsync(format.ToBsonDocument(), null)).NextNumber);
        Assert.Equal("WO-2026-0001", (await h.Numbering.PeekAsync("Maintenance", "Work Order", "c1", null, null)).NextNumber);
        Assert.Equal("WO-2026-0001", await h.NextAsync());

        var peek = await h.Numbering.PeekFormatAsync(format.ToBsonDocument(), null);
        await h.Formats.SetCounterAsync(peek.CounterName!, 500);
        Assert.Equal("WO-2026-0500", await h.NextAsync());
        Assert.Contains(await h.Formats.CountersAsync(format.Id), c => c.Period == "2026" && c.Value == 500);
    }

    [Fact]
    public async Task Auto_numbering_keeps_a_register_flags_repeats_and_voids_with_a_reason()
    {
        var h = await HarnessAsync();
        var first = await h.Auto.IssueAsync(new IssueNumberCommand("Quality", "Non Conformance Report", "rec-1"), Caller, default);
        Assert.Equal(("NCR-000001", NumberingRule.DefaultSource, false), (first.Issued.Number, first.Issued.Source, first.Repeated));

        var format = await h.FormatAsync("NCR-{SEQ:3}", recordType: "Non Conformance Report");
        format.Module = "Quality";
        await h.Formats.UpdateAsync(format.Id, format);
        var second = await h.Auto.IssueAsync(new IssueNumberCommand("Quality", "Non Conformance Report", "rec-2"), Caller, default);
        Assert.Equal(("NCR-001", NumberingRule.FormatSource), (second.Issued.Number, second.Issued.Source));

        var peek = await h.Numbering.PeekFormatAsync(format.ToBsonDocument(), null);
        await h.Formats.SetCounterAsync(peek.CounterName!, 1);
        var repeat = await h.Auto.IssueAsync(new IssueNumberCommand("Quality", "Non Conformance Report"), Caller, default);
        Assert.True(repeat.Repeated);

        await Assert.ThrowsAsync<PlatformException>(() => h.Auto.VoidAsync(second.Issued.Id, " ", Caller, default));
        var voided = await h.Auto.VoidAsync(second.Issued.Id, "Record cancelled", Caller, default);
        Assert.Equal((IssuedNumberStatus.Voided, "planner"), (voided.Status, voided.VoidedBy));
        Assert.Single(await h.Issued.SearchAsync(new IssuedNumberQuery("c1", Reference: "rec-2")));
        Assert.Empty(await h.Issued.SearchAsync(new IssuedNumberQuery("c2")));
    }

    [Fact]
    public async Task The_catalogue_shows_every_module_with_its_rule_and_next_number()
    {
        var h = await HarnessAsync();
        foreach (var type in BuiltInRecordTypes.All)
        {
            await h.Catalog.RegisterAsync(type.Module, type.RecordType, null, type.Description, type.Example, type.DefaultCounter, "built-in");
        }

        await h.NextAsync();
        await h.NextAsync();
        await h.FormatAsync("PRJ-{YY}-{SEQ:3}", recordType: "Project");
        var project = await h.Formats.SearchAsync("c1", null, "Project", null, null);
        project[0].Module = "WIP / Operations";
        await h.Formats.UpdateAsync(project[0].Id, project[0]);
        await h.Database.GetCollection<BsonDocument>(NumberingService.SequencesCollection).InsertOneAsync(new BsonDocument
        {
            { "sequence_id", "SEQ-9" }, { "sequence_code", "INS" }, { "module", "Inspection" }, { "record_type", "Inspection Report" }, { "prefix", "IR" },
            { "status", "Active" }, { "client_id", "c1" }, { "is_deleted", false }
        });

        var modules = await h.Modules.ModulesAsync("c1", null, default);
        var maintenance = modules.Single(m => m.Module == "Maintenance").Types.Single();
        Assert.Equal((2L, "WO-002", NumberingRule.DefaultSource), (maintenance.IssuedCount, maintenance.LastNumber, maintenance.Source));

        var wip = modules.Single(m => m.Module == "WIP / Operations");
        Assert.Equal(("PRJ-26-001", NumberingRule.FormatSource), (wip.Types.Single(t => t.RecordType == "Project").NextNumber, wip.Types.Single(t => t.RecordType == "Project").Source));
        Assert.Equal(1, wip.WithFormat);

        var inspection = modules.Single(m => m.Module == "Inspection").Types.Single();
        Assert.Equal((NumberingRule.SequenceSource, "IR-0001"), (inspection.Source, inspection.NextNumber));
        Assert.Contains(modules, m => m.Module == "Shared Platform Services" && m.RecordTypes >= 15);
        Assert.Empty((await h.Modules.ModulesAsync("c2", null, default)).Where(m => m.Module == "Inspection"));
    }
}
