using System.IO.Compression;
using System.Text;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.IssueExceptionEngine;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.DocumentEngine;

/// <summary>What the Document Engine screens added: metadata and index, retention, audit trail, settings, drafts, versions put away or deleted, link status, record picker.</summary>
[Collection(MongoCollection.Name)]
public sealed class DocumentGovernanceTests(MongoFixture mongo)
{
    private static readonly IssueActor Boss = new("boss", true);
    private static readonly IssueActor Ed = new("ed", false, A360Actions.View, A360Actions.Create, A360Actions.Edit);
    private static readonly IssueActor Vi = new("vi", false, A360Actions.View);

    private static PlatformCaller Caller(IssueActor a) => PlatformAccess.CallerAsync(Http, a, a, default).Result!;

    private static HttpContext Http => new DefaultHttpContext();

    /// <summary>The services of one request (settings and policies are read once per request).</summary>
    private sealed class Services
    {
        public Services(IMongoClient client, IMongoDatabase database)
        {
            Database = database;
            Documents = new(database); VersionStore = new(database); LinkStore = new(database); Activity = new(database); Folders = new(database);
            Fields = new(database); Retention = new(database); Options = new(database); Files = new(database);
            Records = new(Documents, Activity, new DocumentGroupAccess(new(database), new(database), LinkStore));
            Governance = new(Fields, Retention, Options, Documents, Settings);
            Storage = new(client, Records, VersionStore, LinkStore, Files, new DocumentNumbers(new NumberingService(database, new MongoSequenceGenerator(database))), Settings, Folders, Governance);
            Versions = new(client, Records, VersionStore, Files, Storage);
            Links = new(client, Records, LinkStore, Activity);
        }

        public IMongoDatabase Database { get; }
        public DocumentEngineSettings Settings { get; } = new() { MaxFileSizeMb = 20 };
        public PlatformDocumentRepository Documents { get; }
        public DocumentVersionRepository VersionStore { get; }
        public DocumentLinkRepository LinkStore { get; }
        public DocumentActivityRepository Activity { get; }
        public DocumentFolderRepository Folders { get; }
        public DocumentMetadataFieldRepository Fields { get; }
        public DocumentRetentionRepository Retention { get; }
        public DocumentOptionsRepository Options { get; }
        public DocumentFileStore Files { get; }
        public DocumentRecords Records { get; }
        public DocumentGovernanceService Governance { get; }
        public DocumentStorageService Storage { get; }
        public DocumentVersionService Versions { get; }
        public DocumentLinkService Links { get; }

        public async Task<PlatformDocument> UploadAsync(string text, string name = "a.pdf", string? category = null, Dictionary<string, string?>? metadata = null, RecordRef? link = null,
            string? status = null, IssueActor? by = null) =>
            (await Storage.UploadAsync(new UploadDocumentCommand(new MemoryStream(Encoding.UTF8.GetBytes(text)), name, null, null, category, null, null, null, link, null,
                new DocumentExtras(Status: status, Metadata: metadata)), Caller(by ?? Ed), default)).Document;

        public Task AgeAsync(string id, int years) => Database.GetCollection<BsonDocument>(PlatformDocumentRepository.CollectionName)
            .UpdateOneAsync(new BsonDocument("_id", ObjectId.Parse(id)), new BsonDocument("$set", new BsonDocument("created_at", DateTime.UtcNow.AddYears(-years).AddDays(-1))));
    }

    private async Task<IMongoDatabase> DatabaseAsync()
    {
        var database = mongo.NewDatabase();
        var s = new Services(mongo.Client, database);
        await s.Documents.CreateIndexesAsync(); await s.VersionStore.CreateIndexesAsync(); await s.LinkStore.CreateIndexesAsync(); await s.Activity.CreateIndexesAsync();
        await s.Fields.CreateIndexesAsync(); await s.Retention.CreateIndexesAsync(); await s.Options.CreateIndexesAsync(); await s.Folders.CreateIndexesAsync();
        return database;
    }

    private Services New(IMongoDatabase database) => new(mongo.Client, database);

    private static int Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 0;

    private static T Value<T>(IResult result) => Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);

    /// <summary>A property of an anonymous answer.</summary>
    private static object? Of(IResult result, string name)
    {
        var value = Assert.IsAssignableFrom<IValueHttpResult>(result).Value!;
        return value.GetType().GetProperty(name)!.GetValue(value);
    }

    private static async Task<string> RefusedAsync(int status, Func<Task> action)
    {
        var refusal = await Assert.ThrowsAsync<PlatformException>(action);
        Assert.Equal(status, refusal.StatusCode);
        return refusal.Message;
    }

    private static Task<IResult> AddFieldAsync(Services s, IssueActor a, string name, string type = "Text", bool required = false, bool indexed = true, string? usedIn = null) =>
        DocumentGovernanceEndpoints.CreateFieldAsync(new SaveMetadataFieldRequest(name, type, required, indexed, usedIn), Http, s.Fields, s.Records, a, a, default);

    private static Task<IResult> AddPolicyAsync(Services s, IssueActor a, string name, string type, int years, string after, bool hold = false, string? status = null) =>
        DocumentGovernanceEndpoints.CreatePolicyAsync(new SaveRetentionRequest(name, type, years, after, hold, status), Http, s.Retention, s.Records, a, a, default);

    private static Task<IResult> SaveSettingsAsync(Services s, IssueActor a, SaveDocumentSettingsRequest r) =>
        DocumentGovernanceEndpoints.SaveSettingsAsync(r, Http, s.Governance, s.Options, s.Settings, s.Records, a, a, default);

    [Fact]
    public async Task Metadata_values_are_checked_kept_and_found_once_their_field_is_indexed()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        var number = Value<DocumentMetadataField>(await AddFieldAsync(s, Ed, "Contract Number", required: true, usedIn: "Contract"));
        Assert.Equal(201, Status(await AddFieldAsync(s, Ed, "Contract Value", "Number", indexed: false)));
        Assert.Equal(409, Status(await AddFieldAsync(s, Ed, "contract value")));
        Assert.Equal(400, Status(await AddFieldAsync(s, Ed, "Colour", "Picture")));
        Assert.Equal(403, Status(await AddFieldAsync(s, Vi, "Colour")));

        // Required only where it is used, and only when the form asks for metadata.
        Assert.Contains("Contract Number is required", await RefusedAsync(400, () => s.UploadAsync("1", category: "Contract", metadata: [])));
        await s.UploadAsync("2", category: "Contract");
        await s.UploadAsync("3", category: "Policy", metadata: []);
        Assert.Contains("is a number", await RefusedAsync(400, () => s.UploadAsync("4", metadata: new() { ["Contract Value"] = "a lot" })));
        await RefusedAsync(400, () => s.UploadAsync("4", metadata: new() { ["Nope"] = "x" }));
        var document = await s.UploadAsync("4", category: "Contract", metadata: new() { ["contract number"] = "CTR-77", ["Contract Value"] = "1200.50" });
        Assert.Equal(["CTR-77", "1200.50"], document.Metadata.Select(m => m.Value));

        async Task<int> FoundAsync(string search) => (await s.Documents.SearchAsync(await s.Records.QueryAsync(Caller(Ed), default) with { Search = search })).Count;
        Assert.Equal(1, await FoundAsync("ctr-77"));
        Assert.Equal(0, await FoundAsync("1200.50"));

        // Changing what is indexed shows in the figures until everything is indexed again.
        var before = await DocumentGovernanceEndpoints.IndexAsync(Http, s.Fields, s.Documents, Ed, Ed, default);
        Assert.Equal((3L, 3L), ((long)Of(before, "Total")!, (long)Of(before, "Indexed")!));
        await Task.Delay(5);
        await DocumentGovernanceEndpoints.UpdateFieldAsync(number.Id, new SaveMetadataFieldRequest(null, null, null, false, null), Http, s.Fields, s.Records, Ed, Ed, default);
        Assert.Equal(0L, Of(await DocumentGovernanceEndpoints.IndexAsync(Http, s.Fields, s.Documents, Ed, Ed, default), "Indexed"));
        Assert.Equal(1, await FoundAsync("ctr-77"));
        Assert.Equal(3L, Of(await DocumentGovernanceEndpoints.ReindexAsync(Http, s.Governance, s.Fields, s.Documents, s.Records, Ed, Ed, default), "Indexed"));
        Assert.Equal(0, await FoundAsync("ctr-77"));

        // A change of one value keeps the others.
        var updated = await s.Storage.UpdateAsync(document.Id, new UpdateDocumentCommand(null, null, null, null, null, false, Metadata: new Dictionary<string, string?> { ["Contract Value"] = "" }), Caller(Ed), default);
        Assert.Equal(["CTR-77"], updated.Metadata.Select(m => m.Value));
    }

    [Theory]
    [InlineData("All", null, null, true)]
    [InlineData("HR, Contract", "Organization Documents / HR", null, true)]
    [InlineData("HR, Contract", null, "contract", true)]
    [InlineData("HR", "Organization Documents / Policies", "Policy", false)]
    public void A_field_is_for_the_folders_and_types_it_names(string usedIn, string? folder, string? type, bool applies) =>
        Assert.Equal(applies, new DocumentMetadataField { Name = "x", UsedIn = usedIn }.AppliesTo(folder, type));

    [Fact]
    public async Task Retention_archives_deletes_and_asks_for_review_but_never_touches_a_legal_hold()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        Assert.Equal(201, Status(await AddPolicyAsync(s, Ed, "Policies", "Policy", 5, "Archive")));
        Assert.Equal(201, Status(await AddPolicyAsync(s, Ed, "Logs", "Log", 2, "Delete")));
        Assert.Equal(201, Status(await AddPolicyAsync(s, Ed, "Drawings", "Drawing", 3, "Review")));
        var hold = Value<DocumentRetentionPolicy>(await AddPolicyAsync(s, Ed, "Certificates", "Certificate", 1, "Delete", hold: true));
        Assert.Equal(201, Status(await AddPolicyAsync(s, Ed, "Later", "Report", 1, "Delete", status: "Draft")));
        Assert.Equal(409, Status(await AddPolicyAsync(s, Ed, "Logs again", "log", 9, "Archive")));
        Assert.Equal(400, Status(await AddPolicyAsync(s, Ed, "Zero", "X", 0, "Archive")));

        var policy = await s.UploadAsync("p", category: "Policy");
        var young = await s.UploadAsync("y", category: "Policy");
        var log = await s.UploadAsync("l", category: "Log");
        var linked = await s.UploadAsync("k", category: "Log", link: new RecordRef("Asset360", "Asset", "1"));
        var drawing = await s.UploadAsync("d", category: "Drawing");
        var held = await s.UploadAsync("c", category: "Certificate");
        var report = await s.UploadAsync("r", category: "Report");
        foreach (var old in new[] { policy, log, linked, drawing, held, report }) await s.AgeAsync(old.Id, 6);

        s = New(database);
        Assert.Contains("legal hold", await RefusedAsync(409, () => s.Storage.DeleteAsync(held.Id, false, Caller(Boss), default)));
        var figures = Value<RetentionFigures>(await DocumentGovernanceEndpoints.RetentionSummaryAsync(Http, s.Governance, Ed, Ed, default));
        Assert.Equal(new RetentionFigures(0, 1, 1, 1, 1, 1, 1), figures);
        Assert.Equal(403, Status(await DocumentGovernanceEndpoints.RunAsync(Http, s.Governance, s.Storage, s.Records, Ed, Ed, default)));
        var run = Value<RetentionRun>(await DocumentGovernanceEndpoints.RunAsync(Http, s.Governance, s.Storage, s.Records, Boss, Boss, default));
        Assert.Equal((1, 1, 1, 1), (run.Archived, run.Deleted, run.Reviews, run.Skipped));

        Assert.Equal(PlatformDocumentStatus.Archived, (await s.Documents.GetByIdAsync(policy.Id))!.Status);
        Assert.Equal(PlatformDocumentStatus.Active, (await s.Documents.GetByIdAsync(young.Id))!.Status);
        Assert.True((await s.Documents.GetByIdAsync(log.Id))!.IsDeleted);
        Assert.False((await s.Documents.GetByIdAsync(linked.Id))!.IsDeleted);
        Assert.Equal(DateTime.UtcNow.Date, (await s.Documents.GetByIdAsync(drawing.Id))!.NextReviewDate);
        Assert.False((await s.Documents.GetByIdAsync(held.Id))!.IsDeleted);
        Assert.False((await s.Documents.GetByIdAsync(report.Id))!.IsDeleted);

        // Once is enough.
        var again = Value<RetentionRun>(await DocumentGovernanceEndpoints.RunAsync(Http, New(database).Governance, s.Storage, s.Records, Boss, Boss, default));
        Assert.Equal((0, 0, 0, 1), (again.Archived, again.Deleted, again.Reviews, again.Skipped));

        // Only someone who may delete ends a hold.
        Task<IResult> Release(IssueActor a) => DocumentGovernanceEndpoints.UpdatePolicyAsync(hold.Id, new SaveRetentionRequest(null, null, null, null, false, null), Http, s.Retention, s.Records, a, a, default);
        Assert.Equal(409, Status(await DocumentGovernanceEndpoints.DeletePolicyAsync(hold.Id, Http, s.Retention, s.Records, Boss, Boss, default)));
        Assert.Equal(403, Status(await Release(Ed)));
        Assert.Equal(200, Status(await Release(Boss)));
        await New(database).Storage.DeleteAsync(held.Id, false, Caller(Boss), default);
    }

    [Fact]
    public async Task Documents_without_a_policy_follow_the_default_retention()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        var old = await s.UploadAsync("o", category: "Memo");
        await s.AgeAsync(old.Id, 4);
        Assert.Equal(0, (await New(database).Governance.FiguresAsync("c1", default)).DueToArchive);
        Assert.Equal(200, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(null, null, null, null, 3))));
        Assert.Equal(1, (await New(database).Governance.FiguresAsync("c1", default)).DueToArchive);
        Assert.Equal(200, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(null, null, null, null, 0))));
        Assert.Equal(0, (await New(database).Governance.FiguresAsync("c1", default)).DueToArchive);
    }

    [Fact]
    public async Task Settings_limit_uploads_within_what_the_server_allows()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        Assert.Equal(400, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(21, null, null, null, null))));
        Assert.Equal(400, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(null, ["EXE"], null, null, null))));
        Assert.Equal(400, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(null, [], null, null, null))));
        Assert.Equal(403, Status(await SaveSettingsAsync(s, Vi, new SaveDocumentSettingsRequest(1, null, null, null, null))));
        Assert.Equal(200, Status(await SaveSettingsAsync(s, Ed, new SaveDocumentSettingsRequest(1, ["PDF"], null, null, null))));

        s = New(database);
        await s.UploadAsync("fine");
        Assert.Contains(".docx files aren't accepted", await RefusedAsync(400, () => s.UploadAsync("x", "a.docx")));
        Assert.Contains("larger than 1 MB", await RefusedAsync(400, () => s.UploadAsync(new string('x', 1024 * 1024 + 1))));
        Assert.Equal(20, New(database).Governance.Effective(new DocumentEngineOptions { MaxFileSizeMb = 500 }).MaxFileSizeMb);
    }

    [Fact]
    public async Task Approval_and_history_follow_the_settings()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        var document = await s.UploadAsync("one", by: Boss);
        var publish = new CreateVersionCommand(null, null, "Minor", "Second", Status: "Approved", SetAsCurrent: true);
        await RefusedAsync(403, () => s.Versions.CreateAsync(document.Id, publish, Caller(Ed), default));

        await SaveSettingsAsync(s, Boss, new SaveDocumentSettingsRequest(null, null, false, false, null));
        s = New(database);
        await s.Versions.CreateAsync(document.Id, publish, Caller(Ed), default);
        var versions = await s.VersionStore.ForDocumentAsync(document.Id);
        Assert.Equal([("v1.1", false), ("v1.0", true)], versions.Select(v => (v.DisplayLabel, v.Archived)));
        await RefusedAsync(403, () => s.Versions.CreateAsync(document.Id, publish, Caller(Vi), default));

        // Made current again, it is no longer away.
        await s.Versions.SetCurrentAsync(document.Id, 1, Caller(Ed), default);
        Assert.Equal([("v1.1", true), ("v1.0", false)], (await s.VersionStore.ForDocumentAsync(document.Id)).Select(v => (v.DisplayLabel, v.Archived)));
    }

    [Fact]
    public async Task Versions_are_put_away_or_deleted_but_not_the_current_or_a_signed_one()
    {
        var database = await DatabaseAsync();
        var s = New(database);
        var id = (await s.UploadAsync("one", by: Boss)).Id;
        foreach (var n in new[] { "two", "three" }) await s.Versions.CreateAsync(id, new CreateVersionCommand(null, null, "Minor", n, Status: "Approved", SetAsCurrent: true), Caller(Boss), default);

        await RefusedAsync(409, () => s.Versions.SetArchivedAsync(id, 3, true, Caller(Boss), default));
        await RefusedAsync(409, () => s.Versions.DeleteAsync(id, 3, Caller(Boss), default));
        await RefusedAsync(403, () => s.Versions.DeleteAsync(id, 1, Caller(Ed), default));
        Assert.True((await s.Versions.SetArchivedAsync(id, 1, true, Caller(Boss), default)).Version.Archived);
        Assert.False((await s.Versions.SetArchivedAsync(id, 1, false, Caller(Boss), default)).Version.Archived);

        await database.GetCollection<BsonDocument>("platform_signatures").InsertOneAsync(new BsonDocument("subject", new BsonDocument { ["document_id"] = id, ["document_version"] = 1 }));
        Assert.Contains("signed", await RefusedAsync(409, () => s.Versions.DeleteAsync(id, 1, Caller(Boss), default)));

        await s.Versions.CreateAsync(id, new CreateVersionCommand(null, null, "Minor", "four", Status: "Draft"), Caller(Boss), default);
        var document = await s.Versions.DeleteAsync(id, 4, Caller(Boss), default);
        Assert.Equal((3, "v1.2"), (document.LatestVersion, document.LatestVersionLabel));
        Assert.Equal(3, (await s.VersionStore.ForDocumentAsync(id)).Count);
        await RefusedAsync(404, () => s.Storage.OpenAsync(id, 4, Caller(Boss), default));
        Assert.Equal((3L, 1L, 0L), await s.VersionStore.FiguresAsync("c1"));

        // Neither its number nor its label comes back.
        var (_, next) = await s.Versions.CreateAsync(id, new CreateVersionCommand(null, null, "Minor", "five"), Caller(Boss), default);
        Assert.Equal((5, "v1.4"), (next.Number, next.DisplayLabel));

        // Versions of a deleted document don't count.
        await s.Storage.DeleteAsync(id, false, Caller(Boss), default);
        Assert.Equal((0L, 0L, 0L), await s.VersionStore.FiguresAsync("c1", default, await s.Documents.DeletedIdsAsync("c1")));
    }

    [Fact]
    public async Task Drafts_can_be_changed_and_published()
    {
        var s = New(await DatabaseAsync());
        var draft = await s.UploadAsync("d", status: "draft", by: Boss);
        Assert.Equal(PlatformDocumentStatus.Draft, draft.Status);
        await s.Storage.UpdateAsync(draft.Id, new UpdateDocumentCommand("Better", null, null, null, null, false), Caller(Ed), default);
        var figures = await s.Documents.FiguresAsync("c1", DateTime.UtcNow.Date);
        Assert.Equal((1L, 0L, 1L), (figures.Total, figures.Active, figures.Draft));
        Assert.Equal(PlatformDocumentStatus.Active, (await s.Storage.SetArchivedAsync(draft.Id, false, Caller(Boss), default)).Status);
        Assert.Single(await s.Activity.ForDocumentAsync(draft.Id, DocumentActions.Published, 5));
    }

    [Fact]
    public async Task The_audit_trail_shows_managed_documents_and_the_engines_changes()
    {
        var s = New(await DatabaseAsync());
        var mine = await s.UploadAsync("m", "mine.pdf");
        await s.UploadAsync("b", "boss.pdf", by: Boss);
        await (await s.Storage.OpenAsync(mine.Id, null, Caller(Ed), default, viewing: true)).Content.DisposeAsync();
        await AddFieldAsync(s, Ed, "Colour");

        async Task<List<AuditRow>> TrailAsync(IssueActor a, string? search = null, string? action = null) => ((IEnumerable<AuditRow>)Of(
            await DocumentGovernanceEndpoints.AuditAsync(action, search, null, null, null, Http, s.Activity, s.Records, a, a, default), "Items")!).ToList();
        Assert.Equal(["FieldAdded Colour", "Viewed mine.pdf", "Uploaded boss.pdf", "Uploaded mine.pdf"], (await TrailAsync(Boss)).Select(r => $"{r.Action} {r.Subject}"));
        Assert.Equal(["Colour", "mine.pdf", "mine.pdf"], (await TrailAsync(Ed)).Select(r => r.Subject));
        Assert.Equal(["Colour"], (await TrailAsync(Vi)).Select(r => r.Subject));
        Assert.Equal(["Viewed"], (await TrailAsync(Boss, "MINE", "Viewed")).Select(r => r.Action));
        Assert.Equal(401, Status(await DocumentGovernanceEndpoints.AuditAsync(null, null, null, null, null, Http, s.Activity, s.Records, new NoOne(), Vi, default)));
    }

    private sealed class NoOne : ICurrentUserAccessor
    {
        public CurrentUser? GetCurrentUser() => null;
    }

    [Fact]
    public async Task Links_go_inactive_and_a_file_of_the_same_name_is_found_on_the_record()
    {
        var s = New(await DatabaseAsync());
        var record = new RecordRef("Asset360", "Asset", "a1", "AST-1", "Pump");
        var document = await s.UploadAsync("manual", "Pump Manual.pdf", link: record);
        var link = (await s.LinkStore.ForDocumentAsync(document.Id)).Single();
        await RefusedAsync(403, () => s.Links.SetStatusAsync(link.Id, "Inactive", Caller(Vi), default));
        await RefusedAsync(400, () => s.Links.SetStatusAsync(link.Id, "Off", Caller(Ed), default));
        await s.Links.SetStatusAsync(link.Id, "inactive", Caller(Ed), default);
        Assert.Equal("Inactive", (await s.Links.ForRecordAsync("Asset360", "Asset", "a1", Caller(Vi), default)).Documents.Single().Status);

        Assert.Equal(document.Id, (await s.Links.SameFileAsync(record, "pump manual.pdf", Caller(Ed), default))?.Id);
        Assert.Null(await s.Links.SameFileAsync(record, "other.pdf", Caller(Ed), default));
        Assert.Null(await s.Links.SameFileAsync(record, "pump manual.pdf", Caller(Vi), default));

        // The record's history keeps what was unlinked, and leaves out other records.
        await s.Links.LinkAsync(document.Id, new RecordRef("Asset360", "Asset", "b2"), Caller(Ed), default);
        await s.Links.UnlinkAsync(link.Id, Caller(Ed), default);
        Assert.Equal(["Unlinked", "LinkDeactivated", "Linked"], (await s.Links.HistoryAsync("asset360", "asset", "a1", null, Caller(Vi), default)).Select(a => a.Action));
        Assert.Equal(["Linked", "Uploaded"], (await s.Links.HistoryAsync("Asset360", "Asset", "b2", null, Caller(Vi), default)).Select(a => a.Action));
    }

    [Fact]
    public async Task Records_are_picked_from_their_module_by_those_who_may_view_it()
    {
        var database = await DatabaseAsync();
        BsonDocument Asset(string tag, string name, string client, string site) => new()
        {
            ["client_id"] = client, ["basic_information"] = new BsonDocument { ["asset_tag"] = tag, ["asset_name"] = name, ["status"] = "Active" },
            ["classification"] = new BsonDocument("category", "Pumps"), ["location_assignment"] = new BsonDocument("location", new BsonDocument("site_name", site))
        };
        await database.GetCollection<BsonDocument>("AssetRegistration").InsertManyAsync([Asset("AST-2", "Fan", "c1", "North"), Asset("AST-1", "Pump", "c1", "South"), Asset("AST-9", "Other", "c2", "North")]);
        var sources = new DocumentRecordSources(database);
        PlatformCaller With(CallerScope? scope, params ModuleAccess[] modules) =>
            new(new PlatformActor("Sam", ["sam"], [], false, false), new CallerAccess(null, false, [.. modules], [], scope), "c1", null);

        var assets = new ModuleAccess("Assets", [A360Actions.View]);
        var all = await sources.SearchAsync("Asset360", "Asset", null, 10, With(null, assets), default);
        Assert.Equal(["AST-1", "AST-2"], all!.Select(r => r.Reference));
        Assert.Equal(("Pump", "Pumps", "South", "Active"), (all![0].Title, all[0].Category, all[0].Location, all[0].Status));
        Assert.Equal(["AST-2"], (await sources.SearchAsync("Asset360", "Asset", "fan", 10, With(null, assets), default))!.Select(r => r.Reference));
        Assert.Equal(["AST-2"], (await sources.SearchAsync("Asset360", "Asset", null, 10, With(new CallerScope(["north"], null), assets), default))!.Select(r => r.Reference));
        Assert.Null(await sources.SearchAsync("Asset360", "Asset", null, 10, With(null), default));
        Assert.Null(await sources.SearchAsync("Elsewhere", "Thing", null, 10, With(null, assets), default));
        Assert.Equal("AST-1", (await sources.FindAsync("Asset360", "Asset", all[0].RecordId, With(null, assets), default))?.Reference);
        Assert.Null(await sources.FindAsync("Asset360", "Asset", "not an id", With(null, assets), default));
    }

    [Fact]
    public async Task Several_documents_come_in_one_zip_with_names_of_their_own()
    {
        var s = New(await DatabaseAsync());
        var a = await s.UploadAsync("first", "same.pdf");
        var b = await s.UploadAsync("second", "same.pdf");
        var result = Assert.IsType<FileStreamHttpResult>(await DocumentStorageEndpoints.ZipAsync(new ZipDocumentsRequest([a.Id, b.Id, a.Id]), Http, s.Storage, s.Records, Ed, Ed, default));
        using (var zip = new ZipArchive(result.FileStream))
        {
            Assert.Equal(["same.pdf", "same (2).pdf"], zip.Entries.Select(e => e.FullName));
            using var reader = new StreamReader(zip.Entries[1].Open());
            Assert.Equal("second", await reader.ReadToEndAsync());
        }

        Assert.Single(await s.Activity.ForDocumentAsync(a.Id, DocumentActions.Downloaded, 5));
        Assert.Equal(400, Status(await DocumentStorageEndpoints.ZipAsync(new ZipDocumentsRequest([]), Http, s.Storage, s.Records, Ed, Ed, default)));
        Assert.Equal(404, Status(await DocumentStorageEndpoints.ZipAsync(new ZipDocumentsRequest([a.Id, ObjectId.GenerateNewId().ToString()]), Http, s.Storage, s.Records, Ed, Ed, default)));
    }

    [Fact]
    public async Task Access_figures_count_people_folders_and_members_who_left()
    {
        var database = await DatabaseAsync();
        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(new[] { ("ann", "Active", "HR"), ("bob", "Active", "Technician"), ("cid", "Active", "HR"), ("dan", "Inactive", "HR") }
            .Select(u => new BsonDocument { ["user_id"] = u.Item1, ["username"] = u.Item1, ["name"] = u.Item1, ["status"] = u.Item2, ["primary_role"] = u.Item3 }));
        var s = New(database);
        var top = await s.Folders.CreateAsync(new DocumentFolder { Name = "HR", Path = "HR", ClientId = "c1" });
        await s.Folders.CreateAsync(new DocumentFolder { Name = "Letters", Path = "HR / Letters", ClientId = "c1", ParentId = top.Id, AncestorIds = [top.Id] });
        await s.Folders.CreateAsync(new DocumentFolder { Name = "Open", Path = "Open", ClientId = "c1" });
        var groups = new DocumentGroupRepository(database);
        DocumentGroupMember User(string key) => new() { Type = "User", Principal = key, Keys = ["user:" + key] };
        await groups.CreateAsync(new DocumentUserGroup
        {
            Code = "1", Name = "HR team", ClientId = "c1", Status = "Active", Members = [User("bob"), User("dan"), new() { Type = "Role", Principal = "HR", Keys = ["role:hr"] }],
            MemberKeys = ["user:bob", "user:dan", "role:hr"], Permissions = [new() { Scope = top.Id, ScopeName = "HR", Actions = ["View"] }, new() { Scope = "all", ScopeName = "All", Actions = ["View"] }]
        });
        var users = new PlatformUsers(database);
        var figures = await DocumentGroupEndpoints.SummaryAsync(Http, groups, new DocumentPolicyRepository(database), s.Folders, users, Vi, Vi, default);
        Assert.Equal((3, 1, 0, 2, 50d), ((int)Of(figures, "Users")!, (int)Of(figures, "Groups")!, (int)Of(figures, "Policies")!, (int)Of(figures, "ControlledFolders")!, (double)Of(figures, "CompliantAccessPercent")!));
        Assert.Equal(["HR", "Technician"], (IEnumerable<string>)Of(await DocumentGroupEndpoints.PeopleAsync(Http, users, Vi, Vi, default), "Roles")!);
    }
}
