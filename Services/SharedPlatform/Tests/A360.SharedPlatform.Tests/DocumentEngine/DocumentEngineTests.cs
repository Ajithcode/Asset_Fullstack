using System.Text;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.DocumentEngine;

[Collection(MongoCollection.Name)]
public sealed class DocumentEngineTests(MongoFixture mongo)
{
    private static PlatformCaller Person(string name, string[] actions, string role = "Technician", bool full = false) =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant(), $"{name.ToLowerInvariant()}@a360.test"], [role], full, false),
            new CallerAccess(null, full, [new ModuleAccess(PlatformAccess.PermissionModule, actions.ToList())], [role]), "c1", "t1");

    private static readonly PlatformCaller Asha = Person("Asha", [A360Actions.View, A360Actions.Create, A360Actions.Edit]);
    private static readonly PlatformCaller Ben = Person("Ben", [A360Actions.View], "Inspector");
    private static readonly PlatformCaller Mira = Person("Mira", [A360Actions.View, A360Actions.Create, A360Actions.Edit, A360Actions.Delete], "Manager");
    private static readonly PlatformCaller Omar = Person("Omar", [], "Contractor");
    private static readonly PlatformCaller OtherClient = new(Asha.Actor, Asha.Access, "c2", "t1");

    private sealed class Harness
    {
        public required DocumentStorageService Storage { get; init; }
        public required DocumentVersionService Versions { get; init; }
        public required DocumentAccessService Access { get; init; }
        public required DocumentLinkService Links { get; init; }
        public required PlatformDocumentRepository Documents { get; init; }
        public required DocumentActivityRepository Activity { get; init; }

        public Task<UploadedDocument> UploadAsync(string text, PlatformCaller? caller = null, string name = "pump-manual.pdf", string? visibility = null, RecordRef? link = null) =>
            Storage.UploadAsync(new UploadDocumentCommand(Bytes(text), name, "Pump manual", "Install and service", "Manual", ["pump, rotating", "Pump"],
                null, visibility, link), caller ?? Asha, default);

        public async Task<string> ReadAsync(string id, PlatformCaller caller, int? version = null)
        {
            var download = await Storage.OpenAsync(id, version, caller, default);
            await using var content = download.Content;
            using var reader = new StreamReader(content);
            return await reader.ReadToEndAsync();
        }
    }

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private async Task<Harness> HarnessAsync(int maxMb = 25)
    {
        var database = mongo.NewDatabase();
        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "U-ben" }, { "username", "ben" }, { "email", "ben@a360.test" }, { "name", "Ben" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "U-mira" }, { "username", "mira" }, { "email", "mira@a360.test" }, { "name", "Mira" }, { "status", "Active" } }
        ]);
        var documents = new PlatformDocumentRepository(database);
        var versions = new DocumentVersionRepository(database);
        var links = new DocumentLinkRepository(database);
        var activity = new DocumentActivityRepository(database);
        await documents.CreateIndexesAsync();
        await versions.CreateIndexesAsync();
        await links.CreateIndexesAsync();
        await activity.CreateIndexesAsync();
        var records = new DocumentRecords(documents, activity);
        var files = new DocumentFileStore(database);
        var storage = new DocumentStorageService(mongo.Client, records, versions, links, files,
            new DocumentNumbers(new NumberingService(database, new MongoSequenceGenerator(database))), new DocumentEngineSettings { MaxFileSizeMb = maxMb });
        return new Harness
        {
            Storage = storage, Documents = documents, Activity = activity,
            Versions = new DocumentVersionService(mongo.Client, records, versions, files, storage),
            Access = new DocumentAccessService(records, activity, new PlatformUsers(database)),
            Links = new DocumentLinkService(mongo.Client, records, links)
        };
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    [Fact]
    public async Task An_upload_is_stored_numbered_and_given_back_only_to_people_allowed()
    {
        var h = await HarnessAsync();
        var uploaded = await h.UploadAsync("manual v1");
        var document = uploaded.Document;

        Assert.Equal(("DOC-000001", 1, "application/pdf", 9L), (document.Code, document.CurrentVersion, document.ContentType, document.Size));
        Assert.Equal(["pump", "rotating"], document.Tags);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("manual v1"))).ToLowerInvariant(), document.Sha256);
        Assert.Equal("manual v1", await h.ReadAsync(document.Id, Ben));
        Assert.Equal(DocumentAccessLevels.Manage, DocumentAccessPolicy.LevelOf(document, Asha));
        Assert.Equal(DocumentAccessLevels.View, DocumentAccessPolicy.LevelOf(document, Ben));
        Assert.Equal(DocumentAccessLevels.Manage, DocumentAccessPolicy.LevelOf(document, Mira));

        Assert.Equal(404, await StatusOf(() => h.ReadAsync(document.Id, Omar)));
        Assert.Equal(404, await StatusOf(() => h.ReadAsync(document.Id, OtherClient)));
        Assert.Equal(403, await StatusOf(() => h.Storage.UpdateAsync(document.Id, new UpdateDocumentCommand("New", null, null, null, null, false), Ben, default)));

        var log = await h.Activity.ForDocumentAsync(document.Id, null, 10);
        Assert.Equal([DocumentActions.Downloaded, DocumentActions.Uploaded], log.Select(a => a.Action));
        Assert.Equal("Ben", log[0].By);
    }

    [Fact]
    public async Task Uploads_refuse_unknown_types_empty_and_oversized_files_and_callers_without_create()
    {
        var h = await HarnessAsync(maxMb: 1);
        Assert.Contains(".exe files aren't accepted", (await Assert.ThrowsAsync<PlatformException>(() => h.UploadAsync("MZ", name: "tool.exe"))).Message);
        Assert.Contains("empty", (await Assert.ThrowsAsync<PlatformException>(() => h.UploadAsync("", name: "blank.txt"))).Message);
        Assert.Contains("larger than 1 MB", (await Assert.ThrowsAsync<PlatformException>(() => h.UploadAsync(new string('x', 1_200_000), name: "big.txt"))).Message);
        Assert.Equal(403, await StatusOf(() => h.UploadAsync("x", Ben)));
        Assert.Equal("evil_name_.pdf", DocumentText.FileName(@"C:\temp\..\evil<name>.pdf"));
        Assert.Empty(await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Mira)));
    }

    [Fact]
    public async Task Versions_are_numbered_identical_files_are_refused_and_restores_share_the_old_file()
    {
        var h = await HarnessAsync();
        var id = (await h.UploadAsync("manual v1")).Document.Id;

        var (_, second) = await h.Versions.AddAsync(id, new AddVersionCommand(Bytes("manual v2"), "pump-manual-rev-b.pdf", "Rev B"), Asha, default);
        Assert.Equal((2, "pump-manual-rev-b.pdf"), (second.Number, second.FileName));
        Assert.Equal(409, await StatusOf(() => h.Versions.AddAsync(id, new AddVersionCommand(Bytes("manual v2"), "again.pdf", null), Asha, default)));

        var (document, restored) = await h.Versions.RestoreAsync(id, 1, null, Mira, default);
        var all = await h.Versions.ListAsync(id, Ben, default);
        Assert.Equal((3, 1, "Restored version 1"), (document.CurrentVersion, restored.RestoredFrom, restored.Comment));
        Assert.Equal(all.Single(v => v.Number == 1).FileId, restored.FileId);
        Assert.Equal([DocumentVersionStatus.Current, DocumentVersionStatus.Superseded, DocumentVersionStatus.Superseded], all.Select(v => v.Status));
        Assert.Equal("manual v1", await h.ReadAsync(id, Ben));
        Assert.Equal("manual v2", await h.ReadAsync(id, Ben, 2));
        Assert.Equal(403, await StatusOf(() => h.Versions.AddAsync(id, new AddVersionCommand(Bytes("v4"), "x.pdf", null), Ben, default)));
    }

    [Fact]
    public async Task A_check_out_keeps_others_from_adding_versions_until_checked_in_or_cancelled_by_a_manager()
    {
        var h = await HarnessAsync();
        var id = (await h.UploadAsync("manual v1", Mira)).Document.Id;
        var editor = Person("Lee", [A360Actions.View, A360Actions.Edit]);

        await h.Versions.CheckOutAsync(id, Asha, default);
        Assert.Equal(409, await StatusOf(() => h.Versions.CheckOutAsync(id, editor, default)));
        Assert.Equal(409, await StatusOf(() => h.Versions.AddAsync(id, new AddVersionCommand(Bytes("lee"), "m.pdf", null), editor, default)));
        Assert.Equal(403, await StatusOf(() => h.Versions.CancelCheckOutAsync(id, editor, default)));

        var (kept, _) = await h.Versions.AddAsync(id, new AddVersionCommand(Bytes("asha draft"), "m.pdf", null, KeepCheckedOut: true), Asha, default);
        Assert.Equal("Asha", kept.CheckedOutBy);
        var (checkedIn, _) = await h.Versions.AddAsync(id, new AddVersionCommand(Bytes("asha final"), "m.pdf", null), Asha, default);
        Assert.Null(checkedIn.CheckedOutBy);

        await h.Versions.CheckOutAsync(id, editor, default);
        var cancelled = await h.Versions.CancelCheckOutAsync(id, Mira, default);
        Assert.Null(cancelled.CheckedOutBy);
        Assert.Contains(await h.Activity.ForDocumentAsync(id, DocumentActions.CheckOutCancelled, 5), a => a.Detail == "Check-out of Lee cancelled");
        Assert.Contains(await h.Activity.ForDocumentAsync(id, DocumentActions.CheckedIn, 5), a => a.By == "Asha");
    }

    [Fact]
    public async Task Restricted_documents_are_only_for_the_owner_and_grants()
    {
        var h = await HarnessAsync();
        var id = (await h.UploadAsync("salary sheet", visibility: DocumentVisibility.Restricted)).Document.Id;
        await h.UploadAsync("open manual", name: "open.pdf");

        Assert.Equal(404, await StatusOf(() => h.ReadAsync(id, Ben)));
        Assert.Equal(404, await StatusOf(() => h.ReadAsync(id, Mira)));
        Assert.Single(await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Ben)));
        Assert.Empty(await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Omar)));

        var view = await h.Access.SetAsync(id, new SetDocumentAccessCommand(null,
            [new GrantRequest("user", "ben@a360.test", "view"), new GrantRequest("Role", "Contractor", "Edit"), new GrantRequest("User", "U-BEN", "Edit")]), Asha, default);
        Assert.Equal(2, view.Grants!.Count);
        Assert.Equal(DocumentAccessLevels.Edit, view.Grants.Single(g => g.Type == "User").Level);
        Assert.Equal("salary sheet", await h.ReadAsync(id, Ben));
        Assert.Equal(2, (await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Ben))).Count);
        Assert.Equal(DocumentAccessLevels.Edit, (await h.Access.GetAsync(id, Omar, default)).MyLevel);
        Assert.Null((await h.Access.GetAsync(id, Omar, default)).Grants);
        Assert.Equal(403, await StatusOf(() => h.Access.ActivityAsync(id, null, null, Ben, default)));
        Assert.Equal(400, await StatusOf(() => h.Access.SetAsync(id, new SetDocumentAccessCommand(null, [new GrantRequest("User", "nobody", "View")]), Asha, default)));

        var handed = await h.Access.SetOwnerAsync(id, "mira", true, Asha, default);
        Assert.Equal("Mira", handed.Owner);
        Assert.Equal(DocumentAccessLevels.Manage, (await h.Access.GetAsync(id, Asha, default)).MyLevel);
        Assert.Contains(await h.Access.ActivityAsync(id, DocumentActions.OwnerChanged, null, Mira, default), a => a.Detail == "Asha → Mira");
    }

    [Fact]
    public async Task Documents_link_to_records_and_a_record_lists_only_what_the_caller_may_see()
    {
        var h = await HarnessAsync();
        var workOrder = new RecordRef("Maintenance", "Work Order", "wo-1", "WO-2026-001", "Pump overhaul", "Manual");
        var manual = (await h.UploadAsync("manual", link: workOrder)).Document;
        var secret = (await h.UploadAsync("quote", name: "quote.pdf", visibility: DocumentVisibility.Restricted, link: workOrder)).Document;
        Assert.Equal(1, (await h.Documents.GetVisibleAsync(manual.Id, "c1"))!.LinkCount);

        var again = await h.Links.LinkAsync(manual.Id, workOrder with { Module = "maintenance" }, Asha, default);
        var asset = await h.Links.LinkAsync(manual.Id, new RecordRef("Assets", "Asset", "a-7", "AST-0007"), Asha, default);
        Assert.Equal(2, (await h.Documents.GetVisibleAsync(manual.Id, "c1"))!.LinkCount);

        var forAsha = await h.Links.ForRecordAsync("Maintenance", "Work Order", "wo-1", Asha, default);
        var forBen = await h.Links.ForRecordAsync("maintenance", "work order", "wo-1", Ben, default);
        Assert.Equal((2, 0), (forAsha.Documents.Count, forAsha.Hidden));
        Assert.Equal((1, 1), (forBen.Documents.Count, forBen.Hidden));
        Assert.Equal(again.Id, forBen.Documents.Single().Link.Id);
        Assert.Equal(403, await StatusOf(() => h.Links.LinkAsync(manual.Id, new RecordRef("Assets", "Asset", "a-8"), Ben, default)));

        await h.Links.UnlinkAsync(asset.Id, Asha, default);
        Assert.Equal(1, (await h.Documents.GetVisibleAsync(manual.Id, "c1"))!.LinkCount);
        Assert.Equal(409, await StatusOf(() => h.Storage.DeleteAsync(manual.Id, false, Asha, default)));
        await h.Storage.DeleteAsync(manual.Id, true, Asha, default);
        Assert.Single((await h.Links.ForRecordAsync("Maintenance", "Work Order", "wo-1", Asha, default)).Documents, d => d.Document.Id == secret.Id);
        Assert.Equal(404, await StatusOf(() => h.ReadAsync(manual.Id, Asha)));
    }

    [Fact]
    public async Task Archived_documents_can_be_read_but_not_changed_and_expiring_ones_are_found()
    {
        var h = await HarnessAsync();
        var id = (await h.UploadAsync("certificate")).Document.Id;
        await h.Storage.UpdateAsync(id, new UpdateDocumentCommand(null, null, "Certificate", null, DateTime.UtcNow.Date.AddDays(10), false), Asha, default);
        Assert.Single(await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Ben) with { ExpiresBefore = DateTime.UtcNow.Date.AddDays(31) }));
        Assert.Empty(await h.Documents.SearchAsync(DocumentAccessPolicy.Query(Ben) with { ExpiresBefore = DateTime.UtcNow.Date.AddDays(5) }));

        Assert.Equal(403, await StatusOf(() => h.Storage.SetArchivedAsync(id, true, Ben, default)));
        await h.Storage.SetArchivedAsync(id, true, Asha, default);
        Assert.Equal("certificate", await h.ReadAsync(id, Ben));
        Assert.Equal(409, await StatusOf(() => h.Versions.AddAsync(id, new AddVersionCommand(Bytes("v2"), "c.pdf", null), Asha, default)));
        Assert.Equal(409, await StatusOf(() => h.Links.LinkAsync(id, new RecordRef("Assets", "Asset", "a-1"), Asha, default)));
        await h.Storage.SetArchivedAsync(id, false, Asha, default);
        await h.Versions.AddAsync(id, new AddVersionCommand(Bytes("v2"), "c.pdf", null), Asha, default);
    }
}
