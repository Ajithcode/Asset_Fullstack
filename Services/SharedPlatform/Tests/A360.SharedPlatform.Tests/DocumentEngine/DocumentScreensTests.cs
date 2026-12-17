using System.Text;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.DocumentEngine;

/// <summary>Document Storage folders, Create New Version with approval, user groups and access policies, Link to Records.</summary>
[Collection(MongoCollection.Name)]
public sealed class DocumentScreensTests(MongoFixture mongo)
{
    private static PlatformCaller Person(string name, string[] actions, string role = "Technician") =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant(), $"{name.ToLowerInvariant()}@a360.test"], [role], false, false),
            new CallerAccess(null, false, [new ModuleAccess(PlatformAccess.PermissionModule, actions.ToList())], [role]), "c1", "t1");

    private static readonly PlatformCaller Asha = Person("Asha", [A360Actions.View, A360Actions.Create, A360Actions.Edit]);
    private static readonly PlatformCaller Ben = Person("Ben", [A360Actions.View], "Inspector");
    private static readonly PlatformCaller Omar = Person("Omar", [], "Contractor");

    private sealed record Harness(
        IMongoDatabase Database, DocumentStorageService Storage, DocumentVersionService Versions, DocumentLinkService Links, DocumentRecords Records,
        DocumentFolderRepository Folders, DocumentGroupRepository Groups, DocumentPolicyRepository Policies, PlatformDocumentRepository Documents,
        PlatformUsers Users)
    {
        public Task<UploadedDocument> UploadAsync(string text, string? folderId, PlatformCaller? caller = null, string name = "policy.pdf", string category = "Policy", RecordRef? link = null) =>
            Storage.UploadAsync(new UploadDocumentCommand(new MemoryStream(Encoding.UTF8.GetBytes(text)), name, null, null, category, null, null, null, link, null,
                new DocumentExtras(folderId, "HR Department", 12)), caller ?? Asha, default);

        public async Task<DocumentFolder> FolderAsync(string name, DocumentFolder? parent = null) =>
            await Folders.CreateAsync(new DocumentFolder
            {
                Name = name, ParentId = parent?.Id, AncestorIds = parent is null ? [] : [.. parent.AncestorIds, parent.Id],
                Path = parent is null ? name : $"{parent.Path} / {name}", Status = DocumentFolderStatus.Active, ClientId = "c1", CreatedAt = DateTime.UtcNow
            });
    }

    /// <summary>Services as one request sees them: group grants are worked out once per request.</summary>
    private Harness Request(Harness h)
    {
        var groupAccess = new DocumentGroupAccess(h.Groups, h.Policies, new DocumentLinkRepository(h.Database));
        var records = new DocumentRecords(h.Documents, new DocumentActivityRepository(h.Database), groupAccess);
        var versions = new DocumentVersionRepository(h.Database);
        var files = new DocumentFileStore(h.Database);
        var storage = new DocumentStorageService(mongo.Client, records, versions, new DocumentLinkRepository(h.Database), files,
            new DocumentNumbers(new NumberingService(h.Database, new MongoSequenceGenerator(h.Database))), new DocumentEngineSettings(), h.Folders);
        return h with
        {
            Records = records, Storage = storage, Versions = new DocumentVersionService(mongo.Client, records, versions, files, storage),
            Links = new DocumentLinkService(mongo.Client, records, new DocumentLinkRepository(h.Database), new DocumentActivityRepository(h.Database))
        };
    }

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "U-omar" }, { "username", "omar" }, { "email", "omar@a360.test" }, { "name", "Omar" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "U-asha" }, { "username", "asha" }, { "email", "asha@a360.test" }, { "name", "Asha" }, { "status", "Active" } }
        ]);
        var documents = new PlatformDocumentRepository(database);
        await documents.CreateIndexesAsync();
        await new DocumentVersionRepository(database).CreateIndexesAsync();
        await new DocumentLinkRepository(database).CreateIndexesAsync();
        await new DocumentActivityRepository(database).CreateIndexesAsync();
        var folders = new DocumentFolderRepository(database);
        await folders.CreateIndexesAsync();
        var groups = new DocumentGroupRepository(database);
        await groups.CreateIndexesAsync();
        var policies = new DocumentPolicyRepository(database);
        await policies.CreateIndexesAsync();
        return Request(new Harness(database, null!, null!, null!, null!, folders, groups, policies, documents, new PlatformUsers(database)));
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    [Fact]
    public async Task Documents_go_into_folders_whose_tree_counts_them_and_follow_a_rename()
    {
        var h = await HarnessAsync();
        var org = await h.FolderAsync("Organization Documents");
        var policies = await h.FolderAsync("Policies", org);
        var sops = await h.FolderAsync("SOPs", org);

        var leave = await h.UploadAsync("leave policy", policies.Id);
        await h.UploadAsync("travel policy", policies.Id, name: "travel.pdf");
        await h.UploadAsync("lockout", sops.Id, name: "lockout.pdf", category: "SOP");

        Assert.Equal(policies.Id, leave.Document.FolderId);
        Assert.Equal([org.Id, policies.Id], leave.Document.FolderIds);
        Assert.Equal("Organization Documents / Policies", leave.Document.FolderPath);
        Assert.Equal("v1.0", leave.Document.CurrentVersionLabel);
        Assert.Equal(DocumentApprovalStatus.Approved, leave.Document.ApprovalStatus);

        var tree = DocumentFolderEndpoints.Tree(await h.Folders.ListAsync("c1"), await h.Documents.FolderCountsAsync("c1"), null);
        var top = Assert.Single(tree);
        Assert.Equal(0, top.Documents);
        Assert.Equal(3, top.TotalDocuments);
        Assert.Equal([2L, 1L], top.Children.Select(c => c.Documents));

        // Under Organization Documents: the folder and the ones below.
        var query = await h.Records.QueryAsync(Asha, default) with { FolderIds = [org.Id] };
        Assert.Equal(3, (await h.Documents.SearchAsync(query)).Count);

        await h.Documents.SetFolderPathAsync(policies.Id, "Org / Policies");
        Assert.Equal("Org / Policies", (await h.Documents.GetByIdAsync(leave.Document.Id))!.FolderPath);
        Assert.True(await h.Documents.AnyInFolderAsync(policies.Id));

        // Moving to another folder.
        var moved = await h.Storage.UpdateAsync(leave.Document.Id, new UpdateDocumentCommand(null, null, null, null, null, false, sops.Id), Asha, default);
        Assert.Equal(sops.Id, moved.FolderId);
        Assert.Equal("Policy", moved.Category);
        Assert.Equal(400, await StatusOf(() => h.UploadAsync("x", "nope")));
    }

    [Fact]
    public async Task A_new_version_waits_for_approval_and_becomes_current_only_when_approved()
    {
        var h = await HarnessAsync();
        var document = (await h.UploadAsync("v1", null)).Document;

        // Minor, pending, without a file: shares v1.0's file and stays proposed.
        var (pendingDocument, minor) = await h.Versions.CreateAsync(document.Id,
            new CreateVersionCommand(null, null, "Minor", "Clarified leave carry-over", ["Carry-over rule"], null, ["Section 3"]), Asha, default);
        Assert.Equal("v1.1", minor.Label);
        Assert.Equal(2, minor.Number);
        Assert.True(minor.FileShared);
        Assert.Equal(DocumentApprovalStatus.Pending, minor.ApprovalStatus);
        Assert.Equal(DocumentVersionStatus.Proposed, minor.Status);
        Assert.Equal("v1.0", pendingDocument.CurrentVersionLabel);
        Assert.Equal("v1.1", pendingDocument.LatestVersionLabel);

        // Only an approved version can be made current; a viewer can't approve.
        Assert.Equal(400, await StatusOf(() => h.Versions.CreateAsync(document.Id, new CreateVersionCommand(null, null, "Major", "x", Status: "Pending", SetAsCurrent: true), Asha, default)));
        Assert.Equal(403, await StatusOf(() => h.Versions.ApproveAsync(document.Id, 2, null, true, Ben, default)));
        Assert.Equal(400, await StatusOf(() => h.Versions.CreateAsync(document.Id, new CreateVersionCommand(null, null, "Minor", " "), Asha, default)));

        // The owner approves it and makes it current.
        var (approvedDocument, approved) = await h.Versions.ApproveAsync(document.Id, 2, "Looks good", true, Asha, default);
        Assert.Equal(DocumentApprovalStatus.Approved, approved.ApprovalStatus);
        Assert.Equal(2, approvedDocument.CurrentVersion);
        Assert.Equal("v1.1", approvedDocument.CurrentVersionLabel);

        // Major with a new file, then rejected.
        var (_, major) = await Request(h).Versions.CreateAsync(document.Id,
            new CreateVersionCommand(new MemoryStream("v2"u8.ToArray()), "policy-v2.pdf", "Major", "Rewrite"), Asha, default);
        Assert.Equal("v2.0", major.Label);
        Assert.False(major.FileShared);
        var (_, rejected) = await Request(h).Versions.RejectAsync(document.Id, 3, "Not aligned with HR", Asha, default);
        Assert.Equal(DocumentApprovalStatus.Rejected, rejected.ApprovalStatus);
        Assert.Equal(400, await StatusOf(() => Request(h).Versions.SetCurrentAsync(document.Id, 3, Asha, default)));

        // Back to v1.0, and the next version still counts on from the latest.
        var (restored, _) = await Request(h).Versions.SetCurrentAsync(document.Id, 1, Asha, default);
        Assert.Equal("v1.0", restored.CurrentVersionLabel);
        var (_, next) = await Request(h).Versions.CreateAsync(document.Id, new CreateVersionCommand(null, null, "Minor", "Typo", Status: "Approved", SetAsCurrent: true), Asha, default);
        Assert.Equal(4, next.Number);
        Assert.Equal("v2.1", next.Label);
        var figures = await new DocumentVersionRepository(h.Database).FiguresAsync("c1");
        Assert.Equal((4L, 0L), (figures.Versions, figures.Pending));
    }

    [Fact]
    public async Task User_groups_and_policies_open_folders_and_document_types_to_their_members()
    {
        var h = await HarnessAsync();
        var org = await h.FolderAsync("Organization Documents");
        var hr = await h.FolderAsync("HR", org);
        var maintenance = await h.FolderAsync("Maintenance");
        var hrPolicy = (await h.UploadAsync("hr policy", hr.Id)).Document;
        var manual = (await h.UploadAsync("pump manual", maintenance.Id, name: "pump.pdf", category: "Manual")).Document;
        var sop = (await h.UploadAsync("sop", maintenance.Id, name: "sop.pdf", category: "SOP")).Document;

        // Omar has no Shared Platform Services permissions: nothing yet.
        Assert.Equal(404, await StatusOf(() => h.Records.GetAsync(hrPolicy.Id, Omar, DocumentAccessLevels.View, default)));

        var group = new DocumentUserGroup { Status = DocumentGroupStatus.Active, ClientId = "c1" };
        await DocumentGroupEndpoints.ApplyGroupAsync(group, new SaveGroupRequest("HR Team", null, null,
            [new GroupMemberRequest("User", "omar")], [new GroupPermissionRequest("all", []), new GroupPermissionRequest(hr.Id, ["View", "Upload"])]),
            Asha, h.Groups, h.Folders, h.Users, default);
        group = await h.Groups.CreateAsync(group);
        Assert.Contains("user:u-omar", group.MemberKeys);

        var r = Request(h);
        Assert.Equal(DocumentAccessLevels.View, (await r.Records.GetAsync(hrPolicy.Id, Omar, DocumentAccessLevels.View, default)).Level);
        Assert.Equal(404, await StatusOf(() => r.Records.GetAsync(manual.Id, Omar, DocumentAccessLevels.View, default)));
        Assert.Equal([hrPolicy.Id], (await r.Documents.SearchAsync(await r.Records.QueryAsync(Omar, default))).Select(d => d.Id));

        // Upload in HR (and below) through the group, not elsewhere.
        Assert.NotNull((await r.UploadAsync("from omar", hr.Id, Omar, name: "omar.pdf")).Document.Id);
        Assert.Equal(403, await StatusOf(() => r.UploadAsync("no", maintenance.Id, Omar, name: "no.pdf")));

        // A policy of the group: View SOPs (document type).
        var policy = new DocumentPolicy { Status = DocumentGroupStatus.Active, ClientId = "c1" };
        await DocumentGroupEndpoints.ApplyPolicyAsync(policy, new SavePolicyRequest("SOP readers", null, group.Id, null, "Folder / Document Type",
            [new PolicyScopeRequest("DocumentType", "SOP")], null), Asha, h.Groups, h.Folders, h.Users, default);
        Assert.Equal("HR Team", policy.GroupName);
        Assert.Equal([DocumentPermissions.View], policy.Permissions);
        await h.Policies.CreateAsync(policy);

        r = Request(h);
        Assert.Equal(DocumentAccessLevels.View, (await r.Records.GetAsync(sop.Id, Omar, DocumentAccessLevels.View, default)).Level);
        Assert.Equal(404, await StatusOf(() => r.Records.GetAsync(manual.Id, Omar, DocumentAccessLevels.View, default)));

        // Scope items must fit the scope type; groups used by policies can't go.
        await Assert.ThrowsAsync<PlatformException>(() => DocumentGroupEndpoints.ApplyPolicyAsync(new DocumentPolicy(), new SavePolicyRequest("Bad", null, group.Id, null,
            "Module", [new PolicyScopeRequest("Tag", "x")], null), Asha, h.Groups, h.Folders, h.Users, default));
        Assert.Equal(1, await h.Policies.CountForGroupAsync(group.Id));
        Assert.True(await h.Groups.UsesFolderAsync(hr.Id));

        // Restricted documents stay with their owner.
        await h.Documents.UpdateAsync(hrPolicy.Id, (await h.Documents.GetByIdAsync(hrPolicy.Id))! is var d ? Restrict(d) : d);
        Assert.Equal(404, await StatusOf(() => Request(h).Records.GetAsync(hrPolicy.Id, Omar, DocumentAccessLevels.View, default)));
    }

    private static PlatformDocument Restrict(PlatformDocument document)
    {
        document.Visibility = DocumentVisibility.Restricted;
        DocumentAccessPolicy.RefreshKeys(document);
        return document;
    }

    [Fact]
    public async Task A_record_shows_its_documents_header_history_and_related_records()
    {
        var h = await HarnessAsync();
        var asset = new RecordRef("Asset360", "Asset", "a-2", "AST-0002", "Generator", null, "Asset360 – Assets",
            new Dictionary<string, string> { ["Category"] = "Power", ["Site"] = "Chennai" });
        var manual = (await h.UploadAsync("manual", null, name: "generator.pdf", category: "Manual", link: asset)).Document;
        await h.Links.LinkAsync(manual.Id, new RecordRef("Maintenance", "Work Order", "wo-9", "WO-0009", "Generator service"), Asha, default);

        var record = await h.Links.ForRecordAsync("Asset360", "Asset", "a-2", Asha, default);
        var row = Assert.Single(record.Documents);
        Assert.Equal("Asset360 – Assets", row.LinkedFrom);
        Assert.Equal("Active", row.Status);
        Assert.Equal("AST-0002", record.Record!.Reference);
        Assert.Equal("Chennai", record.Record.Info["Site"]);

        Assert.NotEmpty(await h.Links.HistoryAsync("Asset360", "Asset", "a-2", null, Asha, default));
        var related = Assert.Single(await h.Links.RelatedAsync("Asset360", "Asset", "a-2", Asha, default));
        Assert.Contains("WO-0009", related.ToString());
    }
}
