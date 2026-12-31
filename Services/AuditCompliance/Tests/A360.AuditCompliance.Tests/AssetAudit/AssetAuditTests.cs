using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using A360.Asset.Domain.Entities;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.AssetAudit;

public abstract class AuditTest : IAsyncLifetime
{
    protected AuditHost Host { get; } = new();
    protected static readonly object[] Photo = [new { Name = "a.jpg", Kind = "asset", Url = "/media/a.jpg" }];

    public Task InitializeAsync() => Host.InitializeAsync();

    public Task DisposeAsync() => Host.DisposeAsync();

    protected Task<JsonNode> Check(string code, string id, object result, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss") => Host.PutAsync($"verification/{code}/assets/{id}/result", result, expected, user);

    /// <summary>AST-1 moved, AST-2 worse, AST-3 missing, AST-4 and AST-5 fine, one extra; completed.</summary>
    protected async Task<string> CompletedAsync()
    {
        var code = await Host.CreateAsync();
        await Check(code, "AST-1", new { Status = "Variance", Remarks = "Moved", FoundLocation = "North Plant - Store", Evidence = Photo });
        await Check(code, "AST-2", new { Status = "Variance", Remarks = "Dented", FoundCondition = "Poor", Evidence = Photo });
        await Check(code, "AST-3", new { Status = "Not Found", Remarks = "Gone" });
        await Host.PostAsync($"verification/{code}/assets/bulk-verify", new { Ids = new[] { "AST-4", "AST-5" } });
        await Host.PostAsync($"verification/{code}/extras", new { Name = "Printer", Serial = "NEW-1", Location = "North Plant - Hall", Condition = "Good" }, HttpStatusCode.Created);
        await Host.PostAsync($"campaigns/{code}/complete");
        return code;
    }

    protected async Task<Dictionary<string, JsonNode>> ReconAsync(string code) => (await Host.GetAsync($"reconciliation?campaign={code}&pageSize=100"))["rows"]!.AsArray().ToDictionary(r => (string)r!["key"]!, r => r!);

    protected static async Task<string> TextAsync(HttpResponseMessage response) => await response.Content.ReadAsStringAsync();
}

public sealed class CampaignTests : AuditTest
{
    [Fact]
    public async Task Goes_from_draft_to_completed_with_numbers_worked_out_from_the_results()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign(status: "Draft"));
        Assert.Matches(@"^AUD-\d{4}-001$", code);
        await Host.PostAsync($"campaigns/{code}/complete", expected: HttpStatusCode.Conflict);
        await Host.PostAsync($"campaigns/{code}/plan");
        var started = await Host.PostAsync($"campaigns/{code}/start");
        Assert.Equal(5, (int)started["totalAssets"]!); // the disposed one is left out
        await Host.PostAsync($"campaigns/{code}/start", expected: HttpStatusCode.Conflict);

        await Check(code, "AST-1", new { Status = "Verified" });
        await Check(code, "AST-3", new { Status = "Not Found", Remarks = "Gone" });
        Assert.Equal(40, (double)(await Host.GetAsync($"campaigns/{code}"))["progress"]!);
        await Host.PostAsync($"campaigns/{code}/complete", expected: HttpStatusCode.Conflict);
        var done = await Host.PostAsync($"campaigns/{code}/complete", new { AcceptUnchecked = true });
        Assert.Equal(("Completed", 100d, 50d), ((string)done["status"]!, (double)done["progress"]!, (double)done["accuracy"]!));

        var findings = (await Host.GetAsync("findings")).AsArray();
        Assert.Equal(["1 asset not found", "Accuracy 50% is below the 98% allowed"], findings.Select(f => (string)f!["finding"]!));
        Assert.Equal("Resolved", (string)(await Host.PutAsync($"findings/{findings[0]!["id"]}/status", new { Status = "Resolved" }))["status"]!);
        await Host.SendAsync(HttpMethod.Delete, $"campaigns/{code}", expected: HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Scope_and_locations_choose_the_assets()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign("IT, Office", "North Plant"));
        var rows = (await Host.GetAsync($"verification/{code}/assets"))["rows"]!.AsArray();
        Assert.Equal(["AST-1", "AST-2", "AST-3"], rows.Select(r => (string)r!["id"]!));
        var refused = await Host.PostAsync("campaigns", AuditHost.Campaign("Vehicles"), HttpStatusCode.BadRequest);
        Assert.Contains("No registered asset matches", refused.ToJsonString());
        Assert.Equal(1, (int)(await Host.GetAsync("campaigns"))["total"]!);
        await Host.PutAsync($"campaigns/{code}", AuditHost.Campaign("Plant", "North Plant"), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Form_is_checked()
    {
        var errors = (await Host.PostAsync("campaigns", new { Start = "2026-05-10", End = "2026-05-01", Type = "Nonsense" }, HttpStatusCode.BadRequest))["errors"]!.AsObject();
        Assert.Equal(["End", "Locations", "Name", "Scope", "Type"], errors.Select(e => e.Key).Order());
    }

    [Fact]
    public async Task Lists_filters_summarises_duplicates_and_exports()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign(name: "=1+1, plan", status: "Planned"));
        var copy = await Host.PostAsync($"campaigns/{code}/duplicate", expected: HttpStatusCode.Created);
        Assert.Equal(("=1+1, plan (Copy)", "Draft"), ((string)copy["name"]!, (string)copy["status"]!));
        Assert.Equal(1, (int)(await Host.GetAsync("campaigns?status=Planned&period=This Year&location=North Plant"))["total"]!);
        Assert.Equal(0, (int)(await Host.GetAsync("campaigns?search=zzz"))["total"]!);
        var summary = await Host.GetAsync("campaigns/summary");
        Assert.Equal((1, 1), ((int)summary["total"]!, (int)summary["draft"]!));
        Assert.Null(summary["accuracy"]);
        var csv = await TextAsync(await Host.RawAsync(HttpMethod.Get, $"campaigns/export?codes={code}"));
        Assert.Contains("\"'=1+1, plan\"", csv);
        Assert.DoesNotContain("(Copy)", csv);
        Assert.Equal("Verify All Assets at All Locations", (string)(await Host.GetAsync("campaigns/tasks"))[0]!["task"]!);
        await Host.PostAsync($"campaigns/{code}/start");
        Assert.Equal(["North Plant", "South Plant"], (await Host.GetAsync("campaigns/tasks")).AsArray().Select(t => (string)t!["location"]!));
        Assert.Equal("Meera Nair", (string)(await Host.GetAsync("campaigns/options"))["owners"]![0]!["name"]!);
        Assert.Equal(5, (await Host.GetAsync("campaigns/templates")).AsArray().Count);
        await Host.SendAsync(HttpMethod.Delete, $"campaigns/{code}", expected: HttpStatusCode.NoContent);
        await Host.SendAsync(HttpMethod.Get, $"campaigns/{code}", expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Numbers_continue_those_of_the_audits_in_Assets()
    {
        await Host.Db.GetCollection<BsonDocument>("AssetRegistration").CountDocumentsAsync(new BsonDocument());
        var first = await Host.CreateAsync(AuditHost.Campaign(status: "Draft"));
        using var scope = Host.Services.CreateScope();
        var next = await scope.ServiceProvider.GetRequiredService<A360.Repository.Sequences.ISequenceGenerator>().GetNextValueAsync($"asset-audit-{DateTime.UtcNow.Year}");
        Assert.Equal(int.Parse(first[^3..]) + 1, next);
    }

    [Fact]
    public async Task Starting_twice_at_once_takes_the_assets_once()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign(status: "Planned"));
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Host.RawAsync(HttpMethod.Post, $"campaigns/{code}/start")));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.All(answers, a => Assert.True(a.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, a.StatusCode.ToString()));
        Assert.Equal(5, (int)(await Host.GetAsync($"campaigns/{code}"))["totalAssets"]!);
    }

    [Fact]
    public async Task Settings_are_kept_and_auto_close_completes()
    {
        await Host.PutAsync("settings", new { Tolerance = 11 }, HttpStatusCode.BadRequest);
        await Host.PutAsync("settings", new { AutoAdjust = false }, HttpStatusCode.Forbidden, "auditor");
        Assert.True((bool)(await Host.GetAsync("settings"))["autoAdjust"]!);
        var saved = await Host.PutAsync("settings", new { AutoClose = true, Tolerance = 5 });
        Assert.Equal((true, 5d, true), ((bool)saved["autoClose"]!, (double)saved["tolerance"]!, (bool)saved["reminders"]!));
        await Host.PutAsync("settings", new { Tolerance = 4 });
        var code = await Host.CreateAsync(AuditHost.Campaign("Plant"));
        await Host.PostAsync($"verification/{code}/assets/bulk-verify", new { Ids = new[] { "AST-4", "AST-5" } });
        Assert.Equal("Completed", (string)(await Host.GetAsync($"campaigns/{code}"))["status"]!);
    }

    [Fact]
    public async Task Owner_is_reminded_once()
    {
        await Host.CreateAsync();
        for (var i = 0; i < 2; i++)
        {
            using var scope = Host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AuditNotifier>().RemindAsync(default);
        }

        var message = Assert.Single(await Host.Db.GetCollection<BsonDocument>("integration_outbox").Find(new BsonDocument()).ToListAsync());
        Assert.Contains("meera", message.ToString());
    }

    [Fact]
    public async Task Every_read_needs_the_Compliance_permission()
    {
        foreach (var path in new[] { "campaigns", "campaigns/export", "findings", "settings", "verification/campaigns", "reconciliation", "approvals", "approvals/closed" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Host.RawAsync(HttpMethod.Get, path, user: "outsider")).StatusCode);
        }
    }
}

public sealed class VerificationTests : AuditTest
{
    [Fact]
    public async Task Results_are_checked_and_compared_with_the_register()
    {
        var code = await Host.CreateAsync();
        await Check(code, "AST-1", new { Status = "Variance" }, HttpStatusCode.BadRequest);
        await Check(code, "AST-1", new { Status = "Not Found" }, HttpStatusCode.BadRequest);
        Assert.Contains("photo", (await Check(code, "AST-1", new { Status = "Variance", Remarks = "x", FoundCondition = "Poor" }, HttpStatusCode.BadRequest)).ToJsonString());
        await Check(code, "AST-1", new { Status = "Verified", FoundCondition = "Poor" }, HttpStatusCode.BadRequest);
        await Check(code, "AST-1", new { Status = "Variance", Remarks = "x", Evidence = new[] { new { Name = "a", Url = "javascript:alert(1)" } } }, HttpStatusCode.BadRequest);
        await Check(code, "AST-9", new { Status = "Verified" }, HttpStatusCode.NotFound);
        var moved = await Check(code, "AST-1", new { Status = "Variance", Remarks = "Moved", FoundLocationId = "N-Store", Evidence = Photo });
        Assert.Equal(("Location Mismatch", "North Plant - Store", "Pending", "boss"), ((string)moved["variance"]!, (string)moved["foundLocation"]!, (string)moved["approvalStatus"]!, (string)moved["verifiedBy"]!));
        Assert.Equal(1, (int)(await Host.GetAsync($"verification/{code}/assets?tab=exceptions"))["total"]!);
        var again = await Check(code, "AST-1", new { Status = "Verified" });
        Assert.Null(again["approvalStatus"]);
        var summary = await Host.GetAsync($"verification/{code}/summary");
        Assert.Equal((5, 1, 20d), ((int)summary["total"]!, (int)summary["checked"]!, (double)summary["progress"]!));
        Assert.StartsWith("\uFEFFAsset ID,Asset Name,Category,Location,Serial No.,Assigned To,Audit Status,Verified On,Verified By,Remarks\r\nAST-1,Laptop 1,IT Equipment,North Plant - Hall,SN-AST-1,Ravi,Verified,",
            Encoding.UTF8.GetString(await (await Host.RawAsync(HttpMethod.Get, $"verification/{code}/export")).Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task Scanned_codes_are_found_and_explained()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign("IT"));
        foreach (var scan in new[] { "BC-AST-1", "tag-ast-1", "SN-AST-1", "AST-1" }) Assert.Equal("AST-1", (string)(await Host.GetAsync($"verification/{code}/lookup?q={scan}"))["id"]!);
        Assert.Contains("not part of this campaign", (await Host.SendAsync(HttpMethod.Get, $"verification/{code}/lookup?q=AST-4", expected: HttpStatusCode.NotFound)).ToJsonString());
        Assert.Contains("No asset has", (await Host.SendAsync(HttpMethod.Get, $"verification/{code}/lookup?q=zzz", expected: HttpStatusCode.NotFound)).ToJsonString());
    }

    [Fact]
    public async Task Found_assets_are_added_once()
    {
        var code = await Host.CreateAsync();
        await Host.PostAsync($"verification/{code}/extras", new { Name = "x", Serial = "SN-AST-1" }, HttpStatusCode.Conflict);
        var added = await Host.PostAsync($"verification/{code}/extras", new { Name = "Printer", Serial = "NEW-1" }, HttpStatusCode.Created);
        Assert.Equal(("F-0001", "F-0001", "Variance", false), ((string)added["key"]!, (string)added["id"]!, (string)added["status"]!, (bool)added["inRegister"]!));
        await Host.PostAsync($"verification/{code}/extras", new { Name = "Printer", Serial = "NEW-1" }, HttpStatusCode.Conflict);
        Assert.Equal("Plotter", (string)(await Host.PutAsync($"verification/{code}/extras/F-0001", new { Name = "Plotter" }))["name"]!);
        await Host.SendAsync(HttpMethod.Delete, $"verification/{code}/extras/F-0001", expected: HttpStatusCode.NoContent);
        Assert.Equal(5, (int)(await Host.GetAsync($"verification/{code}/assets"))["total"]!);
    }

    [Fact]
    public async Task Checked_out_campaigns_wait_for_their_auditor()
    {
        var code = await Host.CreateAsync();
        Assert.Equal(5, (await Host.PostAsync($"verification/{code}/check-out", user: "auditor"))["assets"]!.AsArray().Count);
        await Check(code, "AST-1", new { Status = "Verified" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"verification/{code}/check-in", new { Results = new[] { new { Id = "AST-1", Status = "Verified" } } }, HttpStatusCode.Conflict);
        var day = DateTime.UtcNow.AddHours(-5);
        var part = await Host.PostAsync($"verification/{code}/check-in", new { Results = new object[] { new { Id = "AST-1", Status = "Verified", VerifiedOn = day }, new { Id = "AST-2", Status = "Not Found" } } }, user: "auditor");
        Assert.Equal((1, 1, "auditor"), ((int)part["done"]!, part["failed"]!.AsArray().Count, (string)part["checkedOutBy"]!));
        var rest = await Host.PostAsync($"verification/{code}/check-in", new { Results = new[] { new { Id = "AST-2", Status = "Not Found", Remarks = "Gone" } } }, user: "auditor");
        Assert.Null(rest["checkedOutBy"]);
        Assert.Equal(day, (DateTime)(await Host.GetAsync($"verification/{code}/lookup?q=AST-1"))["verifiedOn"]!, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_limited_role_sees_and_closes_only_what_it_may()
    {
        var code = await Host.CreateAsync();
        Assert.Equal(["AST-4", "AST-5"], (await Host.GetAsync($"verification/{code}/assets", "south"))["rows"]!.AsArray().Select(r => (string)r!["id"]!));
        await Check(code, "AST-1", new { Status = "Verified" }, HttpStatusCode.NotFound, "south");
        await Host.PostAsync($"campaigns/{code}/complete", new { AcceptUnchecked = true }, HttpStatusCode.Forbidden, "south");
    }
}

public sealed class ReconciliationTests : AuditTest
{
    [Fact]
    public async Task Actions_change_the_real_asset_register()
    {
        var code = await CompletedAsync();
        var rows = await ReconAsync(code);
        Assert.Equal(6, rows.Count);
        Assert.Equal(1, (int)(await Host.PostAsync("reconciliation/auto", new { Campaign = code }))["done"]!);
        var moved = await Host.RegisteredAsync("AST-1");
        Assert.Equal(("N-Store", "Store", "Good", "Keep me", "Ravi"), (moved.LocationAssignment.Location.RoomId, moved.LocationAssignment.Location.RoomName, moved.BasicInformation.Condition,
            moved.BasicInformation.Description, moved.LocationAssignment.Assignment.AssignedToName));

        var all = await Host.PostAsync("reconciliation/resolve", new { Ids = new[] { "R-0002", "R-0003", "F-0001", "R-0004" }.Select(k => (string)rows[k]["id"]!) });
        Assert.Equal((4, 0), ((int)all["done"]!, all["failed"]!.AsArray().Count));
        Assert.Contains("draft", all["notes"]!.ToJsonString());
        Assert.Equal("Poor", (await Host.RegisteredAsync("AST-2")).BasicInformation.Condition);
        Assert.Equal("Lost", (await Host.RegisteredAsync("AST-3")).BasicInformation.Status);
        var draft = Assert.Single(await Host.Db.GetCollection<BsonDocument>("AssetRegistrationDraft").Find(new BsonDocument()).ToListAsync());
        Assert.Contains("Printer", draft.ToString());
        Assert.Contains("N-Hall", draft.ToString());

        rows = await ReconAsync(code);
        Assert.Equal(("Update System", "Applied", "Auto-reconciled: location updated from audit record."), ((string)rows["R-0001"]["resolution"]!, (string)rows["R-0001"]["registerState"]!, (string)rows["R-0001"]["remarks"]!));
        await Host.PostAsync($"reconciliation/{rows["F-0001"]["id"]}/resolve", new { Action = "Create New Asset" }, HttpStatusCode.Conflict);
        Assert.Equal(0, (int)(await Host.GetAsync($"reconciliation?campaign={code}&status=Pending"))["total"]!);
        Assert.Contains("Total Audited Assets,6,100%", await TextAsync(await Host.RawAsync(HttpMethod.Get, $"reconciliation/report?campaign={code}")));
    }

    [Fact]
    public async Task Actions_that_do_not_fit_are_refused()
    {
        var rows = await ReconAsync(await CompletedAsync());
        await Host.PostAsync($"reconciliation/{rows["R-0001"]["id"]}/resolve", new { Action = "Create New Asset" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"reconciliation/{rows["R-0003"]["id"]}/resolve", new { Action = "Update System" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"reconciliation/{rows["F-0001"]["id"]}/resolve", new { Action = "Mark as Missing" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"reconciliation/{rows["R-0001"]["id"]}/resolve", new { Action = "Nonsense" }, HttpStatusCode.BadRequest);
        Assert.Equal("Keep as Is", (string)(await Host.PostAsync($"reconciliation/{rows["R-0001"]["id"]}/resolve", new { Action = "Keep as Is" }))["resolution"]!);
        Assert.Equal("N-Hall", (await Host.RegisteredAsync("AST-1")).LocationAssignment.Location.RoomId);
    }

    [Fact]
    public async Task A_refusal_by_the_Asset_service_leaves_the_row_open()
    {
        var id = (await ReconAsync(await CompletedAsync()))["R-0001"]["id"];
        var refused = await Host.PostAsync($"reconciliation/{id}/resolve", expected: HttpStatusCode.Conflict, user: "no-assets");
        Assert.Contains("role doesn't allow you to change assets", (string)refused["message"]!);
        var row = await Host.GetAsync($"reconciliation/{id}");
        Assert.Null(row["resolution"]);
        Assert.Equal("Failed", (string)row["registerState"]!);
        await Host.Db.GetCollection<AssetRegistration>("AssetRegistration").UpdateOneAsync(a => a.AssetRegistrationId == "AST-1", Builders<AssetRegistration>.Update.Set(a => a.Classification.Criticality, null));
        Assert.Contains("Criticality", (string)(await Host.PostAsync($"reconciliation/{id}/resolve", expected: HttpStatusCode.Conflict))["message"]!);
    }

    [Fact]
    public async Task A_newer_move_is_not_overwritten_unseen()
    {
        var id = (await ReconAsync(await CompletedAsync()))["R-0001"]["id"];
        await Host.Db.GetCollection<AssetRegistration>("AssetRegistration").UpdateOneAsync(a => a.AssetRegistrationId == "AST-1", Builders<AssetRegistration>.Update
            .Set(a => a.LocationAssignment.Location, AuditHost.Asset("x", "x", "x", "S", "Yard").LocationAssignment.Location));
        Assert.Contains("changed to South Plant - Yard", (string)(await Host.PostAsync($"reconciliation/{id}/resolve", expected: HttpStatusCode.Conflict))["message"]!);
        Assert.Equal("S-Yard", (await Host.RegisteredAsync("AST-1")).LocationAssignment.Location.RoomId);
        await Host.PostAsync($"reconciliation/{id}/resolve");
        Assert.Equal("N-Store", (await Host.RegisteredAsync("AST-1")).LocationAssignment.Location.RoomId);
    }

    [Fact]
    public async Task Adding_an_asset_at_the_same_time_makes_one_draft()
    {
        var id = (await ReconAsync(await CompletedAsync()))["F-0001"]["id"];
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Host.RawAsync(HttpMethod.Post, $"reconciliation/{id}/resolve", new { })));
        Assert.Single(answers, a => a.IsSuccessStatusCode);
        Assert.Equal(1, await Host.Db.GetCollection<BsonDocument>("AssetRegistrationDraft").CountDocumentsAsync(new BsonDocument()));
    }

    private static MultipartFormDataContent File(string name, byte[] content) => new() { { new ByteArrayContent(content), "file", name } };

    [Fact]
    public async Task Results_are_imported_from_csv_and_excel()
    {
        var code = await Host.CreateAsync(AuditHost.Campaign("IT, Office"));
        const string csv = "Asset ID,Asset Name,Audit Qty,Audit Location,Status,Remarks\r\nAST-1,,1,North Plant - Store,,\"Moved, \"\"again\"\"\"\r\nAST-2,,,,,\r\nAST-3,,0,,,\r\nAST-4,,1,,,\r\nX-9,Fan,1,,,\r\nAST-1,,many,,,\r\n";
        var result = await Host.PostAsync($"reconciliation/import?campaign={code}", File("a.csv", Encoding.UTF8.GetBytes(csv)));
        Assert.Equal((3, 1, 2), ((int)result["updated"]!, (int)result["created"]!, (int)result["failed"]!));
        Assert.Equal([5, 7], result["errors"]!.AsArray().Select(e => (int)e!["row"]!));
        var rows = await ReconAsync(code);
        Assert.Equal(("Variance", "Matched", "Not Found", "Found (Not in System)", "Moved, \"again\""), ((string)rows["R-0001"]["status"]!, (string)rows["R-0002"]["status"]!, (string)rows["R-0003"]["status"]!, (string)rows["F-0001"]["status"]!, (string)rows["R-0001"]["remarks"]!));

        using var book = new XLWorkbook();
        book.AddWorksheet("a").Cell(1, 1).InsertData(new[] { new object[] { "Asset ID", "Audit Qty" }, ["AST-1", 1] });
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        Assert.Equal(1, (int)(await Host.PostAsync($"reconciliation/import?campaign={code}", File("a.xlsx", stream.ToArray())))["updated"]!);
        Assert.Equal("Matched", (string)(await ReconAsync(code))["R-0001"]["status"]!);
        await Host.PostAsync($"reconciliation/import?campaign={code}", File("a.xls", [1]), HttpStatusCode.BadRequest);
        await Host.PostAsync($"reconciliation/import?campaign={code}", File("a.xlsx", [1]), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task An_import_finds_its_campaign_itself()
    {
        static MultipartFormDataContent Csv(string text) => File("a.csv", Encoding.UTF8.GetBytes(text));
        const string one = "Asset ID,Audit Qty\r\nAST-1,1\r\n";
        Assert.Contains("no campaign in progress", (await Host.PostAsync("reconciliation/import", Csv(one), HttpStatusCode.BadRequest)).ToJsonString());
        var first = await Host.CreateAsync(AuditHost.Campaign("IT"));
        Assert.Equal(1, (int)(await Host.PostAsync("reconciliation/import", Csv(one)))["updated"]!);
        Assert.Equal("Matched", (string)(await ReconAsync(first))["R-0001"]["status"]!);

        // With two in progress the file has to say which.
        var second = await Host.CreateAsync(AuditHost.Campaign("Office"));
        Assert.Contains("Campaign column", (await Host.PostAsync("reconciliation/import", Csv(one), HttpStatusCode.BadRequest)).ToJsonString());
        Assert.Equal(1, (int)(await Host.PostAsync("reconciliation/import", Csv($"Campaign,Asset ID,Audit Qty\r\n{second},AST-3,1\r\n")))["updated"]!);
        await Host.PostAsync("reconciliation/import", Csv($"Campaign,Asset ID,Audit Qty\r\n{first},AST-1,1\r\n{second},AST-3,1\r\n"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Exports_exactly_the_rows_that_are_sent()
    {
        var code = await CompletedAsync();
        var rows = await ReconAsync(code);
        async Task<string[]> Lines(string path, object body, string user = "boss")
        {
            using var response = await Host.RawAsync(HttpMethod.Post, path, body, user);
            Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode}");
            return (await TextAsync(response)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }

        // Reading is enough for it, as for the GET.
        Assert.Contains("AST-2", Assert.Single((await Lines("reconciliation/export", new { Codes = new[] { (string)rows["R-0002"]["id"]! } }, "auditor")).Skip(1)));
        var approval = string.Join('\n', await Lines($"approvals/{code}/export", new { Codes = new[] { "AST-3" } }));
        Assert.Contains("AST-3", approval);
        Assert.DoesNotContain("AST-2", approval);
        Assert.Contains("AST-4", Assert.Single((await Lines($"verification/{code}/export", new { Codes = new[] { "AST-4" } })).Skip(1)));
        // An empty list is an empty file, not everything; more rows than fit in an address work too.
        Assert.Single(await Lines("reconciliation/export", new { Codes = Array.Empty<string>() }));
        Assert.Equal(2, (await Lines("reconciliation/export", new { Codes = Enumerable.Range(0, 5000).Select(_ => MongoObjectId()).Append((string)rows["R-0001"]["id"]!) })).Length);
        foreach (var body in new object[] { new { }, new StringContent("{", Encoding.UTF8, "application/json"), new StringContent("codes") })
        {
            using var refused = await Host.RawAsync(HttpMethod.Post, "reconciliation/export", body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using var outsider = await Host.RawAsync(HttpMethod.Post, "reconciliation/export", new { Codes = new[] { "x" } }, "outsider");
        Assert.Equal(HttpStatusCode.Forbidden, outsider.StatusCode);

        static string MongoObjectId() => ObjectId.GenerateNewId().ToString();
    }
}

public sealed class ApprovalTests : AuditTest
{
    private async Task<Dictionary<string, JsonNode>> ItemsAsync(string code) => (await Host.GetAsync($"approvals/{code}/items?pageSize=100"))["rows"]!.AsArray().ToDictionary(r => (string)r!["assetId"]!, r => r!);

    [Fact]
    public async Task Closing_approves_the_rest_and_updates_the_register()
    {
        var code = await CompletedAsync();
        var card = (await Host.GetAsync("approvals"))[0]!;
        Assert.Equal((6, 2, 2, 1, 4), ((int)card["totalAssets"]!, (int)card["matched"]!, (int)card["variance"]!, (int)card["notFound"]!, (int)card["pending"]!));
        var items = await ItemsAsync(code);
        Assert.Equal(("Location Mismatch", "Update Location", "Found at North Plant - Store\nMoved"), ((string)items["AST-1"]["variance"]!, (string)items["AST-1"]["action"]!, (string)items["AST-1"]["remark"]!));
        await Host.PutAsync($"approvals/{code}/items/AST-2/action", new { Action = "Mark as Missing" }, HttpStatusCode.BadRequest);
        await Host.PutAsync($"approvals/{code}/items/AST-2/action", new { Action = "Send for Repair" });
        await Host.PostAsync($"approvals/{code}/items/decision", new { Ids = new[] { "AST-3" }, Status = "Rejected" });
        await Host.PostAsync($"approvals/{code}/approve", expected: HttpStatusCode.Forbidden, user: "auditor");

        var closed = await Host.PostAsync($"approvals/{code}/approve", new { Remarks = "Fine" });
        Assert.Equal(("Closed", 3, 1), ((string)closed["campaign"]!["state"]!, (int)closed["campaign"]!["approved"]!, (int)closed["campaign"]!["rejected"]!));
        Assert.Equal((3, 0), ((int)closed["register"]!["done"]!, closed["register"]!["failed"]!.AsArray().Count));
        Assert.Equal("N-Store", (await Host.RegisteredAsync("AST-1")).LocationAssignment.Location.RoomId);
        Assert.Equal("Good", (await Host.RegisteredAsync("AST-2")).BasicInformation.Condition);
        Assert.Equal("Active", (await Host.RegisteredAsync("AST-3")).BasicInformation.Status);
        Assert.Equal(1, await Host.Db.GetCollection<BsonDocument>("AssetRegistrationDraft").CountDocumentsAsync(new BsonDocument()));
        Assert.Contains("u-ravi", Assert.Single(await Host.Db.GetCollection<BsonDocument>("integration_outbox").Find(new BsonDocument()).ToListAsync()).ToString());

        await Host.PostAsync($"approvals/{code}/approve", expected: HttpStatusCode.Conflict);
        await Check(code, "AST-1", new { Status = "Verified" }, HttpStatusCode.Conflict);
        await Host.PutAsync($"campaigns/{code}", AuditHost.Campaign(), HttpStatusCode.Conflict);
        var row = (await Host.GetAsync("approvals/closed"))[0]!;
        Assert.Equal((code, 6, 2, 4, "boss"), ((string)row["id"]!, (int)row["assets"]!, (int)row["matched"]!, (int)row["variances"]!, (string)row["closedBy"]!));
        Assert.Empty((await Host.GetAsync("approvals")).AsArray());
        Assert.Empty((await Host.GetAsync("approvals/closed?to=2020-01-01")).AsArray());
    }

    [Fact]
    public async Task Rework_is_checked_again_before_closing()
    {
        var code = await CompletedAsync();
        await Check(code, "AST-3", new { Status = "Verified" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"approvals/{code}/items/decision", new { Ids = new[] { "AST-3" }, Status = "Rework" });
        await Host.PostAsync($"approvals/{code}/approve", expected: HttpStatusCode.Conflict);
        await Check(code, "AST-3", new { Status = "Verified" });
        Assert.Equal(60, (double)(await Host.GetAsync($"campaigns/{code}"))["accuracy"]!);
        await Host.PostAsync($"approvals/{code}/approve");
        Assert.Equal("Active", (await Host.RegisteredAsync("AST-3")).BasicInformation.Status);
    }

    [Fact]
    public async Task What_Reconciliation_did_is_not_done_again()
    {
        var code = await CompletedAsync();
        var rows = await ReconAsync(code);
        await Host.PostAsync("reconciliation/resolve", new { Ids = rows.Values.Where(r => (string)r["status"]! != "Matched").Select(r => (string)r["id"]!) });
        await Host.PutAsync($"approvals/{code}/items/AST-1/action", new { Action = "No Action" }, HttpStatusCode.Conflict);
        Assert.Equal(0, (int)(await Host.PostAsync($"approvals/{code}/approve"))["register"]!["done"]!);
        Assert.Equal(1, await Host.Db.GetCollection<BsonDocument>("AssetRegistrationDraft").CountDocumentsAsync(new BsonDocument()));
    }

    [Fact]
    public async Task Failed_register_updates_are_reported_and_can_be_repeated()
    {
        var code = await CompletedAsync();
        var closed = await Host.PostAsync($"approvals/{code}/approve", user: "no-assets");
        Assert.Equal(("Closed", 0, 4), ((string)closed["campaign"]!["state"]!, (int)closed["register"]!["done"]!, closed["register"]!["failed"]!.AsArray().Count));
        Assert.Equal("Active", (await Host.RegisteredAsync("AST-3")).BasicInformation.Status);
        Assert.Equal(4, (int)(await Host.PostAsync($"approvals/{code}/register-updates/approve"))["register"]!["done"]!);
        Assert.Equal("Lost", (await Host.RegisteredAsync("AST-3")).BasicInformation.Status);
    }

    [Fact]
    public async Task Settings_of_the_approval_are_followed()
    {
        await Host.PutAsync("settings", new { RequireRemarks = true, AutoAdjust = false, NotifyOwners = false });
        var code = await CompletedAsync();
        await Host.PostAsync($"approvals/{code}/reject", expected: HttpStatusCode.BadRequest);
        Assert.Equal("Rejected", (string)(await Host.PostAsync($"approvals/{code}/reject", new { Remarks = "Redo" }))["state"]!);
        await Host.PostAsync($"approvals/{code}/approve", new { Remarks = "ok" }, HttpStatusCode.Conflict);
        await Host.PostAsync($"approvals/{code}/resubmit");
        Assert.Null((await Host.PostAsync($"approvals/{code}/approve", new { Remarks = "ok" }))["register"]);
        Assert.Equal("N-Hall", (await Host.RegisteredAsync("AST-1")).LocationAssignment.Location.RoomId);
        Assert.Equal(0, await Host.Db.GetCollection<BsonDocument>("integration_outbox").CountDocumentsAsync(new BsonDocument()));
    }
}
