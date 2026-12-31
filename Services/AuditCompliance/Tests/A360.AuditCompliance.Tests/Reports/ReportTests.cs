using System.Net;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Api.Reports;
using A360.AuditCompliance.Tests.AssetAudit;
using A360.AuditCompliance.Tests.ComplianceManagement;
using ClosedXML.Excel;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.Reports;

public sealed class ReportTests : ComplianceTest
{
    private const string Management = "/api/audit-compliance/compliance-management/";
    private const string CapaRoute = "/api/audit-compliance/capa-management/corrective-actions";
    private const string InspectionRoute = "/api/audit-compliance/inspection-compliance/inspections";

    protected override string Route => "/api/audit-compliance/reports";

    private static object Report(string group = "certification", string type = "Detail", string? from = null, string? to = null, string name = "Certificates – Q4") => new { Name = name, Group = group, Type = type, From = from, To = to };

    private Task<JsonNode> Create(string path, object body) => Host.PostAsync(path, body, HttpStatusCode.Created);

    private static string Figures(JsonNode r) => $"{r["preview"]!["compliant"]} {r["preview"]!["inProgress"]} {r["preview"]!["nonCompliant"]} {r["preview"]!["na"]} {r["preview"]!["percent"]?.ToString() ?? "-"}";

    private async Task<string[]> Csv(JsonNode report) => (await Text($"/{S(report["id"])}/download?format=CSV")).Trim().Split("\r\n");

    private object Corrective(int due, string location = "North Plant – Hall") => new { Title = "Gauge", Description = "D", Priority = "High", Due = Day(due), Asset = "AST-1", Location = location, Owner = "Quality Team" };

    [Fact]
    public async Task Keeps_every_field_of_the_form()
    {
        Assert.Equal(["Name"], Fields(await Post("", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["Group", "To", "Type"], Fields(await Post("", new { Name = "X", Group = "nope", Type = "nope", From = Day(), To = Day(-1) }, HttpStatusCode.BadRequest)));
        var r = await Add("", Report(from: Day(-10), to: Day(-1)));
        Assert.Equal(("RPT-0001", "Certificates – Q4", "certification", "Detail", Day(-10), Day(-1), "Generated", "boss", Day()),
            (S(r["id"]), S(r["name"]), S(r["group"]), S(r["type"]), S(r["from"]), S(r["to"]), S(r["status"]), S(r["owner"]), S(r["lastGenerated"])));
        Assert.Equal(("0 0 0 0 -", null, null), (Figures(r), (string?)r["schedule"], (string?)r["nextDue"])); // nothing to report isn't 0%
        Assert.Equal(r.ToJsonString(), (await Get("/rpt-0001")).ToJsonString());
        var plain = await Add("", new { Name = "Plain" });
        Assert.Equal(("compliance", "Summary", Day(-24), Day()), (S(plain["group"]), S(plain["type"]), S(plain["from"]), S(plain["to"])));
        await Delete("/RPT-0001");
        await Get("/RPT-0001", expected: HttpStatusCode.NotFound);
        Assert.Equal(1, await Host.Db.GetCollection<BsonDocument>("compliance_report_contents").CountDocumentsAsync(new BsonDocument()));
    }

    [Fact]
    public async Task Certificates_permits_and_expiry()
    {
        await Create(Management + "certifications", Cert(400, "ISO-1"));
        await Create(Management + "certifications", Cert(20, "ISO-2"));
        await Create(Management + "certifications", Cert(-5, "ISO-3", issued: -100));
        await Create(Management + "permits", Permit(Day(-1) + "T08:00", Day(3) + "T17:00"));
        await Create(Management + "renewals", Item(-3));
        await Create(Management + "renewals", Item(200, "AST-2"));
        var certificates = await Add("", Report());
        Assert.Equal("2 0 1 0 66", Figures(certificates)); // expiring is still valid
        Assert.Equal(66.7, (double)certificates["trend"]![5]!["percent"]!);
        Assert.Equal(6, certificates["trend"]!.AsArray().Count);
        var lines = await Csv(certificates);
        Assert.Equal("Category,ID,Name,Type,Site,Status,Date,Due / Valid Until,Owner", lines[0]);
        Assert.Equal($"Certification,CERT-0001,ISO 9001,Quality,,Valid,{Day(-300)},{Day(400)},Meera Nair", lines[1]);

        Assert.Equal("0 1 0 0 -", Figures(await Add("", Report("permit")))); // waits for approval
        Assert.Equal("0 0 0 0 -", Figures(await Add("", Report("permit", from: Day(-30), to: Day(-20)))));
        var expiry = await Add("", Report("expiry", "Alert"));
        Assert.Equal("3 0 2 0 60", Figures(expiry));
        Assert.Equal(["CERT-0003", "AST-1", "CERT-0002"], (await Csv(expiry)).Skip(1).Select(l => l.Split(',')[1])); // first due first, valid ones left out
    }

    [Fact]
    public async Task Actions_non_conformances_and_inspections_of_the_period()
    {
        await Create(CapaRoute, Corrective(10));
        await Create(CapaRoute, Corrective(5));
        await Host.PutAsync($"{CapaRoute}/CAPA-{Today.Year}-0002/status", new { Status = "Closed" });
        await Create(Management + "non-conformances", Nc());
        await Create(InspectionRoute, new { AssetCode = "AST-1", Type = "Safety", Planned = Day(), Location = "North Plant – Hall" });
        await Host.PutAsync($"{InspectionRoute}/INS-{Today.Year}-0001/checklist", new { Results = Enumerable.Repeat("Pass", 11).Append("Fail") });
        var capa = await Add("", Report("capa", "Summary"));
        Assert.Equal("1 1 0 0 100", Figures(capa));
        Assert.Equal(["Category,Group,Total,Compliant,In Progress,Non-Compliant,Not Applicable,Compliance %", "CAPA,Corrective,2,1,1,0,0,100"], await Csv(capa));
        Assert.Equal("0 0 0 0 -", Figures(await Add("", Report("capa", from: Day(-20), to: Day(-10)))));
        Assert.Equal("0 1 0 0 -", Figures(await Add("", Report("nc"))));
        Assert.Equal("0 0 1 0 0", Figures(await Add("", Report("inspection"))));

        var all = await Add("", Report("analytics", "Trend"));
        Assert.Equal("1 2 1 0 50", Figures(all));
        var trend = await Csv(all);
        Assert.Equal((7, "Month,Checked,Compliance %"), (trend.Length, trend[0]));
        Assert.EndsWith(",2,50", trend[6]);
        Assert.EndsWith(",0,", trend[1]);
    }

    [Fact]
    public async Task Requirements_obligations_and_audits()
    {
        var key = S((await Create(Management + "standards", new { Code = "ISO 1", Name = "Safety", Category = "Quality", Version = "1", Status = "Partial" }))["standard"]!["key"]);
        foreach (var (clause, status) in new[] { ("1", "Compliant"), ("2", "Partial"), ("3", "Non-Compliant"), ("4", "Not Applicable") })
            await Host.PostAsync($"{Management}standards/{key}/requirements", new { Clause = clause, Title = "R", Status = status });
        await Host.PostAsync($"{Management}standards/{key}/checks");
        await Create(Management + "authorities", new { Code = "FES", Name = "Fire", Category = "Fire & Life Safety" });
        await Host.PostAsync(Management + "authorities/FES/regulations", new { Name = "Code", Ref = "F-1", Frequency = "Monthly" });
        await Host.PostAsync(Management + "authorities/FES/obligations", new { Title = "Late", Regulation = "F-1", NextDue = Day(-1) });
        var compliance = await Add("", Report("compliance"));
        Assert.Equal("1 1 2 1 33", Figures(compliance));
        Assert.Equal(33.3, (double)compliance["trend"]![5]!["percent"]!);
        Assert.False((bool)compliance["periodApplies"]!);

        var code = await Host.CreateAsync(AuditHost.Campaign("Plant", "South Plant"));
        await Host.PostAsync($"verification/{code}/assets/bulk-verify", new { Ids = new[] { "AST-4" } });
        await Host.PostAsync("findings", new { Campaign = code, Finding = "No label", Severity = "High", Owner = "Meera Nair", Due = Day(5) }, HttpStatusCode.Created);
        var audit = await Add("", Report("audit"));
        Assert.Equal("1 1 0 0 100", Figures(audit));
        Assert.Contains(await Csv(audit), l => l.Contains(",No label,Finding (High),,Open,"));
    }

    [Fact]
    public async Task Is_kept_as_it_was_until_generated_again()
    {
        await Create(Management + "certifications", Cert());
        var r = await Add("", Report());
        await Create(Management + "certifications", Cert(certNo: "ISO-2"));
        Assert.Equal(("1 0 0 0 100", 2), (Figures(await Get("/RPT-0001")), (await Csv(r)).Length));
        Assert.Equal("2 0 0 0 100", Figures(await Post("/RPT-0001/generate")));
        Assert.Equal(3, (await Csv(r)).Length);
        Assert.Equal(Day(-3), S((await Post("/RPT-0001/generate", new { From = Day(-3) }))["from"]));
        Assert.Equal(["To"], Fields(await Post("/RPT-0001/generate", new { From = Day(3) }, HttpStatusCode.BadRequest)));
        Assert.Equal(1, await Host.Db.GetCollection<BsonDocument>("compliance_report_contents").CountDocumentsAsync(new BsonDocument()));
    }

    [Fact]
    public async Task Downloads_in_every_format()
    {
        await Create(Management + "certifications", Cert(name("=1+1")));
        await Add("", Report());
        using (var pdf = await Host.RawAsync(HttpMethod.Get, Route + "/RPT-0001/download"))
        {
            Assert.Equal(("application/pdf", "Certificates-Q4.pdf"), (pdf.Content.Headers.ContentType!.MediaType, pdf.Content.Headers.ContentDisposition!.FileNameStar));
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(), 0, 4));
        }

        await Put("/settings", new { Format = "Excel" });
        using var excel = await Host.RawAsync(HttpMethod.Get, Route + "/RPT-0001/download");
        using var book = new XLWorkbook(await excel.Content.ReadAsStreamAsync());
        var sheet = book.Worksheet(1);
        Assert.Equal("Certificates – Q4", sheet.Cell(1, 1).GetString());
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "CERT-0001");
        Assert.DoesNotContain(sheet.CellsUsed(), c => c.HasFormula);
        Assert.Contains("'=1+1", await Text("/RPT-0001/download?format=CSV"));
        Assert.Equal(["Format"], Fields(await Get("/RPT-0001/download?format=Word", expected: HttpStatusCode.BadRequest)));

        object name(string text) => new { CertNo = "C", Name = text, Type = "Quality", Issuer = "ISO", Scope = "All", Owner = "Meera Nair", IssueDate = Day(-10), ValidUntil = Day(300) };
        static object Cert(object body) => body;
    }

    [Fact]
    public async Task Is_scheduled_and_unscheduled()
    {
        await Add("", Report());
        Assert.Equal(["NextDue", "Recipients"], Fields(await Put("/RPT-0001/schedule", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["Frequency", "NextDue", "Recipients"], Fields(await Put("/RPT-0001/schedule", new { Frequency = "Hourly", NextDue = Day(-1), Recipients = "nobody" }, HttpStatusCode.BadRequest)));
        var r = await Put("/RPT-0001/schedule", new { Frequency = "Weekly", NextDue = Day(), Recipients = "a@b.example, c@d.example" });
        Assert.Equal(("Scheduled", "Weekly", Day(), "a@b.example, c@d.example"), (S(r["status"]), S(r["schedule"]), S(r["nextDue"]), S(r["recipients"])));
        var run = await Post("/RPT-0001/generate");
        Assert.Equal(("Generated", "Weekly", Day(7)), (S(run["status"]), S(run["schedule"]), S(run["nextDue"])));
        Assert.Equal(Day(7), S((await Post("/RPT-0001/generate"))["nextDue"])); // an extra one doesn't use up the next run
        var off = await Delete("/RPT-0001/schedule", HttpStatusCode.OK);
        Assert.Equal(("Generated", null, null, ""), (S(off["status"]), (string?)off["schedule"], (string?)off["nextDue"], S(off["recipients"])));
    }

    [Fact]
    public async Task Lists_counts_and_settings()
    {
        await Add("", Report());
        await Add("", Report("capa", "Summary", name: "Actions"));
        await Add("", Report("capa", "Alert", name: "Late actions"), "auditor");
        await Put("/RPT-0002/schedule", new { NextDue = Day(3), Recipients = "a@b.example" });
        var list = await Get("?group=capa&pageSize=1");
        Assert.Equal((2, 3, "RPT-0003", 2), (N(list["total"]), N(list["all"]), S(list["rows"]![0]!["id"]), N(list["groups"]!.AsArray().Single(g => S(g!["key"]) == "capa")!["count"])));
        Assert.Equal((1, 2, 1, 1), (N((await Get("?tab=scheduled"))["total"]), N((await Get("?tab=mine"))["total"]), N((await Get("?search=alert"))["total"]), N((await Get("?status=Scheduled&group=all"))["total"])));
        Assert.Equal(["Tab"], Fields(await Get("?tab=nope", expected: HttpStatusCode.BadRequest)));
        var csv = (await Text("/export?codes=RPT-0002")).Trim().Split("\r\n");
        Assert.Equal($"RPT-0002,Actions,CAPA,Summary,{Day()},Scheduled,Weekly,{Day(3)},boss", csv[1]);

        await Host.Db.GetCollection<BsonDocument>("compliance_reports").UpdateOneAsync(new BsonDocument("code", "RPT-0001"), new BsonDocument("$set", new BsonDocument { { "schedule", "Daily" }, { "next_due", Today.AddDays(-2) } }));
        var summary = await Get("/summary");
        Assert.Equal((3, 2, 3, 1, Day(3)), (N(summary["total"]), N(summary["scheduled"]), N(summary["generatedThisMonth"]), N(summary["overdue"]), S(summary["nextDue"])));

        Assert.Equal(("PDF", true, true, "12 months"), await Saved());
        await Put("/settings", new { Keep = "3 months", Logo = false });
        Assert.Equal(("PDF", false, true, "3 months"), await Saved());
        Assert.Equal(["Format", "Keep"], Fields(await Put("/settings", new { Format = "Word", Keep = "ever" }, HttpStatusCode.BadRequest)));
        Assert.Equal("boss", S((await Get("/options"))["me"]));
        Assert.Equal((9, 6), ((await Get("/options"))["groups"]!.AsArray().Count, (await Get("/templates")).AsArray().Count));

        async Task<(string, bool, bool, string)> Saved()
        {
            var s = await Get("/settings");
            return (S(s["format"]), (bool)s["logo"]!, (bool)s["emailOnGenerate"]!, S(s["keep"]));
        }
    }

    [Fact]
    public async Task Holds_only_what_its_maker_may_see()
    {
        await Create(CapaRoute, Corrective(10));
        await Create(CapaRoute, Corrective(10, "South Plant – Yard"));
        Assert.Equal("0 2 0 0 -", Figures(await Add("", Report("capa"))));
        var own = await Add("", Report("capa"), "south");
        Assert.Equal(("0 1 0 0 -", "south"), (Figures(own), S(own["limitedTo"])));
        Assert.Equal(1, N((await Get("", "south"))["total"]));
        foreach (var path in new[] { "/RPT-0001", "/RPT-0001/download" }) await Get(path, "south", HttpStatusCode.NotFound);
        await Delete("/RPT-0001", HttpStatusCode.NotFound, "south");
        await Get("/RPT-0002");
        await Post("/RPT-0002/generate", expected: HttpStatusCode.Conflict); // would put every site into it
        await Post("/RPT-0002/generate", user: "south");
        await Get("", "outsider", HttpStatusCode.Forbidden);
        await Delete("/RPT-0001", HttpStatusCode.Forbidden, "auditor");
    }

    [Theory]
    [InlineData("Daily", "2027-01-31", "2027-02-10", "2027-02-11")]
    [InlineData("Weekly", "2027-01-31", "2027-02-07", "2027-02-14")]
    [InlineData("Monthly", "2027-01-31", "2027-02-28", "2027-03-31")]
    [InlineData("Quarterly", "2027-01-31", "2027-01-31", "2027-04-30")]
    public void Finds_the_next_run(string frequency, string first, string after, string next) => Assert.Equal(DateTime.Parse(next), ReportRules.NextRun(DateTime.Parse(first), frequency, DateTime.Parse(after)));
}
