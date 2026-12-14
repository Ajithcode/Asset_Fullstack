using System.Text;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.SignatureEngine;

[Collection(MongoCollection.Name)]
public sealed class SignatureEngineTests(MongoFixture mongo)
{
    private const string Key = "a-test-seal-key-that-is-long-enough-123";

    private static PlatformCaller Person(string name, string[] actions, string role = "Technician") =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant(), $"{name.ToLowerInvariant()}@a360.test"], [role], false, false),
            new CallerAccess(null, false, [new ModuleAccess(PlatformAccess.PermissionModule, actions.ToList())], [role]), "c1", "t1");

    private static readonly PlatformCaller Asha = Person("Asha", [A360Actions.View, A360Actions.Create, A360Actions.Edit]);
    private static readonly PlatformCaller Ben = Person("Ben", [A360Actions.View], "Inspector");
    private static readonly PlatformCaller Mira = Person("Mira", [A360Actions.View, A360Actions.Create, A360Actions.Edit, A360Actions.Delete], "Manager");
    private static readonly PlatformCaller Lee = Person("Lee", [], "QA");
    private static readonly PlatformCaller Omar = Person("Omar", [], "Contractor");
    private static readonly PlatformCaller Service = new(PlatformActor.System("maintenance"), CallerAccess.System("maintenance"), "c1", null);
    private static readonly SigningContext Here = new("10.0.0.7", "tests");

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private sealed class Harness
    {
        public required IMongoDatabase Database { get; init; }
        public required DocumentStorageService Documents { get; init; }
        public required DocumentVersionService Versions { get; init; }
        public required SignatureService Signatures { get; init; }
        public required StampService Stamps { get; init; }
        public required SignatureRequestService Requests { get; init; }
        public required ElectronicSignatureRepository SignatureStore { get; init; }

        public async Task<PlatformDocument> DocumentAsync(string text = "procedure v1", string? visibility = null) =>
            (await Documents.UploadAsync(new UploadDocumentCommand(new MemoryStream(Encoding.UTF8.GetBytes(text)), "procedure.pdf", "Lockout procedure",
                Visibility: visibility), Asha, default)).Document;

        public Task<StampDesign> StampAsync(string code, string text, List<string>? users = null, List<string>? roles = null, string? sub = "{DATE} · {USER}") =>
            Stamps.SaveAsync(new StampDesign { ClientId = "c1", Status = StampDesignStatus.Active },
                new SaveStampCommand(code, text, null, null, text, sub, null, null, "#B00020", true, -8, users, roles), Mira, default);

        public async Task<List<string>> NoticesAsync() =>
            (await Database.GetCollection<BsonDocument>(MongoOutbox.CollectionName).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
                .Select(d => d["_id"].AsString).Where(id => id.StartsWith("signature-request:")).ToList();
    }

    private async Task<Harness> HarnessAsync(string? sealKey = Key, IMongoDatabase? database = null)
    {
        database ??= mongo.NewDatabase();
        if (await database.GetCollection<BsonDocument>(PlatformUsers.Collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty) == 0)
        {
            await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
                new[] { "Ben", "Mira", "Lee", "Asha" }.Select(n => new BsonDocument
                {
                    { "user_id", $"U-{n.ToLowerInvariant()}" }, { "username", n.ToLowerInvariant() }, { "email", $"{n.ToLowerInvariant()}@a360.test" }, { "name", n },
                    { "status", "Active" }
                }));
        }

        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var documents = new PlatformDocumentRepository(database);
        var versions = new DocumentVersionRepository(database);
        var links = new DocumentLinkRepository(database);
        var records = new DocumentRecords(documents, new DocumentActivityRepository(database));
        var files = new DocumentFileStore(database);
        var storage = new DocumentStorageService(mongo.Client, records, versions, links, files, new DocumentNumbers(numbering), new DocumentEngineSettings());
        await versions.CreateIndexesAsync();

        var settings = new SignatureEngineSettings { SealKey = sealKey };
        var signatureStore = new ElectronicSignatureRepository(database);
        var stampDesigns = new StampDesignRepository(database);
        var impressions = new StampImpressionRepository(database);
        var requestStore = new SignatureRequestRepository(database);
        await stampDesigns.CreateIndexesAsync();
        var numbers = new SignatureNumbers(numbering);
        var seal = new SignatureSeal(settings, new SignatureKeyStore(database), NullLogger<SignatureSeal>.Instance);
        var subjects = new SignatureSubjects(records, versions);
        var users = new PlatformUsers(database);
        var signatures = new SignatureService(signatureStore, new SignatureProfileRepository(database), subjects, seal, numbers, settings);
        var stamps = new StampService(stampDesigns, impressions, subjects, seal, numbers, users);
        return new Harness
        {
            Database = database, Documents = storage, Versions = new DocumentVersionService(mongo.Client, records, versions, files, storage),
            Signatures = signatures, Stamps = stamps, SignatureStore = signatureStore,
            Requests = new SignatureRequestService(mongo.Client, requestStore, signatures, stamps, stampDesigns, subjects, records, versions, files, numbers,
                new SignatureNotifier(new MongoOutbox(database, "tests"), settings), users)
        };
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    [Fact]
    public async Task A_signature_is_sealed_to_the_document_version_and_shows_tampering_and_later_versions()
    {
        var h = await HarnessAsync();
        var document = await h.DocumentAsync();
        var signature = await h.Signatures.SignAsync(new SubjectInput(document.Id), "reviewed", "Checked steps 1-9", Here, Ben, default);

        Assert.Equal(("SIG-000001", "Reviewed", 1, document.Sha256, "10.0.0.7"),
            (signature.Number, signature.Meaning, signature.Subject.DocumentVersion, signature.Subject.ContentHash, signature.IpAddress));
        var check = await h.Signatures.VerifyAsync(signature.Id, Ben, default);
        Assert.Equal((true, SubjectCheck.Current), (check.Valid, check.Content));
        Assert.Equal(signature.Id, (await h.Signatures.SignAsync(new SubjectInput(document.Id), "Reviewed", "again", Here, Ben, default)).Id);

        await h.Versions.AddAsync(document.Id, new AddVersionCommand(new MemoryStream("procedure v2"u8.ToArray()), "procedure.pdf", null), Asha, default);
        check = await h.Signatures.VerifyAsync(signature.Id, Ben, default);
        Assert.Equal((true, SubjectCheck.OlderVersion), (check.Valid, check.Content));
        Assert.Contains(check.Notes, n => n.Contains("now at version 2"));

        await h.Database.GetCollection<BsonDocument>(ElectronicSignatureRepository.CollectionName)
            .UpdateOneAsync(new BsonDocument("_id", ObjectId.Parse(signature.Id)), new BsonDocument("$set", new BsonDocument("meaning", "Approved")));
        check = await h.Signatures.VerifyAsync(signature.Id, Ben, default);
        Assert.Equal((false, false), (check.Valid, check.SealIntact));

        Assert.Equal(403, await StatusOf(() => h.Signatures.SignAsync(new SubjectInput(document.Id), null, null, Here, Service, default)));
        var restricted = await h.DocumentAsync("secret", DocumentVisibility.Restricted);
        Assert.Equal(404, await StatusOf(() => h.Signatures.SignAsync(new SubjectInput(restricted.Id), null, null, Here, Ben, default)));
    }

    [Fact]
    public async Task Record_signatures_bind_to_the_content_given_and_only_the_signer_revokes()
    {
        var h = await HarnessAsync();
        var record = new SubjectInput(Module: "Maintenance", RecordType: "Work Order", RecordId: "wo-1", Reference: "WO-2026-001", Content: "{\"status\":\"Done\"}");
        var signature = await h.Signatures.SignAsync(record, "Verified", null, Here, Lee, default);
        Assert.True(signature.Subject.ContentBound);
        Assert.Equal(SignatureText.Sha256("{\"status\":\"Done\"}"), signature.Subject.ContentHash);
        Assert.Equal((true, SubjectCheck.NotChecked), ((await h.Signatures.VerifyAsync(signature.Id, Lee, default)).Valid, (await h.Signatures.VerifyAsync(signature.Id, Lee, default)).Content));

        var bare = await h.Signatures.SignAsync(record with { Content = null }, "Verified", null, Here, Lee, default);
        Assert.False(bare.Subject.ContentBound);
        Assert.NotEqual(signature.Id, bare.Id);
        Assert.Equal(2, (await h.Signatures.ForSubjectAsync(record, Ben, default)).Count);
        Assert.Empty(await h.Signatures.ForSubjectAsync(record, Omar, default));

        Assert.Equal(403, await StatusOf(() => h.Signatures.RevokeAsync(signature.Id, "no", Ben, new SignatureRequestRepository(h.Database), default)));
        Assert.Equal(400, await StatusOf(() => h.Signatures.RevokeAsync(signature.Id, " ", Lee, new SignatureRequestRepository(h.Database), default)));
        await h.Signatures.RevokeAsync(signature.Id, "Signed the wrong work order", Lee, new SignatureRequestRepository(h.Database), default);
        var check = await h.Signatures.VerifyAsync(signature.Id, Lee, default);
        Assert.Equal((false, true, SignatureStatus.Revoked), (check.Valid, check.SealIntact, check.Status));
    }

    [Fact]
    public async Task The_profile_picture_is_copied_into_signatures_and_the_database_key_survives_a_restart()
    {
        var database = mongo.NewDatabase();
        var h = await HarnessAsync(sealKey: null, database: database);
        Assert.Equal(400, await StatusOf(() => h.Signatures.SaveProfileAsync(new SaveProfileCommand("Lee W", null, null, Convert.ToBase64String("GIF89a"u8.ToArray()), null), Lee, default)));
        await h.Signatures.SaveProfileAsync(new SaveProfileCommand("Lee Wong", "LW", "QA Lead", "data:image/png;base64," + Convert.ToBase64String(Png), null), Lee, default);

        var signature = await h.Signatures.SignAsync(new SubjectInput(Module: "Inspection", RecordType: "Report", RecordId: "r-1"), null, null, Here, Lee, default);
        Assert.Equal(("Lee Wong", "db-default"), (signature.Signer, signature.SealKeyId));
        Assert.Equal(Png, signature.Image);

        await h.Signatures.SaveProfileAsync(new SaveProfileCommand(null, null, null, null, null, ClearImages: true), Lee, default);
        var restarted = await HarnessAsync(sealKey: null, database: database);
        Assert.True((await restarted.Signatures.VerifyAsync(signature.Id, Lee, default)).Valid);
        var configured = await HarnessAsync(sealKey: Key, database: database);
        Assert.True((await configured.Signatures.VerifyAsync(signature.Id, Lee, default)).Valid);
        var other = await HarnessAsync(sealKey: Key, database: database);
        var withConfigured = await other.Signatures.SignAsync(new SubjectInput(Module: "Inspection", RecordType: "Report", RecordId: "r-2"), null, null, Here, Lee, default);
        var unknownKey = await HarnessAsync(sealKey: Key.Replace('a', 'b'), database: database);
        var check = await unknownKey.Signatures.VerifyAsync(withConfigured.Id, Lee, default);
        Assert.Equal((false, false), (check.Valid, check.KeyAvailable));
    }

    [Fact]
    public async Task Stamps_check_their_design_limit_who_uses_them_and_draw_safe_svg()
    {
        var h = await HarnessAsync();
        Assert.Contains("Colour", (await Assert.ThrowsAsync<PlatformException>(() => h.Stamps.SaveAsync(new StampDesign { ClientId = "c1" },
            new SaveStampCommand(null, "x", null, null, "OK", null, null, null, "red", null, null, null, null), Mira, default))).Message);
        Assert.Contains("Ring text", (await Assert.ThrowsAsync<PlatformException>(() => h.Stamps.SaveAsync(new StampDesign { ClientId = "c1" },
            new SaveStampCommand(null, "x", null, null, "OK", null, "ACME", "Rectangle", null, null, null, null, null), Mira, default))).Message);

        var qc = await h.StampAsync("QC-PASS", "QC PASSED", roles: ["QA"]);
        var open = await h.StampAsync(null!, "RECEIVED", sub: "<script>alert(1)</script> {REFERENCE}");
        Assert.Equal("STP-001", open.Code);
        var record = new SubjectInput(Module: "Inspection", RecordType: "Report", RecordId: "r-9", Reference: "INS-0009");

        Assert.False(StampService.CanApply(qc, Asha));
        Assert.Equal(403, await StatusOf(() => h.Stamps.ApplyAsync(new ApplyStampCommand(null, "qc-pass", record, 1, 0.8, 0.1, null), Asha, default)));
        var impression = await h.Stamps.ApplyAsync(new ApplyStampCommand(null, "QC-PASS", record, 1, 0.8, 0.1, "Batch 4"), Lee, default);
        Assert.Equal($"{DateTime.UtcNow:dd MMM yyyy} · Lee", impression.SubText);
        Assert.True((await h.Stamps.VerifyAsync(impression.Id, Lee, default)).Valid);

        Assert.Equal(403, await StatusOf(() => h.Stamps.ApplyAsync(new ApplyStampCommand(open.Id, null, record, null, null, null, null), Lee, default)));
        var received = await h.Stamps.ApplyAsync(new ApplyStampCommand(open.Id, null, record, null, null, null, null), Asha, default);
        var svg = StampService.Svg(received);
        Assert.DoesNotContain("<script>", svg);
        Assert.Contains("&lt;script&gt;", svg);
        Assert.Contains("INS-0009", svg);
        Assert.Contains("#B00020", StampService.Svg(qc));

        Assert.Equal(403, await StatusOf(() => h.Stamps.RevokeAsync(impression.Id, "wrong batch", Asha, default)));
        await h.Stamps.RevokeAsync(impression.Id, "Wrong batch", Mira, default);
        Assert.False((await h.Stamps.VerifyAsync(impression.Id, Lee, default)).Valid);
        Assert.Equal(2, (await h.Stamps.ForSubjectAsync(record, Ben, default)).Count);
    }

    [Fact]
    public async Task Approval_goes_order_by_order_and_completes_with_the_stamp()
    {
        var h = await HarnessAsync();
        var document = await h.DocumentAsync();
        await h.StampAsync("APPROVED", "APPROVED");
        var signers = new List<SignerInput> { new("User", "ben", 1, "Reviewed"), new("User", "mira@a360.test", 1, null), new("Role", "QA", 2, "Approved") };

        Assert.Equal(403, await StatusOf(() => h.Requests.CreateAsync(new CreateSignatureRequestCommand(null, null, new SubjectInput(document.Id), signers, null, null, null), Ben, default)));
        var created = await h.Requests.CreateAsync(
            new CreateSignatureRequestCommand("Approve lockout procedure", "Please check", new SubjectInput(document.Id), signers, DateTime.UtcNow.AddDays(2), "approved", null),
            Asha, default);
        var id = created.Request.Id;
        Assert.Equal(("SGR-000001", "APPROVED"), (created.Request.Number, created.Request.CompletionStampCode));
        Assert.Equal([RequestSignerStatus.Pending, RequestSignerStatus.Pending, RequestSignerStatus.Waiting], created.Request.Signers.Select(s => s.Status));
        Assert.Single(await h.Requests.SearchAsync("mine", null, false, null, null, 50, Ben, default));
        Assert.Empty(await h.Requests.SearchAsync("mine", null, false, null, null, 50, Lee, default));

        Assert.Equal(409, await StatusOf(() => h.Requests.SignAsync(id, null, Here, Lee, default)));
        Assert.Equal(404, await StatusOf(() => h.Requests.SignAsync(id, null, Here, Omar, default))); // not involved: not even shown
        var afterBen = await h.Requests.SignAsync(id, "Looks right", Here, Ben, default);
        Assert.Equal(409, await StatusOf(() => h.Signatures.RevokeAsync(afterBen.Signers[0].SignatureId!, "oops", Ben, new SignatureRequestRepository(h.Database), default)));
        Assert.Equal(403, await StatusOf(() => h.Requests.SignAsync(id, null, Here, Ben, default)));
        var afterMira = await h.Requests.SignAsync(id, null, Here, Mira, default);
        Assert.Equal((SignatureRequestStatus.InProgress, RequestSignerStatus.Pending), (afterMira.Status, afterMira.Signers[2].Status));
        Assert.Single(await h.Requests.SearchAsync("mine", null, false, null, null, 50, Lee, default));

        var done = await h.Requests.SignAsync(id, null, Here, Lee, default);
        Assert.Equal(SignatureRequestStatus.Completed, done.Status);
        Assert.NotNull(done.CompletionImpressionId);
        var impression = await h.Stamps.GetImpressionAsync(done.CompletionImpressionId!, Asha, default);
        Assert.Equal(("APPROVED", "Asha (on completion of SGR-000001)"), (impression.StampCode, impression.AppliedBy));
        var signed = await h.SignatureStore.ForSubjectAsync("c1", new SubjectQuery(DocumentId: document.Id));
        Assert.Equal(["Reviewed", "Approved", "Approved"], signed.Select(s => s.Meaning));
        Assert.All(signed, s => Assert.Equal("SGR-000001", s.RequestNumber));
        Assert.Equal(409, await StatusOf(() => h.Requests.CancelAsync(id, null, Asha, default)));

        var notices = await h.NoticesAsync();
        Assert.Equal(3, notices.Count);
        Assert.Contains(notices, n => n.EndsWith(":outcome"));
    }

    [Fact]
    public async Task A_decline_ends_the_request_and_a_changed_document_cant_be_signed()
    {
        var h = await HarnessAsync();
        var document = await h.DocumentAsync();
        var signers = new List<SignerInput> { new("User", "ben", 1, null), new("User", "mira", 2, null) };
        var first = (await h.Requests.CreateAsync(new CreateSignatureRequestCommand(null, null, new SubjectInput(document.Id), signers, null, null, null), Asha, default)).Request;

        Assert.Equal(400, await StatusOf(() => h.Requests.DeclineAsync(first.Id, null, Ben, default)));
        var declined = await h.Requests.DeclineAsync(first.Id, "Step 4 is wrong", Ben, default);
        Assert.Equal((SignatureRequestStatus.Declined, RequestSignerStatus.Skipped), (declined.Status, declined.Signers[1].Status));
        Assert.Empty(declined.PendingKeys);
        Assert.Equal(409, await StatusOf(() => h.Requests.SignAsync(first.Id, null, Here, Mira, default)));

        var second = (await h.Requests.CreateAsync(new CreateSignatureRequestCommand(null, null, new SubjectInput(document.Id), signers, null, null, null), Asha, default)).Request;
        await h.Versions.AddAsync(document.Id, new AddVersionCommand(new MemoryStream("procedure v2"u8.ToArray()), "procedure.pdf", "fix step 4"), Asha, default);
        Assert.Contains("changed since the request", (await Assert.ThrowsAsync<PlatformException>(() => h.Requests.SignAsync(second.Id, null, Here, Ben, default))).Message);
        Assert.Equal(403, await StatusOf(() => h.Requests.CancelAsync(second.Id, null, Ben, default)));
        Assert.Equal(SignatureRequestStatus.Cancelled, (await h.Requests.CancelAsync(second.Id, "New version", Asha, default)).Status);

        // A restricted document: the signers may read and sign the requested version, nothing else of it.
        var restricted = await h.DocumentAsync("secret v1", DocumentVisibility.Restricted);
        var third = await h.Requests.CreateAsync(new CreateSignatureRequestCommand(null, null, new SubjectInput(restricted.Id), signers, null, null, null), Asha, default);
        Assert.Empty(third.Warnings);
        Assert.Equal(404, await StatusOf(() => h.Documents.OpenAsync(restricted.Id, null, Ben, default)));
        await using (var content = (await h.Requests.OpenDocumentAsync(third.Request.Id, Ben, default)).Content)
        {
            Assert.Equal("secret v1", await new StreamReader(content).ReadToEndAsync());
        }

        Assert.Equal(404, await StatusOf(() => h.Requests.OpenDocumentAsync(third.Request.Id, Omar, default)));
        Assert.Equal(SignatureRequestStatus.InProgress, (await h.Requests.SignAsync(third.Request.Id, null, Here, Ben, default)).Status);
        var bare = await h.Requests.CreateAsync(new CreateSignatureRequestCommand(null, null,
            new SubjectInput(Module: "WIP / Operations", RecordType: "Project", RecordId: "p-1"), signers, null, null, null), Asha, default);
        Assert.Single(bare.Warnings);
        Assert.Contains(NotificationEventTypes.SignatureRequestDeclined, NotificationEventTypes.All);
    }
}
