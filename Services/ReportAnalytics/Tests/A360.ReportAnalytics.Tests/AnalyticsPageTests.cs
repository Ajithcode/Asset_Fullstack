using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using A360.ReportAnalytics.Api.Analytics.Pages;
using static A360.ReportAnalytics.Tests.AnalyticsHost;

namespace A360.ReportAnalytics.Tests;

[Collection("host")]
public sealed class AnalyticsPageTests(AnalyticsHost host)
{
    public static readonly TheoryData<string> Pages = new() { "inventory-analytics", "financial-analytics", "compliance-analytics", "iot-utilization-analytics", "predictive-analytics", "kpi-dashboard" };

    private Task<JsonElement> OverviewAsync(string page, string query = "") => JsonAsync(host.User, $"/api/{page}/overview?{SampleData.Range}{query}");

    private static double Kpi(JsonElement overview, string key) =>
        overview.GetProperty("kpis").EnumerateArray().First(kpi => kpi.GetProperty("key").GetString() == key).GetProperty("data").GetProperty("value").GetDouble();

    private static double Sum(JsonElement values) => values.EnumerateArray().Sum(value => value.ValueKind == JsonValueKind.Null ? 0 : value.GetDouble());

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_page_answers_all_its_reads(string page)
    {
        var filters = await JsonAsync(host.User, $"/api/{page}/filters");
        Assert.Contains("Dubai", filters.GetProperty("filters").GetProperty("location").EnumerateArray().Select(value => value.GetString()));
        await OverviewAsync(page);
        foreach (var preset in new[] { "Year to date", "This month", "Last quarter", "Last 30 days", "Last 12 months" })
        {
            await JsonAsync(host.User, $"/api/{page}/overview?datePreset={preset}");
        }

        await JsonAsync(host.User, $"/api/{page}/compare-periods?{SampleData.Range}&comparePreset=Last quarter");
        var file = await host.User.GetAsync($"/api/{page}/export?{SampleData.Range}");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.Content.Headers.ContentType?.MediaType);
        Assert.True((await file.Content.ReadAsByteArrayAsync()).Length > 1000);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.GetAsync($"/api/{page}/overview?from=31-01-2026")).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Another_client_sees_none_of_it(string page)
    {
        // Tenant and client in the query must not widen what the sign-in allows.
        var body = (await JsonAsync(host.OtherClient, $"/api/{page}/overview?{SampleData.Range}&tenantId=t1&clientId=c1")).GetRawText();
        Assert.DoesNotContain("AST-1", body);
        Assert.DoesNotContain("IT-1", body);
        Assert.DoesNotContain("F-1", body);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Requests_without_a_sign_in_are_refused(string page) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Guarded.GetAsync($"/api/{page}/overview")).StatusCode);

    [Fact]
    public async Task Inventory_follows_the_stock_ledger()
    {
        var overview = await OverviewAsync("inventory-analytics");
        var view = overview.GetProperty("view");
        Assert.Equal(600, Kpi(overview, "inventory-value"));
        Assert.Equal(1, Kpi(overview, "stock-items"));
        Assert.Equal(0, view.GetProperty("opening")[0].GetDouble());
        Assert.Equal(600, view.GetProperty("closing").EnumerateArray().Last().GetDouble());
        for (var i = 0; i < view.GetProperty("labels").GetArrayLength(); i++)
        {
            Assert.Equal(view.GetProperty("closing")[i].GetDouble(),
                view.GetProperty("opening")[i].GetDouble() + view.GetProperty("receipts")[i].GetDouble() - view.GetProperty("issues")[i].GetDouble(), 2);
        }

        Assert.Equal([("Production", 30), ("Unassigned", 10)],
            view.GetProperty("consumption").EnumerateArray().Select(line => (line.GetProperty("name").GetString()!, Sum(line.GetProperty("values")))));
        var reorder = Assert.Single(view.GetProperty("reorderItems").EnumerateArray().ToList());
        Assert.Equal(35, reorder.GetProperty("available").GetDouble());
        Assert.Equal(24, reorder.GetProperty("reorderLevelId").GetString()!.Length);
        var lookups = (await JsonAsync(host.User, "/api/inventory-analytics/filters")).GetProperty("lookups");
        Assert.Equal(["Main", "Second"], lookups.GetProperty("warehouses").EnumerateArray().Select(row => row.GetProperty("name").GetString()));
        Assert.Equal("W1", Assert.Single(lookups.GetProperty("stores").EnumerateArray().ToList()).GetProperty("warehouse").GetString());
        Assert.Equal([55, 5, 0, 0, 0], view.GetProperty("statusCounts").EnumerateArray().Select(value => value.GetDouble()));
        Assert.Equal(50, view.GetProperty("warehouses").EnumerateArray().First(row => row.GetProperty("code").GetString() == "W1").GetProperty("utilization").GetDouble());
    }

    [Fact]
    public async Task A_warehouse_filter_turns_a_transfer_into_a_receipt()
    {
        var overview = await OverviewAsync("inventory-analytics", "&warehouse=Second");
        Assert.Equal(200, Kpi(overview, "inventory-value"));
        Assert.Equal(200, Sum(overview.GetProperty("view").GetProperty("receipts")));
        Assert.Equal(0, Sum(overview.GetProperty("view").GetProperty("issues")));
    }

    [Fact]
    public async Task Financial_converts_currency_and_depreciates_by_day()
    {
        var overview = await OverviewAsync("financial-analytics");
        Assert.Equal(36725, Kpi(overview, "asset-value"));
        Assert.Equal(1100, Kpi(overview, "maintenance"));
        Assert.InRange(Kpi(overview, "nbv"), 33050, 33054); // one tenth written off after a year
        Assert.Equal(0, Kpi(overview, "capex"));
        var center = overview.GetProperty("view").GetProperty("costCenters")[0];
        Assert.Equal("Over Budget", center.GetProperty("status").GetString());
        Assert.Equal(300, overview.GetProperty("view").GetProperty("siteMaintenance")[0].GetProperty("contractor").GetDouble());
        Assert.Contains(overview.GetProperty("unavailable").EnumerateArray(), note => note.GetString()!.Contains("XYZ"));
        Assert.Equal(0, Kpi(await OverviewAsync("financial-analytics", "&location=Sharjah"), "asset-value"));
    }

    [Fact]
    public async Task Compliance_scores_completed_inspections()
    {
        var overview = await OverviewAsync("compliance-analytics");
        Assert.Equal(66.7, Kpi(overview, "compliance-score"));
        Assert.Equal(1, Kpi(overview, "critical-findings"));
        Assert.Equal(1, Kpi(overview, "overdue-capa"));
        Assert.Equal(75, Kpi(overview, "inspection-completion"));
        Assert.Equal(1, Kpi(overview, "expiring"));
        Assert.Equal(overview.GetProperty("view").GetProperty("risks").GetArrayLength(), Kpi(overview, "risks"));
        var status = overview.GetProperty("view").GetProperty("status");
        Assert.Equal((2, 0, 1, 1), (status.GetProperty("compliant").GetInt32(), status.GetProperty("partial").GetInt32(), status.GetProperty("nonCompliant").GetInt32(), status.GetProperty("notAssessed").GetInt32()));
        Assert.Equal(50, Kpi(await OverviewAsync("compliance-analytics", "&area=Safety"), "compliance-score"));
    }

    [Fact]
    public async Task IoT_reports_the_device_and_its_asset()
    {
        var overview = await OverviewAsync("iot-utilization-analytics");
        Assert.Equal(75, Kpi(overview, "utilization"));
        Assert.Equal(9.5, Kpi(overview, "availability")); // 2 of the 21 days since it was fitted, the first and today included
        Assert.Equal(1, Kpi(overview, "alerts"));
        var asset = overview.GetProperty("view").GetProperty("assets")[0];
        Assert.Equal(("Online", "Vibration Sensors", "AST-1"), (asset.GetProperty("status").GetString(), asset.GetProperty("deviceType").GetString(), asset.GetProperty("id").GetString()));
        Assert.Equal(12, asset.GetProperty("history").GetArrayLength());
        Assert.Equal(75, asset.GetProperty("history")[11].GetDouble());
        Assert.Equal(JsonValueKind.Null, asset.GetProperty("history")[0].ValueKind);
        Assert.Equal(0, (await OverviewAsync("iot-utilization-analytics", "&location=Sharjah")).GetProperty("view").GetProperty("assets").GetArrayLength());
    }

    [Fact]
    public async Task Predictions_are_judged_against_what_happened()
    {
        var overview = await OverviewAsync("predictive-analytics");
        Assert.Equal(2, Kpi(overview, "monitored"));
        Assert.Equal(1, Kpi(overview, "high-risk"));
        Assert.Equal(50, Kpi(overview, "accuracy")); // one right, one false alarm
        var urgent = overview.GetProperty("view").GetProperty("actionList")[0];
        Assert.Equal(("AST-1", "Critical", 70, 10), (urgent.GetProperty("id").GetString(), urgent.GetProperty("risk").GetString(), urgent.GetProperty("riskScore").GetDouble(), urgent.GetProperty("failureWindowDays").GetInt32()));
    }

    [Fact]
    public async Task Kpis_match_their_pages()
    {
        var kpis = (await OverviewAsync("kpi-dashboard")).GetProperty("view").GetProperty("kpis").EnumerateArray().ToDictionary(kpi => kpi.GetProperty("id").GetString()!);
        Assert.Equal(KpiCatalog.BuiltIn.Count, kpis.Keys.Count(id => !id.StartsWith("custom-")));
        Assert.Equal(600, kpis["inventoryValue"].GetProperty("value").GetDouble());
        Assert.Equal(66.7, kpis["compliance"].GetProperty("value").GetDouble());
        Assert.Equal(1, kpis["overdueWo"].GetProperty("value").GetDouble());
        Assert.Equal((1100, 1000, "Over Budget"), (kpis["cost"].GetProperty("value").GetDouble(), kpis["cost"].GetProperty("target").GetDouble(), kpis["cost"].GetProperty("status").GetString()));
        Assert.Equal("No Data", kpis["opex"].GetProperty("status").GetString());

        var unit = (await OverviewAsync("kpi-dashboard", "&businessUnit=North")).GetProperty("view").GetProperty("kpis").EnumerateArray().First(kpi => kpi.GetProperty("id").GetString() == "inventoryValue");
        Assert.Equal(JsonValueKind.Null, unit.GetProperty("value").ValueKind);

        var history = await JsonAsync(host.User, "/api/kpi-dashboard/history?months=3");
        Assert.Equal(3, history.GetProperty("labels").GetArrayLength());
        Assert.Equal(600, history.GetProperty("series").EnumerateArray().First(row => row.GetProperty("id").GetString() == "inventoryValue").GetProperty("values")[2].GetDouble());
        var before = await JsonAsync(host.User, "/api/kpi-dashboard/history?months=2&monthsBack=1");
        Assert.Equal(history.GetProperty("labels")[1].GetString(), before.GetProperty("labels")[1].GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.GetAsync("/api/kpi-dashboard/history?monthsBack=99")).StatusCode);
    }

    [Fact]
    public async Task Action_plans_are_kept_for_the_company()
    {
        const string url = "/api/analytics-action-plans";
        var owners = (await JsonAsync(host.User, $"{url}/options")).GetProperty("owners").EnumerateArray().Select(name => name.GetString()).ToList();
        Assert.Equal(["Nadia", "sara"], owners);
        var plan = new { page = "inventory-analytics", title = "Clear slow stock", owner = "Nadia", due = SampleData.Now.AddDays(5).ToString("yyyy-MM-dd"), priority = "high", notes = "Sell it" };
        var created = await host.User.PostAsJsonAsync(url, plan);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Matches(@"^AP-\d{4}-\d{5}$", (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("planId").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.PostAsJsonAsync(url, plan with { due = "2020-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.PostAsJsonAsync(url, plan with { owner = " " })).StatusCode);
        Assert.Equal("High", Assert.Single((await JsonAsync(host.Colleague, $"{url}?page=inventory-analytics")).EnumerateArray().ToList()).GetProperty("priority").GetString());
        Assert.Equal(0, (await JsonAsync(host.OtherClient, url)).GetArrayLength());
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Guarded.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Saved_views_are_private_and_apply()
    {
        const string url = "/api/inventory-analytics/views";
        var body = new { viewName = "Second only", isDefault = true, filters = new Dictionary<string, string?> { ["warehouse"] = "Second", ["datePreset"] = "Last 12 months" }, tenantId = "x", clientId = "x" };
        var created = await host.User.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("viewId").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.PostAsJsonAsync(url, body)).StatusCode);
        var applied = await JsonAsync(host.User, $"/api/inventory-analytics/overview?viewId={id}");
        Assert.Equal(200, Kpi(applied, "inventory-value"));
        Assert.Equal(12, applied.GetProperty("view").GetProperty("labels").GetArrayLength());
        Assert.Equal(600, Kpi(await JsonAsync(host.User, $"/api/inventory-analytics/overview?viewId={id}&warehouse=all"), "inventory-value"));
        Assert.Equal(1, (await JsonAsync(host.Colleague, url)).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Colleague.DeleteAsync($"{url}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{url}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Kpi_definitions_and_boards_can_be_managed()
    {
        const string url = "/api/kpi-dashboard";
        var kpi = new { name = "Training hours", module = "Operations", unit = "hrs", value = 90, target = 100, direction = "higher", owner = "HR" };
        var created = await host.User.PostAsJsonAsync($"{url}/kpis", kpi);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await host.User.PostAsJsonAsync($"{url}/kpis", kpi)).StatusCode);
        Assert.Contains((await JsonAsync(host.Colleague, $"{url}/overview?{SampleData.Range}")).GetProperty("view").GetProperty("kpis").EnumerateArray(),
            row => row.GetProperty("id").GetString() == id && row.GetProperty("status").GetString() == "At Risk");

        Assert.Equal(HttpStatusCode.OK, (await host.User.PutAsJsonAsync($"{url}/kpis/health", new { name = "Asset Health Score", target = 70, owner = "Ops" })).StatusCode);
        Assert.Equal(70, (await JsonAsync(host.Colleague, $"{url}/kpis")).EnumerateArray().First(row => row.GetProperty("id").GetString() == "health").GetProperty("target").GetDouble());
        Assert.Equal(85, (await JsonAsync(host.OtherClient, $"{url}/kpis")).EnumerateArray().First(row => row.GetProperty("id").GetString() == "health").GetProperty("target").GetDouble());

        Assert.Equal(HttpStatusCode.OK, (await host.User.PutAsJsonAsync($"{url}/kpis/mttr", new { name = "MTTR", target = 8, direction = "higher" })).StatusCode);
        Assert.Equal("higher", (await JsonAsync(host.User, $"{url}/kpis")).EnumerateArray().First(row => row.GetProperty("id").GetString() == "mttr").GetProperty("direction").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{url}/kpis/mttr")).StatusCode);

        var hidden = new { items = new[] { new { id = "pm", visible = false } } };
        Assert.Equal(HttpStatusCode.OK, (await host.User.PutAsJsonAsync($"{url}/boards/finance", hidden)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{url}/boards/finance")).StatusCode);

        var layout = new { items = new[] { new { id = "pm", visible = true }, new { id = "health", visible = false } } };
        Assert.Equal(HttpStatusCode.OK, (await host.User.PutAsJsonAsync($"{url}/boards/executive", layout)).StatusCode);
        Assert.Equal(1, (await JsonAsync(host.User, $"{url}/boards"))[0].GetProperty("ids").GetArrayLength());
        Assert.Equal(12, (await JsonAsync(host.Colleague, $"{url}/boards"))[0].GetProperty("ids").GetArrayLength());
        Assert.Equal(HttpStatusCode.Created, (await host.User.PostAsJsonAsync($"{url}/boards", new { label = "Mine", layout.items })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{url}/boards/executive")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.User.DeleteAsync($"{url}/kpis/{id}")).StatusCode);
    }
}
