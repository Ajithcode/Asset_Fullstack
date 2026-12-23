using System.Text;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using QuestPDF.Fluent;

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
        SignatureRequestRepository Requests, DocumentStorageService Documents,
        DocumentVersionService Versions, SignedCopyService Copies, SignatureCareService Care, SignatureOptionsRepository Options, IMongoDatabase Database);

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
        var options = new SignatureOptionsRepository(database);
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        return new Harness(new ScreenRequestService(mongo.Client, requests, workflows, stampDesigns, subjects, numbers, notifier, users), core, stamps, workflows, impressions,
            requests, storage, new DocumentVersionService(mongo.Client, records, versions, files, storage),
            new SignedCopyService(new ElectronicSignatureRepository(database), impressions, stamps, options, records, versions, files, NullLogger<SignedCopyService>.Instance),
            new SignatureCareService(options, requests, core, NullLogger<SignatureCareService>.Instance), options, database);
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
        Assert.StartsWith("By: Ben", impression.SubText);  // the approver, not the requester

        var rejected = (await h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2)), Mira, default)).Request;
        Assert.Equal(400, await StatusOf(() => h.Core.DeclineAsync(rejected.Id, " ", Ben, default)));
        Assert.Equal("Rejected", SigningRequestEndpoints.Display(await h.Core.DeclineAsync(rejected.Id, "Wrong site", Ben, default)));

        // Someone without Create permission can't ask.
        Assert.Equal(403, await StatusOf(() => h.Screens.CreateAsync(SignatureRequestKinds.Approval, Form(DateTime.UtcNow.AddDays(2)), Ben, default)));
    }

    private static byte[] Pdf(string text) => Document.Create(d => d.Page(p => p.Content().Text(text))).GeneratePdf();

    private static async Task<int> PagesAsync(byte[] pdf)
    {
        // Taking a page the document doesn't have fails, so the last one that works is the count.
        var folder = Directory.CreateTempSubdirectory("a360-test-");
        try
        {
            var file = Path.Combine(folder.FullName, "x.pdf");
            await File.WriteAllBytesAsync(file, pdf);
            var pages = 0;
            while (pages < 20)
            {
                try { DocumentOperation.LoadFile(file).TakePages($"{pages + 1}").Save(Path.Combine(folder.FullName, $"{pages}.pdf")); }
                catch (Exception) { break; }
                pages++;
            }

            return pages;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static Task<StampDesign> ApprovedStampAsync(Harness h) =>
        h.Stamps.SaveAsync(new StampDesign { ClientId = "c1", Status = StampDesignStatus.Active },
            new SaveStampCommand("APPROVED", "Approved", null, null, "APPROVED", null, null, null, "#1E7B34", null, -8, null, null, IncludeSignerName: true, IncludeDateTime: true), Mira, default);

    [Fact]
    public async Task A_request_sent_back_is_resubmitted_and_a_new_version_is_signed_from_the_start()
    {
        var h = await HarnessAsync();
        await ApprovedStampAsync(h);
        await WorkflowAsync(h, "Two levels", SignatureRequestKinds.Approval, ("Reviewer", "ben"), ("Approver", null));
        var document = (await h.Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(Pdf("v1")), "Plan.pdf", "Plan"), Mira, default)).Document;
        var request = (await h.Screens.CreateAsync(SignatureRequestKinds.Approval, new ScreenRequestCommand("Plan.pdf", "Maintenance", "Two levels", document.Id, null, null,
            [new SignerEntry(Principal: "lee")], DueAt: DateTime.UtcNow.AddDays(2)), Mira, default)).Request;
        await h.Core.SignAsync(request.Id, null, Here, Ben, default);

        Assert.Equal(400, await StatusOf(() => h.Core.SendBackAsync(request.Id, " ", Lee, default)));
        Assert.Equal(403, await StatusOf(() => h.Core.SendBackAsync(request.Id, "x", Ben, default)));
        var back = await h.Core.SendBackAsync(request.Id, "Add the budget", Lee, default);
        Assert.Equal(("Sent Back", 0, "Add the budget"), (SigningRequestEndpoints.Display(back), back.PendingKeys.Count, back.Signers[1].Reason));
        Assert.Equal(409, await StatusOf(() => h.Core.SignAsync(request.Id, null, Here, Lee, default)));
        Assert.Equal(403, await StatusOf(() => h.Core.ResubmitAsync(request.Id, null, Ben, default)));

        // The same document: Ben's signature stays and it is Lee's turn again.
        var again = await h.Core.ResubmitAsync(request.Id, null, Mira, default);
        Assert.Equal((SignatureRequestStatus.InProgress, RequestSignerStatus.Signed, RequestSignerStatus.Pending), (again.Status, again.Signers[0].Status, again.Signers[1].Status));
        Assert.Null(again.Signers[1].Reason);

        // A new version: everybody signs that one.
        await h.Core.SendBackAsync(request.Id, "Still missing", Lee, default);
        await h.Versions.AddAsync(document.Id, new AddVersionCommand(new MemoryStream(Pdf("v2")), "Plan.pdf", "Budget added"), Mira, default);
        again = await h.Core.ResubmitAsync(request.Id, "Budget added", Mira, default);
        Assert.Equal((SignatureRequestStatus.Pending, RequestSignerStatus.Pending, RequestSignerStatus.Waiting), (again.Status, again.Signers[0].Status, again.Signers[1].Status));
        Assert.Null(again.Signers[0].SignatureId);
        Assert.Equal(2, again.Subject.DocumentVersion);
        await h.Core.SignAsync(request.Id, null, Here, Ben, default);
        Assert.Equal(409, await StatusOf(() => h.Copies.SignedAsync(again, h.Core, Mira, default)));
        var done = await h.Core.SignAsync(request.Id, null, Here, Lee, default);
        Assert.Equal("Approved", SigningRequestEndpoints.Display(done));
        Assert.True((await h.Requests.AverageHoursAsync("c1", SignatureRequestKinds.Approval, null)) is >= 0 and < 1);

        // The signed copy: the document, and the signature record unless it is switched off.
        var copy = await h.Copies.SignedAsync(done, h.Core, Lee, default);
        Assert.Equal(("Plan_signed.pdf", 2), (copy.FileName, await PagesAsync(copy.Content)));
        await h.Options.CreateAsync(new SignatureOptions { ClientId = "c1", AuditCertificate = false });
        Assert.Equal(1, await PagesAsync((await h.Copies.SignedAsync(done, h.Core, Lee, default)).Content));

        // The people told: Lee's turns (3 times) under their own keys, and Mira of both returns.
        var keys = (await h.Database.GetCollection<BsonDocument>(MongoOutbox.CollectionName).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync()).Select(d => d["_id"].AsString).ToList();
        Assert.Equal(2, keys.Count(k => k.Contains(":SentBack:")));
        Assert.Equal(2, keys.Count(k => k.Contains(":again:")));
        Assert.Equal(2, keys.Count(k => k.Contains(":ask:2:")));
    }

    [Fact]
    public void Pictures_and_ring_text_use_the_link_the_pdf_library_reads()
    {
        var picture = StampRenderer.Svg("SEAL", null, null, StampShapes.Rounded, "#15803D", false, 0, StampLook.Classic with { Image = [1, 2, 3] });
        var ring = StampRenderer.Svg("SEAL", null, "Acme works", StampShapes.Circle, "#15803D", false, 0, StampLook.Classic);
        foreach (var svg in new[] { picture, ring })
        {
            Assert.Contains(" xlink:href=", svg);
            Assert.DoesNotContain(" href=", svg);
            Assert.NotNull(System.Xml.Linq.XDocument.Parse(svg).Root);
        }
    }

    [Fact]
    public async Task Stamps_are_drawn_on_a_copy_of_the_pdf_and_other_files_are_refused()
    {
        var h = await HarnessAsync();
        var stamp = await ApprovedStampAsync(h);
        var pdf = (await h.Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(Pdf("amc")), "AMC Agreement.pdf", "AMC"), Mira, default)).Document;
        Assert.Equal(409, await StatusOf(() => h.Copies.StampedAsync(pdf.Id, Mira, default)));
        await h.Stamps.ApplyAsync(new ApplyStampCommand(stamp.Id, null, new SubjectInput(pdf.Id), 1, 0.7, 0.8, null), Mira, default);
        var copy = await h.Copies.StampedAsync(pdf.Id, Mira, default);
        Assert.Equal(("AMC_Agreement_stamped.pdf", 1), (copy.FileName, await PagesAsync(copy.Content)));
        Assert.Equal(400, await StatusOf(() => h.Copies.CheckPageAsync(pdf.Id, 9, Mira, default)));
        await h.Copies.CheckPageAsync(pdf.Id, 1, Mira, default);
        await h.Stamps.ApplyAsync(new ApplyStampCommand(stamp.Id, null, new SubjectInput(pdf.Id), 9, null, null, null), Mira, default);
        Assert.Equal(409, await StatusOf(() => h.Copies.StampedAsync(pdf.Id, Mira, default)));

        // Small faults are repaired, as every PDF reader does; stamps without a place don't cover each other.
        var faulty = Encoding.Latin1.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]/Contents 4 0 R>>endobj\n4 0 obj<</Length 99>>stream\nq Q\nendstream\nendobj\ntrailer<</Size 5/Root 1 0 R>>\n%%EOF");
        var old = (await h.Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(faulty), "old.pdf", "Old"), Mira, default)).Document;
        for (var i = 0; i < 2; i++) await h.Stamps.ApplyAsync(new ApplyStampCommand(stamp.Id, null, new SubjectInput(old.Id), 1, null, null, null), Mira, default);
        Assert.Equal(1, await PagesAsync((await h.Copies.StampedAsync(old.Id, Mira, default)).Content));
        var places = Enumerable.Range(0, 15).Select(SignedCopyService.Place).ToList();
        Assert.All(places, p => Assert.All(places.Where(o => o != p), o => Assert.True(Math.Abs(o.X - p.X) * 595 >= 170 || Math.Abs(o.Y - p.Y) * 842 >= 130)));
        Assert.Equal(15, places.Distinct().Count());
        Assert.All(places, p => Assert.True(p.X is > 0.1 and < 0.9 && p.Y is > 0.1 and < 0.9));

        var text = (await h.Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(Encoding.UTF8.GetBytes("x")), "a.txt", "A"), Mira, default)).Document;
        await h.Stamps.ApplyAsync(new ApplyStampCommand(stamp.Id, null, new SubjectInput(text.Id), null, null, null, null), Mira, default);
        Assert.Equal(409, await StatusOf(() => h.Copies.StampedAsync(text.Id, Mira, default)));
    }

    [Fact]
    public async Task Parallel_signers_are_asked_together_reminded_and_the_request_expires()
    {
        var h = await HarnessAsync();
        var workflow = await WorkflowAsync(h, "Handover", SignatureRequestKinds.Signing, ("Issuer", null), ("Receiver", null));
        workflow.Mode = SigningModes.Parallel;
        await h.Workflows.UpdateAsync(workflow.Id, workflow);
        var request = (await h.Screens.CreateAsync(SignatureRequestKinds.Signing, new ScreenRequestCommand("Handover", "Assets", "Handover", null, "Form", null,
            [new SignerEntry(Email: "ben@a360.test"), new SignerEntry(Email: "lee@a360.test")]), Mira, default)).Request;
        Assert.All(request.Signers, s => Assert.Equal(RequestSignerStatus.Pending, s.Status));
        await h.Core.SignAsync(request.Id, null, Here, Lee, default);
        Assert.Equal(1, (await h.Requests.WorkflowCountsAsync("c1"))[workflow.Id]);

        // Nothing happens until the client has saved its settings.
        var now = DateTime.UtcNow;
        Assert.Equal(0, await h.Care.ScanAsync(now.AddDays(30), default));
        await h.Options.CreateAsync(new SignatureOptions { ClientId = "c1", ReminderDays = 2, ExpiryDays = 10 });
        Assert.Equal(0, await h.Care.ScanAsync(now.AddDays(1), default));
        Assert.Equal(1, await h.Care.ScanAsync(now.AddDays(2.1), default));
        Assert.Equal(0, await h.Care.ScanAsync(now.AddDays(3), default));
        var asked = (await h.Requests.GetVisibleAsync(request.Id, "c1"))!;
        Assert.Equal(("Reminded", "Ben"), (asked.History[^1].Action, asked.History[^1].Remark));
        Assert.Equal(1, await h.Care.ScanAsync(now.AddDays(10.1), default));
        var closed = (await h.Requests.GetVisibleAsync(request.Id, "c1"))!;
        Assert.Equal((SignatureRequestStatus.Cancelled, "Expired", RequestSignerStatus.Skipped), (closed.Status, closed.History[^1].Action, closed.Signers[0].Status));
        Assert.Equal(0, await h.Care.ScanAsync(now.AddDays(20), default));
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
