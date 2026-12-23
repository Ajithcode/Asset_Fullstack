using A360.SharedPlatform.Tests.Infrastructure;

namespace A360.SharedPlatform.Tests.ChecklistEngine;

/// <summary>Item types, input configuration and the "Shown as" text of the Checklist Items screen.</summary>
public sealed class ChecklistItemInputTests
{
    [Theory]
    [InlineData("Single Select", ChecklistResponseTypes.Choice)]
    [InlineData("singleselect", ChecklistResponseTypes.Choice)]
    [InlineData("Yes/No", ChecklistResponseTypes.YesNo)]
    [InlineData("Numeric", ChecklistResponseTypes.Numeric)]
    [InlineData("Attachment", ChecklistResponseTypes.Attachment)]
    [InlineData("Choice", ChecklistResponseTypes.Choice)]
    [InlineData("Dropdown list", null)]
    public void Screen_item_types_map_to_response_types(string itemType, string? responseType) =>
        Assert.Equal(responseType, ChecklistItemTypes.ResponseTypeOf(itemType));

    [Fact]
    public void Input_type_labels_read_like_the_screen()
    {
        static string Label(ChecklistItemDefinition d) => ChecklistItemRules.InputTypeLabel(ChecklistItemRules.Normalize(d));

        Assert.Equal("Number (0 – 20 bar)", Label(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Numeric, MinValue = 0, MaxValue = 20, Unit = "bar" }));
        Assert.Equal("Dropdown (Normal / Abnormal)", Label(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Choice, Options = ["Normal", "Abnormal"] }));
        Assert.Equal("File (Image / PDF)", Label(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Attachment, FileTypes = ["image", "pdf"] }));
        Assert.Equal("Multiline Text (≤ 500 chars)", Label(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Text, Multiline = true, MaxLength = 500 }));
        Assert.Equal("Digital Signature", Label(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Signature }));
    }

    [Fact]
    public void Whole_numbers_text_length_and_attachments_are_enforced()
    {
        var integer = ChecklistItemRules.Normalize(new() { Text = "Count", ResponseType = ChecklistResponseTypes.Numeric, DataType = "integer", MinValue = 0, MaxValue = 5 });
        Assert.Equal(ChecklistDataTypes.Integer, integer.DataType);
        Assert.Equal(("3", ChecklistItemOutcomes.Pass), ChecklistItemRules.Judge(integer, "3", false, []));
        Assert.Throws<PlatformException>(() => ChecklistItemRules.Judge(integer, "2.5", false, []));

        var text = ChecklistItemRules.Normalize(new() { Text = "Remarks", ResponseType = ChecklistResponseTypes.Text, MaxLength = 5 });
        Assert.Throws<PlatformException>(() => ChecklistItemRules.Judge(text, "too long", false, []));

        var file = ChecklistItemRules.Normalize(new() { Text = "Report", ResponseType = ChecklistResponseTypes.Attachment, FileTypes = ["PDF"] });
        Assert.Equal((null, ChecklistItemOutcomes.Recorded), ChecklistItemRules.Judge(file, null, false, ["media-1"]));
        Assert.Contains("File types", string.Join(" ", ChecklistItemRules.Validate(
            ChecklistItemRules.Normalize(new() { Text = "Q", ResponseType = ChecklistResponseTypes.Attachment, FileTypes = ["Video"] }))));
    }

    [Theory]
    [InlineData("1.0", "v1.0")]
    [InlineData("V2.3", "v2.3")]
    [InlineData("v1", "v1")]
    [InlineData("one", null)]
    public void Version_labels_are_normalized(string input, string? expected) => Assert.Equal(expected, ChecklistTemplateFigures.NormalizeLabel(input));

    [Fact]
    public void Template_status_follows_the_screen_names()
    {
        var draft = new ChecklistTemplate { Status = ChecklistTemplateStatus.Draft };
        Assert.Equal(ChecklistTemplateStatus.Published, ChecklistTemplateEndpoints.TargetStatus(draft, "Active", out _));
        Assert.Equal(ChecklistTemplateStatus.Archived, ChecklistTemplateEndpoints.TargetStatus(draft, "inactive", out _));

        var published = new ChecklistTemplate { Status = ChecklistTemplateStatus.Published, PublishedVersion = 1 };
        ChecklistTemplateEndpoints.TargetStatus(published, "Draft", out var error);
        Assert.NotNull(error);
        Assert.Equal("v1.1", ChecklistTemplateFigures.NextMinor("v1.0"));
        Assert.Equal("v2.1", ChecklistTemplateFigures.NextMinor("v2"));
    }
}

/// <summary>Checklist Items, Templates and Categories saved the way the screens send them.</summary>
[Collection(MongoCollection.Name)]
public sealed class ChecklistScreenTests(MongoFixture mongo)
{
    private static readonly PlatformCaller Caller = new(new PlatformActor("admin", [], [], true, false), null, "c1", "t1");

    private static readonly ChecklistEngineSettings Settings = new();

    private async Task<ChecklistEngineHarness> EngineAsync()
    {
        var engine = await ChecklistEngineHarness.CreateAsync(mongo);
        await engine.Categories.SeedSharedAsync(Settings.DefaultCategories.Select(c => (c, $"{c} checklists")));
        return engine;
    }

    [Fact]
    public async Task An_item_is_saved_from_the_form_fields()
    {
        var engine = await EngineAsync();
        var item = new ChecklistItem { ClientId = "c1" };
        var errors = await ChecklistItemEndpoints.ApplyAsync(item, new SaveChecklistItemRequest(
            null, "maintenance", null, null, null, null, Name: "Hydraulic pressure", ItemType: "Numeric", Mandatory: true, Active: false,
            Description: "Read the gauge", InputConfiguration: new ChecklistInputConfiguration(DataType: "Number", MinValue: 0, MaxValue: 100, Unit: "bar")),
            true, engine.Library, engine.Categories, Caller, default);

        Assert.Empty(errors);
        Assert.Equal("Maintenance", item.Category);                 // spelled as the category
        Assert.Equal(ChecklistItemStatus.Inactive, item.Status);
        Assert.Equal(ChecklistResponseTypes.Numeric, item.Definition.ResponseType);
        Assert.True(item.Definition.Required);
        Assert.Equal("Read the gauge", item.Definition.HelpText);
        Assert.Equal("Number (0 – 100 bar)", ChecklistItemResponse.From(item).InputType);

        // An update that only changes the name keeps the rest.
        Assert.Empty(await ChecklistItemEndpoints.ApplyAsync(item, new SaveChecklistItemRequest(null, null, null, null, null, null, Name: "Pump pressure"),
            false, engine.Library, engine.Categories, Caller, default));
        Assert.Equal(("Pump pressure", 100m, "Maintenance"), (item.Definition.Text, item.Definition.MaxValue!.Value, item.Category!));
    }

    [Fact]
    public async Task An_item_needs_a_known_category_and_a_valid_type()
    {
        var engine = await EngineAsync();
        var errors = await ChecklistItemEndpoints.ApplyAsync(new ChecklistItem(), new SaveChecklistItemRequest(
            null, "Gardening", null, null, null, null, Name: "Q", ItemType: "Slider"), true, engine.Library, engine.Categories, Caller, default);
        Assert.Contains("Category", errors.Keys);
        Assert.Contains("ItemType", errors.Keys);

        errors = await ChecklistItemEndpoints.ApplyAsync(new ChecklistItem(), new SaveChecklistItemRequest(
            null, null, null, null, null, null, ItemType: "Yes / No"), true, engine.Library, engine.Categories, Caller, default);
        Assert.Contains("Category", errors.Keys);
        Assert.Contains("Item Name is required", string.Join(" ", errors["Definition"]));
    }

    [Fact]
    public async Task Item_codes_are_previewed_then_taken_and_pages_count_usage()
    {
        var engine = await EngineAsync();
        Assert.Equal("ITM-000001", await engine.Numbers.NextItemCodeAsync("c1", default));
        Assert.Equal("ITM-000001", await engine.Numbers.ItemAsync("c1", default));
        Assert.Equal("ITM-000002", await engine.Numbers.NextItemCodeAsync("c1", default));
        Assert.Equal("CHK-00001", await engine.Numbers.NextTemplateCodeAsync("c1", default));

        var a = await engine.LibraryItemAsync("A", new() { Text = "Lights", ResponseType = ChecklistResponseTypes.YesNo });
        await engine.LibraryItemAsync("B", new() { Text = "Tyres", ResponseType = ChecklistResponseTypes.Numeric, Required = false });
        await engine.LibraryItemAsync("C", new() { Text = "Notes", ResponseType = ChecklistResponseTypes.Text });
        await engine.PublishAsync("VEH", new ChecklistTemplateContent
        {
            Sections = [new ChecklistSection { Title = "General", Items = [new ChecklistTemplateItem { LibraryItemId = a.Id }] }]
        });

        var (page, total) = await engine.Library.PageAsync(new ChecklistItemQuery(null), 2, 2);
        Assert.Equal(3, total);
        Assert.Equal("C", Assert.Single(page).Code);
        Assert.Equal(1, (await engine.Library.PageAsync(new ChecklistItemQuery(null, Mandatory: false), 1, 10)).Total);
        Assert.Equal(new Dictionary<string, int> { [a.Id] = 1 }, await engine.Templates.ItemUsageAsync(null));
    }

    [Fact]
    public async Task A_template_is_created_from_the_form_and_needs_items_to_be_active()
    {
        var engine = await EngineAsync();
        var template = new ChecklistTemplate { ClientId = "c1", Draft = new ChecklistTemplateContent { Sections = [new ChecklistSection { Key = "s1", Title = "General" }] } };
        var apply = new ChecklistTemplateEndpoints.TemplateApplyContext(engine.Templates, engine.Versions, engine.Library, engine.Categories, Settings, Caller, true);

        var errors = await ChecklistTemplateEndpoints.ApplyAsync(template, new SaveChecklistTemplateRequest(
            null, "Pump check", null, null, ["Maintenance", "Mars"], null, null, Version: "one", NumberOfItems: 0), apply, default);
        Assert.Equal(["ApplicableTo", "Category", "Modules", "NumberOfItems", "Version"], errors.Keys.Order());

        errors = await ChecklistTemplateEndpoints.ApplyAsync(template, new SaveChecklistTemplateRequest(
            null, "Pump check", "Weekly pump check", "Safety", ["maintenance", "iot"], null, null, ApplicableTo: "asset", Version: "1.0",
            Frequency: "daily", NumberOfItems: 10), apply, default);
        Assert.Empty(errors);
        Assert.Equal(("Safety", "Asset", "Daily", "v1.0", 10), (template.Category!, template.ApplicableTo!, template.Frequency!, template.VersionLabel!, template.PlannedItemCount!.Value));
        Assert.Equal(["Maintenance", "IoT"], template.Modules);

        var summary = ChecklistTemplateSummary.From(template, 3);
        Assert.Equal(("Draft", 10, "v1.0", 3), (summary.DisplayStatus, summary.ItemCount, summary.Version, summary.Assignments));
    }

    [Fact]
    public async Task Categories_are_counted_renamed_and_unique()
    {
        var engine = await EngineAsync();
        Assert.Equal(0, await engine.Categories.SeedSharedAsync([("Safety", "again")]));   // already there
        var own = new ChecklistCategory { ClientId = "c1" };
        Assert.Empty(await ChecklistCategoryEndpoints.ApplyAsync(own, new SaveChecklistCategoryRequest("Electrical", "Panels and wiring"), engine.Categories, "c1", default));
        await engine.Categories.CreateAsync(own);
        Assert.Contains("Name", (await ChecklistCategoryEndpoints.ApplyAsync(new ChecklistCategory(), new SaveChecklistCategoryRequest("electrical", null), engine.Categories, "c1", default)).Keys);

        await engine.Templates.CreateAsync(new ChecklistTemplate { Code = "T1", Name = "One", ClientId = "c1", Category = "Electrical", Status = ChecklistTemplateStatus.Published, PlannedItemCount = 4 });
        await engine.Templates.CreateAsync(new ChecklistTemplate { Code = "T2", Name = "Two", ClientId = "c1", Category = "electrical", Status = ChecklistTemplateStatus.Draft });
        await engine.Library.CreateAsync(new ChecklistItem { Code = "I1", ClientId = "c1", Category = "Electrical", Definition = new() { Text = "Q" } });

        var usage = await ChecklistCategoryUsage.LoadAsync(engine.Templates, engine.Library, engine.Bindings, "c1", default);
        var counted = usage.Response(own);
        Assert.Equal((2, 1, 4, 1), (counted.Templates, counted.Active, counted.Items, counted.LibraryItems));
        Assert.Equal(13, (await engine.Categories.SearchAsync("c1", null, null)).Count);   // 12 shared + 1 own

        await engine.Templates.RenameCategoryAsync("Electrical", "Electrical Safety", "c1");
        await engine.Library.RenameCategoryAsync("Electrical", "Electrical Safety", "c1");
        Assert.Equal(2, await engine.Templates.CountInCategoryAsync("Electrical Safety", "c1"));
        Assert.Equal(1, await engine.Library.CountInCategoryAsync("Electrical Safety", "c1"));
    }

    [Fact]
    public async Task Usage_counts_checklists_per_module_and_month_and_shows_the_next_due_date()
    {
        var engine = await EngineAsync();
        var template = await engine.PublishAsync("VEH", await engine.VehicleContentAsync());
        await engine.LinkAsync("Maintenance", "Work Order Close", null, template);
        await engine.LinkAsync("Maintenance", "Work Order Close", "Vehicle", template);
        Task<ChecklistRun> Run(string? module, string? category, DateTime started, DateTime? due, string status = ChecklistRunStatus.InProgress) =>
            engine.Runs.CreateAsync(new ChecklistRun
            {
                Number = Guid.NewGuid().ToString(), TemplateId = template.Id, TemplateCode = "VEH", TemplateName = "V", SourceModule = module, Context = "work order close",
                AssetCategory = category, StartedAt = started, DueAt = due, Status = status, ClientId = "c1"
            });
        var (nov, dec) = (new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        await Run("Maintenance", "Vehicle", nov, dec.AddDays(9));
        await Run("Maintenance", "Vehicle", dec, dec.AddDays(5));
        await Run("Maintenance", "Pump", dec, dec.AddDays(7));
        await Run(null, null, dec, null, ChecklistRunStatus.Completed);
        await Run("Maintenance", "Vehicle", dec, dec, ChecklistRunStatus.Cancelled);

        Assert.Equal(
            [(null, 12, 1), ("Maintenance", 11, 1), ("Maintenance", 12, 2)],
            (await engine.Runs.CountByModuleAndMonthAsync("c1")).Select(u => (u.Module, u.Month, u.Count)).OrderBy(u => u.Module).ThenBy(u => u.Month));
        Assert.Empty(await engine.Runs.CountByModuleAndMonthAsync("other"));

        var usage = await ChecklistTemplateActivityEndpoints.UsageRowsAsync(template, "c1", engine.Bindings, engine.Runs, default);
        Assert.Equal([(null, dec.AddDays(7)), ("Vehicle", dec.AddDays(5))], usage.Select(u => (u.AssetCategory, u.NextDue!.Value)).OrderBy(u => u.AssetCategory));

        var version = Assert.Single(await engine.Versions.ListWithoutContentAsync([template.Id]));
        Assert.Equal((1, 0), (version.Version, version.Content.Sections.Count));
    }

    [Theory]
    [InlineData("Created", "CHK-1 Pump", "Template created")]
    [InlineData("Created", "CHK-2 Pump (copy) (from CHK-1)", "Duplicated from CHK-1")]
    [InlineData("Updated", "CHK-1 Pump (weekly)", "Template details updated")]
    [InlineData("Updated", "CHK-1 Pump (reusable in Maintenance, IoT)", "Reusable in Maintenance, IoT")]
    [InlineData("Published", "CHK-1 Pump v2.0", "Published v2.0")]
    public void Template_history_reads_like_the_screen(string action, string entityName, string text) =>
        Assert.Equal(text, ChecklistTemplateActivityEndpoints.HistoryText(action, entityName));

    [Fact]
    public async Task Module_mappings_list_mapped_templates()
    {
        var engine = await EngineAsync();
        await engine.Templates.CreateAsync(new ChecklistTemplate { Code = "CHK-00001", Name = "Equipment Maintenance", ClientId = "c1", Modules = ["Maintenance", "IoT"], Category = "Maintenance" });
        await engine.Templates.CreateAsync(new ChecklistTemplate { Code = "CHK-00002", Name = "General", ClientId = "c1" });

        Assert.Equal("CHK-00001", Assert.Single(await engine.Templates.MappingsAsync("c1", null, null, null, null, false)).Code);
        Assert.Equal(2, (await engine.Templates.MappingsAsync("c1", null, null, null, null, true)).Count);
        Assert.Single(await engine.Templates.MappingsAsync("c1", "iot", null, null, null, false));
        Assert.Empty(await engine.Templates.MappingsAsync("c1", "Audit", null, null, null, false));
    }
}
