using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Tests.AssetAudit;
using ClosedXML.Excel;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.ComplianceManagement;

public abstract class ComplianceTest : IAsyncLifetime
{
    protected virtual string Route => "/api/audit-compliance/compliance-management/";

    protected AuditHost Host { get; } = new();

    public Task InitializeAsync() => Host.InitializeAsync();

    public Task DisposeAsync() => Host.DisposeAsync();

    protected DateTime Today => Host.Services.GetRequiredService<ComplianceClock>().Today;

    protected string Day(int days = 0) => Today.AddDays(days).ToString("yyyy-MM-dd");

    protected Task<JsonNode> Get(string path, string user = "boss", HttpStatusCode expected = HttpStatusCode.OK) => Host.SendAsync(HttpMethod.Get, Route + path, null, expected, user);

    protected Task<JsonNode> Add(string path, object body, string user = "boss") => Host.PostAsync(Route + path, body, HttpStatusCode.Created, user);

    protected Task<JsonNode> Post(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss") => Host.PostAsync(Route + path, body, expected, user);

    protected Task<JsonNode> Put(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK, string user = "boss") => Host.PutAsync(Route + path, body, expected, user);

    protected Task<JsonNode> Delete(string path, HttpStatusCode expected = HttpStatusCode.NoContent, string user = "boss") => Host.SendAsync(HttpMethod.Delete, Route + path, null, expected, user);

    protected async Task<string> Text(string path)
    {
        using var response = await Host.RawAsync(HttpMethod.Get, Route + path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadAsStringAsync()).TrimStart('\uFEFF');
    }

    protected Task<JsonNode> Import(string path, string text, string name = "rows.csv") => Import(path, Encoding.UTF8.GetBytes(text), name);

    protected Task<JsonNode> Import(string path, byte[] bytes, string name) => Post(path, new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", name } });

    protected static string S(JsonNode? node) => (string)node!;

    protected static int N(JsonNode? node) => (int)node!;

    protected static string[] Fields(JsonNode problem) => [.. problem["errors"]!.AsObject().Select(e => e.Key).Order()];

    protected static object Permit(string from, string to, string location = "North Plant – Hall", string asset = "Boiler-01") => new
    {
        Title = "Hot Work Permit", Type = "Hot Work", Asset = asset, Location = location, Contractor = "ABC Ltd", From = from, To = to, Risk = "High", Description = "Welding", Safety = "Fire watch", WorkOrder = "WO-7"
    };

    protected object Nc(int due = 7, string asset = "AST-1", string location = "North Plant – Hall") => new
    {
        Title = "Extinguisher expired", Category = "Safety", Severity = "High", Asset = asset, Location = location, SourceType = "Asset Audit", SourceRef = "Asset Audit (AUD-1)", RaisedBy = "Meera Nair",
        Due = Day(due), Action = "Replace it", Owner = "Meera Nair"
    };

    protected object Cert(int until = 400, string certNo = "ISO-1", string site = "All Sites", int issued = -300) => new
    {
        CertNo = certNo, Name = "ISO 9001", Subtitle = "Quality system", Type = "Quality", Issuer = "Bureau Veritas", Scope = "All assets", Site = site, Owner = "Meera Nair", IssueDate = Day(issued), ValidUntil = Day(until)
    };

    protected object Item(int expiry = 20, string id = "AST-1", string location = "North Plant – Hall") => new
    {
        Id = id, Name = "Fire Extinguisher", Kind = "extinguisher", ExpiryType = "Safety Certificate", Category = "Fire & Safety", Location = location, Authority = "Municipality", CertNo = "CD-1",
        IssueDate = Day(expiry - 365), Expiry = Day(expiry)
    };
}

public sealed class AuthorityTests : ComplianceTest
{
    private static readonly object Fes = new { Code = "fes", Name = "Fire Services", Country = "India", Category = "Fire & Life Safety", Status = "Active", Website = "www.fes.example", Description = "Fire safety", Scope = new[] { "Alarms", "Exits" } };

    [Fact]
    public async Task Keeps_every_field_of_its_forms()
    {
        var added = (await Add("authorities", Fes))["authority"]!;
        Assert.Equal(("FES", "Fire Services", "India", "Fire & Life Safety", "Active", "www.fes.example", "Fire safety", 2),
            (S(added["code"]), S(added["name"]), S(added["country"]), S(added["category"]), S(added["status"]), S(added["website"]), S(added["description"]), added["scope"]!.AsArray().Count));
        Assert.Equal(["Code"], Fields(await Post("authorities", Fes, HttpStatusCode.BadRequest)));
        Assert.Equal(["Category", "Code", "Name"], Fields(await Post("authorities", new { }, HttpStatusCode.BadRequest)));

        var contact = (await Post("authorities/FES/contacts", new { Dept = "Prevention", Email = "a@fes.example", Phone = "+91 1" }))["authority"]!["contacts"]![0]!;
        Assert.Equal(("Prevention", "a@fes.example", "+91 1"), (S(contact["dept"]), S(contact["email"]), S(contact["phone"])));
        Assert.Equal(["Dept", "Email"], Fields(await Post("authorities/FES/contacts", new { Email = "nonsense" }, HttpStatusCode.BadRequest)));
        var regulation = (await Post("authorities/FES/regulations", new { Name = "Fire Code", Ref = "FES-1", Frequency = "Quarterly" }))["authority"]!["regulations"]![0]!;
        Assert.Equal(("Fire Code", "FES-1", "Quarterly"), (S(regulation["name"]), S(regulation["ref"]), S(regulation["frequency"])));
        Assert.Equal(["Ref"], Fields(await Post("authorities/FES/regulations", new { Name = "Again", Ref = "fes-1" }, HttpStatusCode.BadRequest)));

        await Put($"authorities/{S(added["key"])}", new { Code = "FESX", Name = "Fire", Category = "Utilities" });
        var changed = await Get("authorities/fesx");
        Assert.Equal(("FESX", 1, 2), (S(changed["authority"]!["code"]), changed["authority"]!["contacts"]!.AsArray().Count, changed["authority"]!["scope"]!.AsArray().Count));
        await Delete("authorities/FESX");
        await Get("authorities/FESX", expected: HttpStatusCode.NotFound);
        await Add("authorities", Fes); // the code is free again
    }

    [Fact]
    public async Task Obligations_follow_their_dates()
    {
        await Add("authorities", Fes);
        await Post("authorities/FES/regulations", new { Name = "Fire Code", Ref = "FES-1", Frequency = "Monthly" });
        await Post("authorities/FES/obligations", new { Title = "X", Regulation = "NOPE", NextDue = Day(5) }, HttpStatusCode.BadRequest);
        await Post("authorities/FES/obligations", new { Title = "Late", Regulation = "FES-1", Owner = "HSE", NextDue = Day(-1) });
        await Post("authorities/FES/obligations", new { Title = "Soon", Regulation = "FES-1", NextDue = Day(10) });
        var all = (await Post("authorities/FES/obligations", new { Title = "Later", Regulation = "FES-1", Frequency = "Annual", NextDue = Day(200) }))["obligations"]!.AsArray();
        Assert.Equal(["FES-OB-001 Non-Compliant", "FES-OB-002 Due Soon", "FES-OB-003 Compliant"], all.Select(o => $"{o!["id"]} {o["status"]}"));

        var done = await Put("authorities/FES/obligations/FES-OB-001/status", new { Status = "Compliant" });
        Assert.Equal(("Compliant", Today.AddDays(-1).AddMonths(1).ToString("yyyy-MM-dd")), (S(done["status"]), S(done["nextDue"])));
        await Put("authorities/FES/obligations/FES-OB-001/status", new { Status = "Compliant" }, HttpStatusCode.Conflict);
        var back = await Put("authorities/FES/obligations/FES-OB-001/status", new { Status = "Due Soon" });
        Assert.Equal(Day(-1), S(back["nextDue"]));

        // By its number alone, and exactly the rows asked for.
        Assert.Equal("FES-OB-003", S((await Put("authorities/FES/obligations/3/status", new { Status = "Due Soon" }))["id"]));
        await Put("authorities/FES/obligations/4/status", new { Status = "Due Soon" }, HttpStatusCode.NotFound);
        var second = (await Get("authorities/obligations"))["rows"]!.AsArray().Single(o => S(o!["id"]) == "FES-OB-002")!;
        var file = await Text($"authorities/obligations/export?codes={S(second["authorityKey"])}-{N(second["number"])}");
        Assert.Contains("FES-OB-002", file);
        Assert.DoesNotContain("FES-OB-001", file);
        Assert.DoesNotContain("FES-1", await Text("authorities/regulations/export?codes=-"));

        var summary = await Get("authorities/summary");
        Assert.Equal((1, 1, 3, 1), (N(summary["authorities"]), N(summary["regulations"]), N(summary["obligations"]), N(summary["nonCompliant"]!["count"])));
        Assert.Equal(3, N((await Get("authorities/obligations"))["total"]));
        Assert.Equal(12, (await Get("authorities/calendar")).AsArray().Count);
        var id = S((await Get("authorities/FES"))["authority"]!["regulations"]![0]!["id"]);
        await Delete($"authorities/FES/regulations/{id}", HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("Monthly", "2027-01-31", "2027-02-01", "2027-02-28")]
    [InlineData("Annual", "2024-03-01", "2027-03-01", "2028-03-01")]
    [InlineData("On Change", "2027-01-31", "2027-02-01", null)]
    public void Marking_compliant_moves_to_the_next_period(string frequency, string due, string today, string? next)
    {
        var obligation = new Obligation { Frequency = frequency, NextDue = DateTime.Parse(due) };
        ObligationRules.MarkCompliant(obligation, DateTime.Parse(today));
        Assert.Equal(next is null ? null : DateTime.Parse(next), obligation.NextDue);
    }

    [Fact]
    public async Task Settings_hide_the_inactive_and_files_go_in_and_out()
    {
        await Add("authorities", Fes);
        var result = await Import("authorities/import", "Authority Code,Regulatory Authority,Country,Category,Status,Website\nPUA,Power,India,Utilities,Inactive,=cmd\nFES,Again,India,Utilities,Active,\nBAD,No category,India,Nope,,\n");
        Assert.Equal((1, 2), (N(result["imported"]), N(result["failed"])));
        Assert.Equal([3, 4], result["errors"]!.AsArray().Select(e => N(e!["row"])));
        Assert.Contains("PUA,Power,India,Utilities,Inactive,0,0,'=cmd", await Text("authorities/export"));
        Assert.DoesNotContain("PUA", await Text("authorities/export?codes=FES"));
        Assert.Equal(2, N((await Get("authorities"))["total"]));
        await Put("authorities/settings", new { ShowInactive = false, ReminderDays = 15, EmailDigest = false });
        Assert.Equal(1, N((await Get("authorities"))["total"]));
        var all = await Get("authorities?all=true");
        Assert.Equal(2, N(all["total"]));
        Assert.Contains("PUA", await Text($"authorities/export?all=true&codes={S(all["rows"]!.AsArray().Single(a => S(a!["code"]) == "PUA")!["key"])}"));
        Assert.Equal(["ReminderDays"], Fields(await Put("authorities/settings", new { ReminderDays = 3 }, HttpStatusCode.BadRequest)));
        Assert.Equal(15, N((await Get("authorities/settings"))["reminderDays"]));
    }
}

public sealed class StandardTests : ComplianceTest
{
    private object Iso(string code = "ISO/IEC 27001", string status = "Partial") => new
    {
        Code = code, Name = "Information security", Category = "Information Security", Version = "v2022", Status = status, Effective = "2022-10-25", NextReview = Day(20), Owner = "IT Lead", Issuer = "ISO", Description = "ISMS", Applicability = new[] { "IT" }
    };

    [Fact]
    public async Task Keeps_every_field_and_is_judged_by_its_requirements()
    {
        var added = (await Add("standards", Iso()))["standard"]!;
        var key = S(added["key"]);
        Assert.Equal(("ISO/IEC 27001", "Information security", "Information Security", "v2022", "Partial", "2022-10-25", Day(20), "IT Lead", "ISO", "ISMS", "Current"),
            (S(added["code"]), S(added["name"]), S(added["category"]), S(added["version"]), S(added["status"]), S(added["effective"]), S(added["nextReview"]), S(added["owner"]), S(added["issuer"]), S(added["description"]), S(added["lifecycle"])));
        Assert.Equal(["Category", "Code", "Name", "Version"], Fields(await Post("standards", new { }, HttpStatusCode.BadRequest)));
        await Post($"standards/{key}/checks", expected: HttpStatusCode.Conflict);

        foreach (var (clause, status) in new[] { ("4.1", "Compliant"), ("4.2", "Compliant"), ("4.3", "Compliant"), ("4.4", "Partial"), ("4.5", "Not Applicable") })
            await Post($"standards/{key}/requirements", new { Clause = clause, Title = "R" + clause, Status = status, Evidence = "SOP" });
        await Post($"standards/{key}/requirements", new { Clause = "4.1", Title = "Twice", Status = "Partial" }, HttpStatusCode.BadRequest);
        var check = await Post($"standards/{key}/checks");
        Assert.Equal((75d, "Partial", "boss", "CHK-ISOIEC27-1"), ((double)check["checks"]![0]!["score"]!, S(check["checks"]![0]!["result"]), S(check["checks"]![0]!["by"]), S(check["checks"]![0]!["id"])));
        Assert.Equal([3, 1, 0, 1], check["standard"]!["req"]!.AsArray().Select(N));
        Assert.StartsWith("Clause,Requirement,Status,Evidence\r\n4.1,R4.1,Compliant,SOP", await Text($"standards/{key}/requirements/export"));
    }

    [Fact]
    public async Task Reviews_life_cycle_and_views()
    {
        var key = S((await Add("standards", Iso("A 1", "Compliant")))["standard"]!["key"]);
        await Add("standards", Iso("B 2", "Non-Compliant"));
        var summary = await Get("standards/summary");
        Assert.Equal((2, 2, 50d), (N(summary["total"]), N(summary["reviewsDue"]), (double)summary["compliant"]!["share"]!));
        await Put($"standards/{key}/lifecycle", new { Lifecycle = "Expired" });
        var reviewed = (await Put($"standards/{key}/review"))["standard"]!;
        Assert.Equal((Today.AddMonths(12).ToString("yyyy-MM-dd"), "Current"), (S(reviewed["nextReview"]), S(reviewed["lifecycle"])));
        Assert.Equal("B 2", S((await Get("standards/reviews"))["rows"]![0]!["code"]));
        Assert.Equal((2, 1), (N((await Get("standards/categories"))[0]!["total"]), N((await Get("standards/categories"))[0]!["nc"])));
        Assert.Equal("IT & Data", S((await Get("standards/mapping"))["rows"]![0]!["classes"]![0]));

        // A change of category asks for new applicability lines.
        var changed = (await Put($"standards/{key}", new { Code = "a 1", Name = "Energy", Category = "Energy", Version = "1" }))["standard"]!;
        Assert.Equal((0, "Compliance Team", "Compliant"), (changed["applicability"]!.AsArray().Count, S(changed["owner"]), S(changed["status"])));
        await Put($"standards/{key}/lifecycle", new { Lifecycle = "Obsolete" });
        await Put("standards/settings", new { HideRetired = true, ReviewWindow = 15, AutoCheck = false });
        Assert.Equal(1, N((await Get("standards"))["total"]));
        Assert.Equal(2, N((await Get("standards?all=true"))["total"]));
        Assert.Contains("a 1", await Text($"standards/export?all=true&codes={key}"));
    }

    [Fact]
    public async Task Reads_excel_dates()
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet();
        sheet.Cell(1, 1).InsertData(new[] { new[] { "Code", "Regulation / Standard", "Category", "Version", "Next Review", "Lifecycle" } });
        sheet.Cell(2, 1).InsertData(new[] { new[] { "NFPA 10", "Extinguishers", "Fire Safety", "v2022" } });
        sheet.Cell(2, 5).Value = new DateTime(2027, 6, 30);
        sheet.Cell(2, 6).Value = "Obsolete";
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        Assert.Equal(1, N((await Import("standards/import", stream.ToArray(), "s.xlsx"))["imported"]));
        var standard = (await Get("standards/NFPA 10"))["standard"]!;
        Assert.Equal(("2027-06-30", "Obsolete"), (S(standard["nextReview"]), S(standard["lifecycle"])));
    }
}

public sealed class CertificationTests : ComplianceTest
{
    private async Task<string> StatusAsync(object body) => S((await Add("certifications", body))["certification"]!["status"]);

    [Fact]
    public async Task Keeps_every_field_and_works_out_the_status()
    {
        var c = (await Add("certifications", Cert(site: "North Plant")))["certification"]!;
        Assert.Equal(("CERT-0001", "ISO-1", "ISO 9001", "Quality system", "Quality", "Bureau Veritas", "All assets"), (S(c["id"]), S(c["certNo"]), S(c["name"]), S(c["subtitle"]), S(c["type"]), S(c["issuer"]), S(c["scope"])));
        Assert.Equal(("North Plant", "Meera Nair", Day(-300), Day(400), "Valid", "Not Started", 400), (S(c["site"]), S(c["owner"]), S(c["issueDate"]), S(c["validUntil"]), S(c["status"]), S(c["renewal"]), N(c["daysLeft"])));
        Assert.Equal("Expiring", await StatusAsync(Cert(90)));
        Assert.Equal("Expiring", await StatusAsync(Cert(0)));
        Assert.Equal("Expired", await StatusAsync(Cert(-1)));
        Assert.Equal(["CertNo", "Name", "Scope", "Type", "ValidUntil"], Fields(await Post("certifications", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["ValidUntil"], Fields(await Post("certifications", Cert(-300), HttpStatusCode.BadRequest)));

        await Put("certifications/settings", new { ExpiringWindow = 30, ReminderDays = 30, AutoRenewalTask = false });
        Assert.Equal((2, 1), (N((await Get("certifications?status=Valid"))["total"]), N((await Get("certifications/summary"))["expiring"]!["count"])));
        Assert.Equal(1, N((await Get("certifications?site=North Plant"))["total"]));
        Assert.Equal(4, N((await Get("certifications/issuing-bodies"))[0]!["total"]));
        Assert.Equal(12, (await Get("certifications/calendar"))["months"]!.AsArray().Count);
    }

    [Fact]
    public async Task Is_renewed_for_as_many_years_as_before()
    {
        await Add("certifications", Cert(-5, issued: -5 - 1096));
        await Put("certifications/CERT-0001/status", new { Status = "Valid" }, HttpStatusCode.Conflict);
        var started = await Put("certifications/CERT-0001/renewal", new { Renewal = "In Progress" });
        Assert.Equal(("Under Renewal", "Renewal started"), (S(started["certification"]!["status"]), S(started["history"]![0]!["text"])));
        await Put("certifications/CERT-0001", Cert(-5, issued: -1101));
        Assert.Equal("Under Renewal", S((await Put("certifications/CERT-0001/renewal", new { Renewal = "Submitted" }))["certification"]!["status"]));
        var done = (await Put("certifications/CERT-0001/renewal", new { Renewal = "Completed" }))["certification"]!;
        Assert.Equal(("Valid", "Completed", Day(), Today.AddYears(3).ToString("yyyy-MM-dd")), (S(done["status"]), S(done["renewal"]), S(done["issueDate"]), S(done["validUntil"])));
        Assert.Equal("Expired", S((await Put("certifications/CERT-0001/status", new { Status = "Expired" }))["certification"]!["status"])); // e.g. withdrawn
    }

    [Fact]
    public async Task Has_documents_linked_assets_and_their_open_non_conformances()
    {
        await Add("certifications", Cert(100));
        await Post("certifications/CERT-0001/documents", new { Documents = new[] { new { Name = "a.pdf", Url = "javascript:alert(1)" } } }, HttpStatusCode.BadRequest);
        var file = (await Post("certifications/CERT-0001/documents", new { Documents = new[] { new { Name = "a.pdf", Url = "/media/a.pdf", Size = 430_080 } } }))[0]!;
        Assert.Equal(("a.pdf", "PDF", "420 KB"), (S(file["name"]), S(file["type"]), S(file["size"])));
        var files = await Post("certifications/CERT-0001/documents", new { Documents = new[] { new { Name = "b.pdf", Url = "/media/b.pdf" } }, Replaces = S(file["id"]) });
        Assert.Equal(["b.pdf"], files.AsArray().Select(f => S(f!["name"])));

        // The one that replaces another takes its place, so the certificate stays the first.
        var two = (await Post("certifications/CERT-0001/documents", new { Documents = new[] { new { Name = "c.pdf", Url = "/media/c.pdf" } } })).AsArray();
        two = (await Post("certifications/CERT-0001/documents", new { Documents = new[] { new { Name = "d.pdf", Url = "/media/d.pdf" } }, Replaces = S(two[0]!["id"]) })).AsArray();
        Assert.Equal(["d.pdf", "c.pdf"], two.Select(f => S(f!["name"])));
        await Delete($"certifications/CERT-0001/documents/{S(two[1]!["id"])}", HttpStatusCode.OK);

        await Post("certifications/CERT-0001/assets", new { AssetIds = new[] { "AST-1", "GHOST" } }, HttpStatusCode.BadRequest);
        var asset = (await Post("certifications/CERT-0001/assets", new { AssetIds = new[] { "AST-1", "TAG-AST-2" } }))[0]!;
        Assert.Equal(("AST-1", "Laptop 1", "North Plant", "IT Equipment", true), (S(asset["id"]), S(asset["name"]), S(asset["site"]), S(asset["cls"]), (bool)asset["covered"]!));
        Assert.False((bool)(await Put("certifications/CERT-0001/assets/AST-1", new { Covered = false }))[0]!["covered"]!);
        await Add("non-conformances", Nc(asset: "TAG-AST-2"));
        await Add("non-conformances", Nc(asset: "AST-3"));
        var detail = await Get("certifications/CERT-0001");
        Assert.Equal((1, 2, 1, false), (N(detail["certification"]!["openNc"]), N(detail["certification"]!["linkedAssets"]), N(detail["certification"]!["documents"]), (bool)detail["checks"]!["eligibleForRenewal"]!));
        await Put("non-conformances/NC-" + Today.Year + "-0001/status", new { Status = "Closed" });
        Assert.True((bool)(await Get("certifications/CERT-0001"))["checks"]!["eligibleForRenewal"]!);
    }

    [Fact]
    public async Task Its_own_export_can_be_imported_once()
    {
        await Add("certifications", Cert());
        var csv = await Text("certifications/export");
        Assert.Equal((0, 1), await Counts(csv));
        Assert.Equal((1, 0), await Counts(csv.Replace("ISO-1", "ISO-2")));
        Assert.Equal((0, 1), await Counts("Certificate No.,Certificate Name,Type,Asset / Scope,Valid Until\nX,N,Quality,S,01/02/2030\n")); // January or February?

        async Task<(int, int)> Counts(string text)
        {
            var result = await Import("certifications/import", text);
            return (N(result["imported"]), N(result["failed"]));
        }
    }
}

public sealed class PermitTests : ComplianceTest
{
    private string Id(int n = 1) => $"PER-{Today.Year}-{n:D4}";

    private async Task<string> ActiveAsync(int from, int to)
    {
        var id = S((await Add("permits", Permit(Day(from) + "T08:00", Day(to) + "T17:00")))["permit"]!["id"]);
        await Post($"permits/{id}/decision", new { Decision = "approve" });
        return id;
    }

    [Fact]
    public async Task Keeps_every_field_and_waits_for_approval()
    {
        var added = await Add("permits", Permit(Day() + "T08:00", Day(60) + "T17:30"), "auditor");
        var p = added["permit"]!;
        Assert.Equal((Id(), "Hot Work Permit", "Hot Work", "Boiler-01", "North Plant – Hall", "North Plant", "ABC Ltd"), (S(p["id"]), S(p["title"]), S(p["type"]), S(p["asset"]), S(p["location"]), S(p["site"]), S(p["contractor"])));
        Assert.Equal((Day() + "T08:00", Day(60) + "T17:30", "High", "Welding", "Fire watch", "WO-7", "Pending Approval"), (S(p["from"]), S(p["to"]), S(p["risk"]), S(p["description"]), S(p["safety"]), S(p["workOrder"]), S(p["status"])));
        Assert.Equal((4, 5, 4), (added["conditions"]!.AsArray().Count, added["checks"]!.AsArray().Count(c => !(bool)c!), added["approvals"]!.AsArray().Count));
        Assert.Equal(["Asset", "From", "Location", "Risk", "Title", "To", "Type"], Fields(await Post("permits", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["To"], Fields(await Post("permits", Permit(Day(2) + "T08:00", Day(1) + "T08:00"), HttpStatusCode.BadRequest)));

        await Post($"permits/{Id()}/decision", new { Decision = "approve" }, HttpStatusCode.Forbidden, "auditor");
        await Put($"permits/{Id()}/status", new { Status = "Active" }, HttpStatusCode.Conflict);
        await Put($"permits/{Id()}/renew", expected: HttpStatusCode.Conflict);
        var approved = await Post($"permits/{Id()}/decision", new { Decision = "approve", Note = "Go" });
        Assert.Equal(("Active", "boss", "Permit approved: Go"), (S(approved["permit"]!["status"]), S(approved["permit"]!["issuedBy"]), S(approved["history"]![0]!["text"])));
        Assert.All(approved["approvals"]!.AsArray(), a => Assert.Equal("Approved", S(a!["state"])));
    }

    [Fact]
    public async Task Hold_never_becomes_a_way_around_approval()
    {
        await Add("permits", Permit(Day() + "T08:00", Day(60) + "T17:00"));
        await Put($"permits/{Id()}/status", new { Status = "On Hold" });
        Assert.Equal("Pending Approval", S((await Put($"permits/{Id()}/status", new { Status = "Active" }))["permit"]!["status"]));
        Assert.Equal("Closed", S((await Post($"permits/{Id()}/decision", new { Decision = "reject" }))["permit"]!["status"]));
        await Put($"permits/{Id()}/renew", expected: HttpStatusCode.Conflict);

        var id = await ActiveAsync(0, 60);
        await Post($"permits/{id}/decision", new { Decision = "hold", Note = "Gas" });
        await Put($"permits/{id}/renew", expected: HttpStatusCode.Conflict);
        Assert.Equal("Active", S((await Put($"permits/{id}/status", new { Status = "Active" }))["permit"]!["status"]));
        await Put($"permits/{id}/status", new { Status = "On Hold" });
        await Post($"permits/{id}/decision", new { Decision = "reject" });
        await Put($"permits/{id}/renew", expected: HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Expires_and_is_renewed_for_the_days_it_was_asked_for()
    {
        var id = await ActiveAsync(-1, 9);
        Assert.Equal("Expiring", S((await Get($"permits/{id}"))["permit"]!["status"]));
        Assert.Equal(Day(19) + "T17:00", S((await Put($"permits/{id}/renew"))["permit"]!["to"]));
        Assert.Equal(Day(29) + "T17:00", S((await Put($"permits/{id}/renew"))["permit"]!["to"]));
        await Put($"permits/{id}", Permit(Day(-20) + "T08:00", Day(-10) + "T17:00"));
        Assert.Equal(1, N((await Get("permits?tab=expiring&status=Expired"))["total"]));
        Assert.Equal(Day(10) + "T17:00", S((await Put($"permits/{id}/renew"))["permit"]!["to"]));
        var late = S((await Add("permits", Permit(Day(-3) + "T08:00", Day(-2) + "T08:00")))["permit"]!["id"]);
        await Post($"permits/{late}/decision", new { Decision = "approve" }, HttpStatusCode.Conflict);
        var summary = await Get("permits/summary");
        Assert.Equal((2, 1, 1, 1), (N(summary["total"]), N(summary["active"]!["count"]), N(summary["expiring"]!["count"]), N(summary["pendingApproval"]!["count"])));
        Assert.Equal((2, 1), (N(summary["byType"]![0]!["total"]), N(summary["byType"]![0]!["active"])));
    }

    [Fact]
    public async Task Checks_conditions_times_and_files()
    {
        await Add("permits", Permit(Day(1) + "T06:30:00Z", Day(2) + "T17:00"));
        Assert.Equal(Day(1) + "T12:00", S((await Get($"permits/{Id()}"))["permit"]!["from"])); // 06:30 UTC is noon in India
        Assert.True((bool)(await Put($"permits/{Id()}/checks/1", new { Done = true }))["checks"]![1]!);
        await Put($"permits/{Id()}/checks/5", new { Done = true }, HttpStatusCode.NotFound);
        await Put($"permits/{Id()}/checks/1", new { }, HttpStatusCode.BadRequest);
        await Post($"permits/{Id()}/conditions", new { Text = "Radio check" });
        var condition = (await Put($"permits/{Id()}/conditions/4", new { Done = true }))["conditions"]![4]!;
        Assert.Equal(("Radio check", true), (S(condition["text"]), (bool)condition["done"]!));

        var csv = await Text("permits/export");
        Assert.Equal(1, N((await Import("permits/import", csv))["failed"]));
        Assert.Equal(1, N((await Import("permits/import", csv.Replace(Id(), "OLD-1")))["imported"]));
        Assert.Equal("Pending Approval", S((await Get($"permits/{Id(2)}"))["permit"]!["status"]));
    }
}

public sealed class RenewalTests : ComplianceTest
{
    [Fact]
    public async Task Keeps_every_field_and_sorts_by_days_left()
    {
        var choices = await Get("renewals/options");
        Assert.Equal(choices["kinds"]!.AsArray().Select(k => (string)k!), choices["kindOptions"]!.AsArray().Select(k => (string)k!["kind"]!));
        Assert.Equal("Fire Extinguisher", (string)choices["kindOptions"]![0]!["label"]!);
        var i = (await Add("renewals", Item()))["item"]!;
        Assert.Equal(("AST-1", "Fire Extinguisher", "extinguisher", "Safety Certificate", "Fire & Safety", "North Plant – Hall"), (S(i["id"]), S(i["name"]), S(i["kind"]), S(i["expiryType"]), S(i["category"]), S(i["location"])));
        Assert.Equal(("Municipality", "CD-1", Day(-345), Day(20), 20, "Expiring Soon", -1), (S(i["authority"]), S(i["certNo"]), S(i["issueDate"]), S(i["expiry"]), N(i["daysLeft"]), S(i["status"]), N(i["stage"])));
        Assert.Equal(["Id"], Fields(await Post("renewals", Item(id: "ast-1"), HttpStatusCode.BadRequest)));
        Assert.Equal(["Authority", "Category", "Expiry", "ExpiryType", "Id", "IssueDate", "Location", "Name"], Fields(await Post("renewals", new { }, HttpStatusCode.BadRequest)));
        await Add("renewals", Item(31, "A"));
        await Add("renewals", Item(91, "B"));
        await Add("renewals", Item(-1, "C"));
        await Add("renewals", Item(5, "D"));
        await Put("renewals/D/in-renewal", new { InRenewal = true });
        var summary = await Get("renewals/summary");
        Assert.Equal([1, 1, 1, 1, 1], new[] { "soon", "d90", "valid", "expired", "renewal" }.Select(b => N(summary[b]!["count"])));
        Assert.Equal("C", S((await Get("renewals?tab=expired"))["rows"]![0]!["id"]));
    }

    [Fact]
    public async Task Goes_through_the_stages_and_keeps_the_history()
    {
        await Add("renewals", Item(-10));
        await Put("renewals/AST-1/renewal", new { Action = "approved" });
        var back = (await Put("renewals/AST-1/renewal", new { Action = "progress", Note = "Sent" }))["item"]!;
        Assert.Equal((1, 2, false), (N(back["stage"]), back["stageDates"]!.AsArray().Count, (bool)back["inRenewal"]!));
        Assert.Equal(["Cost", "NewExpiry"], Fields(await Put("renewals/AST-1/renewal", new { Action = "completed", NewExpiry = Day(), Cost = -1 }, HttpStatusCode.BadRequest)));
        var done = (await Put("renewals/AST-1/renewal", new { Action = "completed", NewExpiry = Day(200), Cost = 450.5 }))["item"]!;
        Assert.Equal((Day(200), Day(), -1, "Valid"), (S(done["expiry"]), S(done["issueDate"]), N(done["stage"]), S(done["status"])));
        Assert.Equal(Day(565), S((await Put("renewals/AST-1/renewal", new { Action = "completed" }))["item"]!["expiry"])); // renew now: + 1 year
        await Delete("renewals/AST-1");
        var history = (await Get("renewals/history"))["rows"]!.AsArray();
        Assert.Equal(2, history.Count);
        Assert.Equal((Day(-10), Day(200), 450.5, "Facilities & Compliance"), (S(history[1]!["oldExpiry"]), S(history[1]!["newExpiry"]), (double)history[1]!["cost"]!, S(history[1]!["by"])));
        Assert.Null(history[0]!["cost"]);
        Assert.Contains("AST-1,Fire Extinguisher,Safety Certificate", await Text("renewals/history/export"));
        Assert.NotEqual(S(history[0]!["key"]), S(history[1]!["key"]));
        Assert.Contains("450.5", Assert.Single((await Text($"renewals/history/export?codes={S(history[1]!["key"])}")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1)));
    }

    [Fact]
    public async Task Bulk_renewal_and_settings()
    {
        await Add("renewals", Item());
        var result = await Put("renewals/bulk-renew", new { Ids = new[] { "AST-1", "GHOST" } });
        Assert.Equal((1, 1), (N(result["done"]), result["failed"]!.AsArray().Count));
        Assert.Equal(("In Renewal", 0), (S((await Get("renewals/AST-1"))["item"]!["status"]), N((await Get("renewals/AST-1"))["item"]!["stage"])));
        var saved = await Put("renewals/settings", new { LeadTime = 45, AutoRenewal = false, Frequency = "15, 7 Days", Team = "HSE Team", Alerts = new[] { true, false, true, false } });
        Assert.Equal((45, false, "15, 7 Days", "HSE Team", 4), (N(saved["leadTime"]), (bool)saved["autoRenewal"]!, S(saved["frequency"]), S(saved["team"]), saved["alerts"]!.AsArray().Count));
        Assert.Equal(["Alerts", "Frequency", "LeadTime"], Fields(await Put("renewals/settings", new { LeadTime = 0, Frequency = "Daily", Alerts = new[] { true } }, HttpStatusCode.BadRequest)));
    }
}

public sealed class NonConformanceTests : ComplianceTest
{
    private string Id(int n = 1) => $"NC-{Today.Year}-{n:D4}";

    [Fact]
    public async Task Keeps_every_field_and_closes_through_the_checklist()
    {
        var n = (await Add("non-conformances", Nc()))["nonConformance"]!;
        Assert.Equal((Id(), "Extinguisher expired", "Safety", "High", "AST-1", "North Plant – Hall", "Asset Audit"), (S(n["id"]), S(n["title"]), S(n["category"]), S(n["severity"]), S(n["asset"]), S(n["location"]), S(n["sourceType"])));
        Assert.Equal(("Asset Audit (AUD-1)", "Meera Nair", Day(7), "Replace it", "Meera Nair", "Open"), (S(n["sourceRef"]), S(n["raisedBy"]), S(n["due"]), S(n["capa"]!["action"]), S(n["capa"]!["owner"]), S(n["status"])));
        Assert.Equal(["Asset", "Category", "Due", "Location", "Severity", "SourceType", "Title"], Fields(await Post("non-conformances", new { }, HttpStatusCode.BadRequest)));

        await Put($"non-conformances/{Id()}/checklist/3", new { Done = true }, HttpStatusCode.Conflict);
        Assert.Equal(33, N((await Put($"non-conformances/{Id()}/checklist/0", new { Done = true }))["nonConformance"]!["capa"]!["progress"]));
        await Put($"non-conformances/{Id()}/checklist/1", new { Done = true });
        await Put($"non-conformances/{Id()}/checklist/2", new { Done = true });
        var closed = (await Put($"non-conformances/{Id()}/checklist/3", new { Done = true }))["nonConformance"]!;
        Assert.Equal(("Closed", Day(), 100), (S(closed["status"]), S(closed["closedOn"]), N(closed["capa"]!["progress"])));
        await Put($"non-conformances/{Id()}/checklist/0", new { Done = false }, HttpStatusCode.Conflict);
        var open = (await Put($"non-conformances/{Id()}/status", new { Status = "In Progress" }))["nonConformance"]!;
        Assert.Equal(("In Progress", null, false), (S(open["status"]), (string?)open["closedOn"], (bool)open["checklist"]![3]!));
    }

    [Fact]
    public async Task Root_cause_and_corrective_action()
    {
        await Add("non-conformances", Nc());
        Assert.Equal(["Cause"], Fields(await Put($"non-conformances/{Id()}/root-cause", new { Method = "Pareto" }, HttpStatusCode.BadRequest)));
        var cause = (await Put($"non-conformances/{Id()}/root-cause", new { Method = "Pareto", Cause = "No reminder", Factors = new[] { "Moved", "moved", "" } }))["nonConformance"]!["rootCause"]!;
        Assert.Equal(("Pareto", "No reminder", 1), (S(cause["method"]), S(cause["cause"]), cause["factors"]!.AsArray().Count));
        Assert.Equal(["Action", "Due", "Owner"], Fields(await Put($"non-conformances/{Id()}/corrective-action", new { }, HttpStatusCode.BadRequest)));
        var late = (await Put($"non-conformances/{Id()}/corrective-action", new { Action = "Fix", Owner = "Ravi", Due = Day(-1), Progress = 40, Status = "In Progress" }))["nonConformance"]!;
        Assert.Equal(("Overdue", Day(-1), 40), (S(late["status"]), S(late["due"]), N(late["capa"]!["progress"])));
        Assert.Equal("In Progress", S((await Put($"non-conformances/{Id()}", Nc(3)))["nonConformance"]!["status"]));
        Assert.Equal(1, N((await Get("non-conformances/corrective-actions"))["total"]));
        await Post($"non-conformances/{Id()}/documents", new { Documents = new[] { new { Name = "p.jpg", Url = "/media/p.jpg" } } });
        Assert.Single((await Get($"non-conformances/{Id()}"))["attachments"]!.AsArray());
    }

    [Fact]
    public async Task Is_counted_filtered_and_exported()
    {
        await Add("non-conformances", Nc(-2));
        await Add("non-conformances", Nc(location: "South Plant – Yard", asset: "AST-4"));
        await Put($"non-conformances/{Id(2)}/status", new { Status = "Closed" });
        var summary = await Get("non-conformances/summary");
        Assert.Equal((2, 1, 1, 50d), (N(summary["total"]), N(summary["overdue"]!["count"]), N(summary["closed"]!["count"]), (double)summary["closureRate"]!));
        Assert.Equal((2, 1, 6), (N(summary["byCategory"]![0]!["total"]), N(summary["trend"]![5]!["closed"]), summary["trend"]!.AsArray().Count));
        Assert.Equal(1, N((await Get("non-conformances?site=South Plant"))["total"]));
        Assert.Equal(0, N((await Get($"non-conformances?from={Day(1)}"))["total"]));
        Assert.Equal(2, N((await Get($"non-conformances?from={Day()}&to={Day()}"))["total"]));
        var csv = await Text($"non-conformances/export?codes={Id()}");
        Assert.Equal(1, N((await Import("non-conformances/import", csv.Replace(Id(), "")))["imported"]));
        Assert.Equal("Asset Audit (AUD-1)", S((await Get($"non-conformances/{Id(3)}"))["nonConformance"]!["sourceRef"]));
    }
}

public sealed class ComplianceAccessTests : ComplianceTest
{
    [Fact]
    public async Task Needs_the_Compliance_permission_for_everything()
    {
        await Add("permits", Permit(Day() + "T08:00", Day(1) + "T08:00"));
        foreach (var path in new[] { "authorities", "standards/options", "certifications", "permits/summary", "renewals/settings", "non-conformances" })
        {
            await Get(path, "outsider", HttpStatusCode.Forbidden);
            await Get(path, "auditor");
        }

        await Delete($"permits/PER-{Today.Year}-0001", HttpStatusCode.Forbidden, "auditor");
    }

    [Fact]
    public async Task A_role_limited_to_a_site_only_reaches_that_site()
    {
        await Add("non-conformances", Nc());
        await Add("certifications", Cert());
        var id = $"NC-{Today.Year}-0001";
        Assert.Equal(0, N((await Get("non-conformances", "south"))["total"]));
        await Get($"non-conformances/{id}", "south", HttpStatusCode.NotFound);
        await Put($"non-conformances/{id}/status", new { Status = "Closed" }, HttpStatusCode.NotFound, "south");
        Assert.Equal(["Location"], Fields(await Post("non-conformances", Nc(), HttpStatusCode.BadRequest, "south")));
        await Add("non-conformances", Nc(location: "South Plant - Yard", asset: "AST-4"), "south");

        // What concerns the whole company can be read, not changed.
        Assert.Equal(1, N((await Get("certifications", "south"))["total"]));
        await Put("certifications/CERT-0001/renewal", new { Renewal = "Completed" }, HttpStatusCode.Forbidden, "south");
        await Post("authorities", new { Code = "X", Name = "X", Category = "Utilities" }, HttpStatusCode.Forbidden, "south");
        await Put("renewals/settings", new { LeadTime = 5 }, HttpStatusCode.Forbidden, "south");
    }
}

public sealed class ComplianceReminderTests : ComplianceTest
{
    private async Task<List<BsonDocument>> RunAsync()
    {
        using (var scope = Host.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<ComplianceReminders>().RunAsync(default);
        var found = new List<BsonDocument>();
        foreach (var name in await (await Host.Db.ListCollectionNamesAsync()).ToListAsync())
            if (name.Contains("outbox", StringComparison.OrdinalIgnoreCase)) found.AddRange(await Host.Db.GetCollection<BsonDocument>(name).Find(new BsonDocument()).ToListAsync());
        return [.. found.Where(m => !m["_id"].ToString()!.StartsWith("compliance-digest"))];
    }

    [Fact]
    public async Task Each_reminder_goes_out_once_and_the_service_does_what_the_settings_say()
    {
        await Add("certifications", Cert(50));
        await Add("certifications", Cert(300, "ISO-9"));
        await Add("renewals", Item(20));
        await Add("renewals", Item(-3, "AST-2"));
        await Add("renewals", Item(80, "AST-3"));
        await Add("authorities", new { Code = "FES", Name = "Fire", Category = "Utilities" });
        await Post("authorities/FES/regulations", new { Name = "Fire Code", Ref = "FES-1", Frequency = "Annual" });
        await Post("authorities/FES/obligations", new { Title = "Report", Regulation = "FES-1", Owner = "meera", NextDue = Day(3) });

        var first = await RunAsync();
        Assert.Equal(4, first.Count); // certificate, obligation, item due soon, item overdue
        var all = string.Join('\n', first);
        Assert.Contains("ISO-1 ISO 9001", all);
        Assert.Contains("FES: Report", all);
        Assert.Contains("meera", all);
        Assert.Contains("u-ravi", all);
        Assert.Equal(4, (await RunAsync()).Count);

        Assert.Equal(Day(), S((await Get("certifications/CERT-0001"))["certification"]!["renewalTaskOn"]));
        Assert.Equal((0, 0, -1), (N((await Get("renewals/AST-1"))["item"]!["stage"]), N((await Get("renewals/AST-2"))["item"]!["stage"]), N((await Get("renewals/AST-3"))["item"]!["stage"])));
        Assert.Equal("System", S((await Get("renewals/AST-1"))["history"]![0]!["by"]));

        await Put("renewals/AST-1/renewal", new { Action = "completed", NewExpiry = Day(6) });
        Assert.Equal(5, (await RunAsync()).Count); // a new date is a new reminder
    }

    [Fact]
    public async Task Standards_are_checked_a_month_after_the_last_time()
    {
        var key = S((await Add("standards", new { Code = "S", Name = "S", Category = "Quality", Version = "1", Status = "Compliant" }))["standard"]!["key"]);
        await Post($"standards/{key}/requirements", new { Clause = "1", Title = "R", Status = "Non-Compliant" });
        await RunAsync();
        Assert.Empty((await Get("standards/S"))["checks"]!.AsArray());
        await Host.Db.GetCollection<BsonDocument>("compliance_standards").UpdateOneAsync(new BsonDocument("code", "S"), new BsonDocument("$set", new BsonDocument("created_at", DateTime.UtcNow.AddDays(-40))));
        await RunAsync();
        await RunAsync();
        var standard = await Get("standards/S");
        Assert.Equal(("Non-Compliant", "System"), (S(standard["standard"]!["status"]), S(Assert.Single(standard["checks"]!.AsArray())!["by"])));
    }
}
