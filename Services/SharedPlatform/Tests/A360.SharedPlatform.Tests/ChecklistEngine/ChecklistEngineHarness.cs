using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.ChecklistEngine;

/// <summary>The Checklist Engine over a fresh database, with a clock the test moves.</summary>
public sealed class ChecklistEngineHarness
{
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required ChecklistItemRepository Library { get; init; }
    public required ChecklistTemplateRepository Templates { get; init; }
    public required ChecklistTemplateVersionRepository Versions { get; init; }
    public required ChecklistBindingRepository Bindings { get; init; }
    public required ChecklistRunRepository Runs { get; init; }
    public required ChecklistRunner Runner { get; init; }
    public required ChecklistCategoryRepository Categories { get; init; }
    public required ChecklistNumbers Numbers { get; init; }

    public static async Task<ChecklistEngineHarness> CreateAsync(MongoFixture mongo, ChecklistEngineSettings? settings = null)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var library = new ChecklistItemRepository(database);
        var templates = new ChecklistTemplateRepository(database);
        var versions = new ChecklistTemplateVersionRepository(database);
        var bindings = new ChecklistBindingRepository(database);
        var runs = new ChecklistRunRepository(database);
        await library.CreateIndexesAsync();
        await templates.CreateIndexesAsync();
        await versions.CreateIndexesAsync();
        await bindings.CreateIndexesAsync();
        await runs.CreateIndexesAsync();
        var categories = new ChecklistCategoryRepository(database);
        await categories.CreateIndexesAsync();
        foreach (var name in new[] { MongoOutbox.CollectionName, MongoSequenceGenerator.CollectionName })
        {
            await database.CreateCollectionAsync(name);
        }

        var notifier = new ChecklistNotifier(new MongoOutbox(database, "SharedPlatform", clock), settings ?? new ChecklistEngineSettings());
        var numbers = new ChecklistNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        return new ChecklistEngineHarness
        {
            Database = database, Clock = clock, Library = library, Templates = templates, Versions = versions, Bindings = bindings, Runs = runs, Categories = categories, Numbers = numbers,
            Runner = new ChecklistRunner(mongo.Client, templates, versions, bindings, runs, numbers, notifier, clock)
        };
    }

    public async Task<ChecklistItem> LibraryItemAsync(string code, ChecklistItemDefinition definition) =>
        await Library.CreateAsync(new ChecklistItem { Code = code, Status = ChecklistItemStatus.Active, Definition = ChecklistItemRules.Normalize(definition) });

    /// <summary>Composes the content (copying library items), checks it and saves it as a new published version (as POST .../publish does).</summary>
    public async Task<ChecklistTemplate> PublishAsync(string code, ChecklistTemplateContent content, params string[] modules)
    {
        Assert.Empty(await ChecklistTemplateContentRules.ComposeAsync(content, Library, null, false, default));
        Assert.DoesNotContain(ChecklistTemplateContentRules.Validate(content), i => i.Severity == ChecklistTemplateIssue.Error);
        var template = await Templates.GetByCodeAsync(code, null)
                       ?? await Templates.CreateAsync(new ChecklistTemplate { Code = code, Name = $"{code} checklist", Modules = [.. modules], Status = ChecklistTemplateStatus.Draft });
        var version = new ChecklistTemplateVersion
        {
            TemplateId = template.Id, Code = code, Name = template.Name, Version = template.LatestVersion + 1,
            Content = ChecklistTemplateContentRules.Copy(content), PublishedAt = Clock.Now
        };
        await Versions.CreateAsync(version);
        template.Draft = content;
        template.LatestVersion = version.Version;
        template.PublishedVersion = version.Version;
        template.PublishedAt = Clock.Now;
        template.Status = ChecklistTemplateStatus.Published;
        await Templates.UpdateAsync(template.Id, template);
        return template;
    }

    public async Task<ChecklistBinding> LinkAsync(string module, string context, string? assetCategory, ChecklistTemplate template) =>
        await Bindings.CreateAsync(new ChecklistBinding
        {
            Module = module, Context = context, AssetCategory = assetCategory, TemplateId = template.Id, TemplateCode = template.Code, Active = true
        });

    public Task<StartChecklistResult> StartAsync(PlatformActor by, string? templateCode = null, string? sourceId = "MOV-1", string module = "Movement & Custody",
        string? context = "Check-Out", string? category = null, string? assignedTo = null) =>
        Runner.StartAsync(new StartChecklistCommand(templateCode, module, context, category, "Asset Movement", sourceId, sourceId, "A-1", "DRL-1", null, null,
            assignedTo, null, null, null, null), by, default);

    public async Task<List<NotificationEvent>> NotificationsAsync() =>
        (await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == PlatformNotifications.MessageType).ToListAsync())
        .Select(m => m.PayloadAs<NotificationEvent>()).ToList();

    public static PlatformActor Person(string name, params string[] roles) => new(name, [name.ToLowerInvariant()], roles, false, false);

    public static ChecklistAnswer Answer(string key, string? answer, string? remarks = null, bool notApplicable = false, params string[] attachments) =>
        new(key, answer, notApplicable, remarks, attachments.Length == 0 ? null : [.. attachments]);

    public static ChecklistItemDefinition Def(string text, string type = ChecklistResponseTypes.PassFail, bool critical = false, double weight = 1,
        string failureAction = ChecklistFailureActions.None, bool required = true) =>
        new() { Text = text, ResponseType = type, Critical = critical, Weight = weight, FailureAction = failureAction, Required = required };

    /// <summary>A vehicle pre-use check: lights (critical, work order on failure), tyre depth 1.6–10 mm, fuel level choice, notes (optional).</summary>
    public async Task<ChecklistTemplateContent> VehicleContentAsync(string scoring = ChecklistScoringMethods.None)
    {
        var lights = await LibraryItemAsync("LIGHTS", Def("Lights work", critical: true, failureAction: ChecklistFailureActions.CreateWorkOrder));
        return new ChecklistTemplateContent
        {
            Settings = new ChecklistSettings { ScoringMethod = scoring, PassPercent = 75 },
            Sections =
            [
                new ChecklistSection
                {
                    Key = "safety", Title = "Safety",
                    Items =
                    [
                        new ChecklistTemplateItem { LibraryItemId = lights.Id },
                        new ChecklistTemplateItem
                        {
                            Key = "tyres",
                            Definition = new ChecklistItemDefinition { Text = "Tyre tread (mm)", ResponseType = ChecklistResponseTypes.Numeric, MinValue = 1.6m, MaxValue = 10, Weight = 2 }
                        }
                    ]
                },
                new ChecklistSection
                {
                    Key = "general", Title = "General",
                    Items =
                    [
                        new ChecklistTemplateItem
                        {
                            Key = "fuel",
                            Definition = new ChecklistItemDefinition
                            {
                                Text = "Fuel level", ResponseType = ChecklistResponseTypes.Choice, Options = ["Full", "Half", "Low"], PassOptions = ["Full", "Half"]
                            }
                        },
                        new ChecklistTemplateItem { Key = "notes", Definition = Def("Notes", ChecklistResponseTypes.Text, required: false) }
                    ]
                }
            ]
        };
    }
}
