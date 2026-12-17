using System.Text;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.SignatureEngine;

/// <summary>Digital Signature signing requests, Approval requests, workflows and the New Stamp form.</summary>
[Collection(MongoCollection.Name)]
public sealed class SignatureScreensTests(MongoFixture mongo)
{
    private static PlatformCaller Person(string name, string[] actions, string role = "Technician") =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant(), $"{name.ToLowerInvariant()}@a360.test"], [role], false, false),
            new CallerAccess(null, false, [new ModuleAccess(PlatformAccess.PermissionModule, actions.ToList())], [role]), "c1", "t1");

    private static readonly PlatformCaller Mira = Person("Mira", [A360Actions.View, A360Actions.Create, A360Actions.Edit, A360Actions.Delete], "Manager");
    private static readonly PlatformCaller Ben = Person("Ben", [A360Actions.View], "Inspector");
    private static readonly PlatformCaller Lee = Person("Lee", [], "QA");
    private static readonly SigningContext Here = new("10.0.0.7", "tests");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private sealed record Harness(
        ScreenRequestService Screens, SignatureRequestService Core, StampService Stamps, SigningWorkflowRepository Workflows, StampImpressionRepository Impressions,
        SignatureRequestRepository Requests, DocumentStorageService Documents);

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(new[] { "Ben", "Mira", "Lee" }.Select(n => new BsonDocument
        {
            { "user_id", $"U-{n.ToLowerInvariant()}" }, { "username", n.ToLowerInvariant() }, { "email", $"{n.ToLowerInvariant()}@a360.test" }, { "name", n }, { "status", "Active" }
        }));
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var versions = new DocumentVersionRepository(database);
        var records = new DocumentRecords(new PlatformDocumentRepository(database), new DocumentActivityRepository(database));
        var files = new DocumentFileStore(database);
        var storage = new DocumentStorageService(mongo.Client, records, versions, new DocumentLinkRepository(database), files, new DocumentNumbers(numbering), new DocumentEngineSettings());
        var settings = new SignatureEngineSettings { SealKey = "a-test-seal-key-that-is-long-enough-123" };
        var stampDesigns = new StampDesignRepository(database);
        await stampDesigns.CreateIndexesAsync();
        var impressions = new StampImpressionRepository(database);
        var requests = new SignatureRequestRepository(database);
        var workflows = new SigningWorkflowRepository(database);
        await workflows.CreateIndexesAsync();
        var numbers = new SignatureNumbers(numbering);
        var seal = new SignatureSeal(settings, new SignatureKeyStore(database), NullLogger<SignatureSeal>.Instance);
        var subjects = new SignatureSubjects(records, versions);
        var users = new PlatformUsers(database);
        var notifier = new SignatureNotifier(new MongoOutbox(database, "tests"), settings);
        var signatures = new SignatureService(new ElectronicSignatureRepository(database), new SignatureProfileRepository(database), subjects, seal, numbers, settings);
        var stamps = new StampService(stampDesigns, impressions, subjects, seal, numbers, users, new StampImageRepository(database), settings);
        var core = new SignatureRequestService(mongo.Client, requests, signatures, stamps, stampDesigns, subjects, records, versions, files, numbers, notifier, users);
        return new Harness(new ScreenRequestService(mongo.Client, requests, workflows, stampDesigns, subjects, numbers, notifier, users), core, stamps, workflows, impressions,
            requests, storage);
    }

    private static Task<SigningWorkflow> WorkflowAsync(Harness h, string name, string kind, params (string Label, string? Principal)[] steps) =>
        h.Workflows.CreateAsync(new SigningWorkflow
        {
            Code = "SWF-" + name.Length, Name = name, Kind = kind, Status = SigningWorkflowStatus.Active, ClientId = "c1",
            Steps = steps.Select((s, i) => new SigningWorkflowStep { Order = i + 1, Label = s.Label, Principal = s.Principal, SignerType = s.Principal is null ? null : SignerTypes.User }).ToList()
        });

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    [Fact]
    public async Task A_signing_request_is_drafted_sent_and_signed_in_the_workflow_order()
    {
        var h = await HarnessAsync();
        var workflow = await WorkflowAsync(h, "Contract Approval & e-Sign", SignatureRequestKinds.Signing, ("Service Provider", null), ("Client Approver", null));
        var related = new RelatedRecordInput(Display: "AST-0002 (Asset)");

        // Save as Draft with one signer: fine; sending needs both workflow parts.
        var draft = (await h.Screens.CreateAsync(SignatureRequestKinds.Signing, new ScreenRequestCommand("AMC Agreement – Generator", "Maintenance", workflow.Name, null,
            "Annual Maintenance Contract", related, [new SignerEntry("Ben", "ben@a360.test")], Send: false), Mira, default)).Request;
        Assert.Matches(@"^DSR-\d{4}-00001$", draft.Number);
        Assert.Equal(SignatureRequestStatus.Draft, draft.Status);
        Assert.Equal(("AST-0002", "Asset", "AST-0002 (Asset)"), (draft.RelatedRecord!.Reference, draft.RelatedRecord.RecordType, draft.RelatedRecord.Display));
        Assert.Equal(("Asset", "AST-0002"), (draft.Subject.RecordType, draft.Subject.RecordId));
        Assert.Equal("Service Provider", draft.Signers[0].RoleLabel);
        Assert.Equal(400, await StatusOf(() => h.Screens.SendAsync(draft.Id, Mira, default)));
        Assert.Equal(409, await StatusOf(() => h.Core.SignAsync(draft.Id, null, Here, Ben, default)));

        // Unknown people can't sign.
        Assert.Equal(400, await StatusOf(() => h.Screens.UpdateDraftAsync(draft.Id, new ScreenRequestCommand(null, null, null, null, null, null,
            [new SignerEntry("Ben", "ben@a360.test"), new SignerEntry("Zed", "zed@nowhere.test")], Send: false), Mira, default)));

        var sent = (await h.Screens.UpdateDraftAsync(draft.Id, new ScreenRequestCommand(null, null, null, null, null, null,
            [new SignerEntry("Ben", "ben@a360.test"), new SignerEntry(null, "lee@a360.test")], Send: true), Mira, default)).Request;
        Assert.Equal(SignatureRequestStatus.Pending, sent.Status);
        Assert.Equal("In Progress", SigningRequestEndpoints.Display(sent));
        Assert.Equal([RequestSignerStatus.Pending, RequestSignerStatus.Waiting], sent.Signers.Select(s => s.Status));
        Assert.Equal(("Lee", "Client Approver"), (sent.Signers[1].Name, sent.Signers[1].RoleLabel));
        Assert.Equal(409, await StatusOf(() => h.Screens.DeleteDraftAsync(sent.Id, Mira, default)));

        Assert.Equal(409, await StatusOf(() => h.Core.SignAsync(sent.Id, null, Here, Lee, default)));
        await h.Core.SignAsync(sent.Id, "Agreed", Here, Ben, default);
        var done = await h.Core.SignAsync(sent.Id, null, Here, Lee, default);
        Assert.Equal(("Completed", "Completed"), (done.Status, SigningRequestEndpoints.Display(done)));

        var counts = await h.Requests.StatusCountsAsync("c1", SignatureRequestKinds.Signing, null);
        Assert.Equal(1, counts[SignatureRequestStatus.Completed]);
        Assert.Equal(0, await h.Requests.CountAsync(new SignatureRequestQuery("c1", Kind: SignatureRequestKinds.Approval)));
    }

    [Fact]
    public async Task An_approval_request_has_one_approver_a_due_date_and_is_stamped_when_approved()
    {
        var h = await HarnessAsync();
        await h.Stamps.SaveAsync(new StampDesign { ClientId = "c1", Status = StampDesignStatus.Active },
            new SaveStampCommand("APPROVED", "Approved", null, null, "APPROVED", null, null, null, "#1E7B34", null, -8, null, null, IncludeSignerName: true, IncludeDateTime: true),
            Mira, default);
        var workflow = await WorkflowAsync(h, "Standard Approval", SignatureRequestKinds.Approval, ("Approver", null));

        ScreenRequestCommand Form(DateTime? due, string? workflowName = "Standard Approval") =>
            new("Work_Order_0824.pdf", "Maintenance", workflowName, null, null, null, [new SignerEntry(Principal: "ben")], DueAt: due);
        Assert.Equal(400, await StatusOf(() => h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(null), Mira, default)));
        Assert.Equal(400, await StatusOf(() => h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2), null), Mira, default)));

        var created = await h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2)), Mira, default);
        var request = created.Request;
        Assert.Matches(@"^APR-\d{4}-0001$", request.Number);
        Assert.Equal(("Pending", "APPROVED", "Work_Order_0824.pdf"), (SigningRequestEndpoints.Display(request), request.CompletionStampCode, request.DocumentName));
        Assert.Equal(workflow.Id, request.WorkflowId);

        var approved = await h.Core.SignAsync(request.Id, "OK to proceed", Here, Ben, default);
        Assert.Equal("Approved", SigningRequestEndpoints.Display(approved));
        var impression = (await h.Impressions.GetVisibleAsync(approved.CompletionImpressionId!, "c1"))!;
        Assert.StartsWith("By: Mira", impression.SubText);

        var rejected = (await h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2)), Mira, default)).Request;
        Assert.Equal(400, await StatusOf(() => h.Core.DeclineAsync(rejected.Id, " ", Ben, default)));
        Assert.Equal("Rejected", SigningRequestEndpoints.Display(await h.Core.DeclineAsync(rejected.Id, "Wrong site", Ben, default)));

        // Someone without Create permission can't ask.
        Assert.Equal(403, await StatusOf(() => h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2)), Ben, default)));
    }

    [Fact]
    public async Task The_new_stamp_form_sets_category_border_font_and_signer_lines_and_image_stamps_need_a_picture()
    {
        var h = await HarnessAsync();
        var stamp = await h.Stamps.SaveAsync(new StampDesign { ClientId = "c1", Status = StampDesignStatus.Active },
            new SaveStampCommand(null, "Verified", null, null, "VERIFIED", null, null, null, "#4318FF", null, 0, null, null, Category: "Review",
                BorderColor: "#4318ff", BorderStyle: "dashed", Font: "Segoe UI", FontSize: 28, IncludeSignerName: true, IncludeDateTime: true), Mira, default);
        Assert.Equal(("Review", StampTypes.Custom, StampKinds.Text, StampBorderStyles.Dashed, "#4318FF"), (stamp.Category, stamp.Type, stamp.StampKind, stamp.BorderStyle, stamp.BorderColor));
        Assert.Equal("By: {USER}\nOn: {DATE} {TIME}", stamp.SubText);

        var svg = await h.Stamps.SvgAsync(stamp, "Neha Kulkarni", default);
        Assert.Contains("stroke-dasharray", svg);
        Assert.Contains("Segoe UI", svg);
        Assert.Contains("By: Neha Kulkarni", svg);

        Assert.Equal(400, await StatusOf(() => h.Stamps.SaveAsync(new StampDesign { ClientId = "c1" },
            new SaveStampCommand(null, "Seal", null, null, null, null, null, null, "#000000", null, 0, null, null, StampKind: "Image (Logo/Seal)"), Mira, default)));
        Assert.Equal(400, await StatusOf(() => h.Stamps.SaveAsync(new StampDesign { ClientId = "c1" },
            new SaveStampCommand(null, "Bad", null, null, "BAD", null, null, null, "#000000", null, 0, null, null, BorderStyle: "Wavy", FontSize: 99), Mira, default)));
        var seal = await h.Stamps.SaveAsync(new StampDesign { ClientId = "c1", Status = StampDesignStatus.Active },
            new SaveStampCommand(null, "Company seal", null, null, null, null, null, null, "#000000", null, 0, null, null, StampKind: "Image",
                ImageData: "data:image/png;base64," + Convert.ToBase64String(Png)), Mira, default);
        Assert.Equal((StampKinds.Image, "COMPANY SEAL"), (seal.StampKind, seal.Text));
        Assert.Contains("data:image/png;base64", await h.Stamps.SvgAsync(seal, null, default));

        // Applying copies the look, and usage is counted.
        var document = (await h.Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(Encoding.UTF8.GetBytes("amc")), "AMC_Agreement.pdf", "AMC"), Mira, default)).Document;
        var impression = await h.Stamps.ApplyAsync(new ApplyStampCommand(stamp.Id, null, new SubjectInput(document.Id), 1, 0.7, 0.8, null), Mira, default);
        Assert.Equal((StampBorderStyles.Dashed, "Review"), (impression.BorderStyle, impression.Category));
        Assert.StartsWith("By: Mira\nOn: ", impression.SubText);
        var (used, stamped, last) = await h.Impressions.FiguresAsync("c1", DateTime.UtcNow.AddDays(-1));
        Assert.Equal((1L, 1L, true), (used, stamped, last is not null));
        Assert.Equal(1, (await h.Impressions.UsageAsync("c1"))[stamp.Id].Count);
    }
}
