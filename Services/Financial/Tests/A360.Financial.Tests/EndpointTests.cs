using System.Net;
using System.Text.Json;
using A360.Financial.Api.Registers;
using A360.Financial.Api.Reports;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Financial.Tests;

/// <summary>Reading and changing the screens over HTTP. Each test uses rows no other test changes.</summary>
public sealed class ScreenEndpointTests(FinancialHost host) : IClassFixture<FinancialHost>
{
    private readonly HttpClient _full = host.As("sara|c1|full");

    [Fact]
    public async Task Every_screen_answers_from_the_other_modules_records()
    {
        foreach (var slug in RegisterCatalog.All.Select(d => d.Slug).Append(RegisterCatalog.Reports))
        {
            var screen = await _full.Json(slug);
            Assert.Equal("INR", screen.GetProperty("currency").GetString());
            Assert.DoesNotContain("ZZ-9", screen.GetRawText());
            Assert.DoesNotContain("999999", screen.GetRawText());
        }

        Assert.Contains("AC-001", (await _full.Json("net-book-value")).Keys());
        Assert.Contains("WO-1/2", (await _full.Json("labor-cost")).Keys());
        Assert.Equal(500m, (await _full.Json("energy-cost")).GetProperty("rows")[0].Amount("consumption"));
        Assert.Equal(["AC-003"], (await _full.Json("disposal-value")).Keys());
        Assert.Equal(["WO-1"], (await _full.Json("maintenance-cost?maintenanceType=Corrective&pageSize=1")).Keys());
        Assert.Equal(["AC-002"], (await _full.Json("acquisition-cost?search=fan")).Keys());
        Assert.Equal("AC-003", (await _full.Json("acquisition-cost?sort=cost&site=S-Dubai")).GetProperty("rows")[0].GetProperty("key").GetString());
        await Http.Read(await _full.GetAsync("nothing-here"), 404);
        await Http.Read(await _full.GetAsync("labor-cost?from=2026-13-01"), 400);
    }

    [Fact]
    public async Task A_limited_caller_sees_and_changes_only_their_site()
    {
        var limited = host.As("omar|c1|Sharjah");
        Assert.Equal(["AC-002"], (await limited.Json("acquisition-cost")).Keys());
        Assert.Equal(["WO-2"], (await limited.Json("maintenance-cost")).Keys());
        await limited.Put("maintenance-cost/rows/WO-1", new { cost = 1 }, 404);
        await limited.Post("installation-cost/rows", new { asset = "AC-001", site = "Dubai", vendor = "x", cost = 1, startDate = "2026-01-01" }, 400);
        await limited.Post("installation-cost/rows", new { asset = "New thing", site = "Dubai", vendor = "x", cost = 1, startDate = "2026-01-01" }, 403);
        await limited.Put("settings", new { currency = "AED" }, 403);
        await Http.Read(await host.As("nobody").GetAsync("acquisition-cost"), 503);
    }

    [Fact]
    public async Task Changes_are_kept_over_the_source_with_their_history_and_can_be_undone()
    {
        var changed = await _full.Put("labor-cost/rows/WO-1%2F2?reason=Wrong%20timesheet", new { hours = 3 });
        Assert.Equal((300m, "Adjusted"), (changed.Amount("laborCost"), changed.GetProperty("origin").GetString()));
        Assert.Equal(200 + 300 + 100 + 25, (await _full.Json("maintenance-cost/rows/WO-1")).Amount("cost"));
        var order = await host.Database.GetCollection<BsonDocument>("work_orders").Find(new BsonDocument("work_order_id", "WO-1")).SingleAsync();
        Assert.Equal(1, order["labour"][1]["hours"].ToInt32()); // the work order itself is untouched

        var change = Assert.Single((await _full.Json("labor-cost/history?key=WO-1/2")).EnumerateArray());
        Assert.Equal(("sara", "Wrong timesheet"), (change.GetProperty("by").GetString(), change.GetProperty("reason").GetString()));
        Assert.Equal((1m, 3m), (change.GetProperty("from").Amount("hours"), change.GetProperty("to").Amount("hours")));

        Assert.Equal("Source", (await _full.Put("labor-cost/restore/WO-1/2", new { })).GetProperty("origin").GetString());
        await _full.Put("labor-cost/restore/WO-1/2", new { }, 404);
    }

    [Fact]
    public async Task A_deleted_source_row_stays_away_until_it_is_restored()
    {
        var key = (await _full.Json("downtime-cost")).Keys().Single(k => k.StartsWith("DT-") && k.Length == 11);
        await _full.Delete($"downtime-cost/rows/{key}");
        Assert.DoesNotContain(key, (await _full.Json("downtime-cost")).Keys());
        await _full.Delete($"downtime-cost/rows/{key}", 404);
        Assert.Equal(key, (await _full.Put($"downtime-cost/restore/{key}", new { })).GetProperty("key").GetString());
    }

    [Fact]
    public async Task Rows_are_added_changed_and_deleted()
    {
        var added = await _full.Post("installation-cost/rows", new { asset = "AC-002", site = "Sharjah", vendor = "Acme", cost = 1500, startDate = "2026-02-01", endDate = "2026-02-02" });
        var key = added.GetProperty("installationId").GetString()!;
        Assert.StartsWith("INS-", key);
        Assert.Equal(("AC-002 – Fan", 2m), (added.GetProperty("asset").GetString(), added.Amount("durationDays")));
        Assert.Equal(21_500m, (await _full.Json("capitalization/rows/AC-002")).Amount("capitalized"));
        Assert.Equal(1600m, (await _full.Put($"installation-cost/rows/{key}", new { cost = 1600 })).Amount("cost"));
        await _full.Put($"installation-cost/rows/{key}", new { endDate = "2026-01-01" }, 400);
        await _full.Post("installation-cost/rows", new { installationId = key, asset = "x", site = "Sharjah", vendor = "Acme", cost = 1, startDate = "2026-02-01" }, 409);
        await _full.Delete($"installation-cost/rows/{key}");
        await Http.Read(await _full.GetAsync($"installation-cost/rows/{key}"), 404);
        await _full.Post("installation-cost/rows", new { installationId = key, asset = "x", site = "Sharjah", vendor = "Acme", cost = 1, startDate = "2026-02-01" }); // the number is free again
    }

    [Fact]
    public async Task Wrong_input_is_refused_with_the_field()
    {
        async Task Refused(string slug, object body, string field) => Assert.True((await _full.Post($"{slug}/rows", body, 400)).GetProperty("errors").TryGetProperty(field, out _));
        await Refused("maintenance-cost", new { assetName = "x", vendor = "x", date = "2026-01-01", cost = -5 }, "cost");
        await Refused("maintenance-cost", new { assetName = "x", vendor = "x", date = "soon", cost = 5 }, "date");
        await Refused("maintenance-cost", new { assetName = "x", vendor = "x", date = "2026-01-01", cost = 5, status = "Whatever" }, "status");
        await Refused("maintenance-cost", new { vendor = "x", date = "2026-01-01", cost = 5 }, "assetName");
        await Refused("acquisition-cost", new { assetId = "NOPE", poNo = "1", acquisitionDate = "2026-01-01", cost = 5 }, "assetId");
        await _full.Post("acquisition-cost/rows", new { assetId = "AC-001", poNo = "1", acquisitionDate = "2026-01-01", cost = 5 }, 409);
        await _full.Post("net-book-value/rows", new { }, 409);
        await _full.Post("total-cost-of-ownership/rows", new { }, 409);
        Assert.True((await _full.Put("acquisition-cost/rows/AC-001", new { assetName = "Other" }, 400)).GetProperty("errors").TryGetProperty("assetName", out _));
        Assert.Equal("Source", (await _full.Put("acquisition-cost/rows/AC-001", new { assetId = "AC-001", assetName = "Chiller", cost = 100000 })).GetProperty("origin").GetString()); // nothing changed
    }

    [Fact]
    public async Task A_screen_says_what_its_form_asks_and_what_it_refuses()
    {
        var disposal = await _full.Json("disposal-value");
        var fields = disposal.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("key").GetString()!);
        Assert.True(fields["assetName"].GetProperty("readOnly").GetBoolean());
        Assert.Equal(3, fields["disposalType"].GetProperty("options").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, disposal.GetProperty("refusals").GetProperty("add").ValueKind);
        Assert.Contains("calculated", (await _full.Json("total-cost-of-ownership")).GetProperty("refusals").GetProperty("add").GetString());
        var part = (await _full.Json("spare-parts-costs")).GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()).ToList();
        Assert.Contains("date", part); // a new row is a consumption
        Assert.DoesNotContain("consumptionId", part);
        Assert.Equal("HVAC", (await _full.Json("maintenance-cost")).GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "category").GetProperty("options")[0].GetString());
    }

    [Fact]
    public async Task The_parts_of_a_purchase_cost_leave_the_base_price()
    {
        await _full.Put("acquisition-cost/rows/AC-002", new { deliveryCost = 15000, otherCharges = 6000 }, 400);
        var row = await _full.Put("acquisition-cost/rows/AC-002", new { deliveryCost = 1500, otherCharges = 500 });
        Assert.Equal((18_000m, 10m, 0m, 1m), (row.Amount("basePrice"), row.Amount("usefulLife"), row.Amount("residualValue"), row.Amount("exchangeRate")));
        Assert.Equal("invoice.pdf", row.GetProperty("documents")[0].GetProperty("name").GetString());
        await _full.Put("acquisition-cost/restore/AC-002", new { });
    }

    [Fact]
    public async Task Only_an_approver_approves_a_budget()
    {
        var planner = host.As("omar|c1|view-edit");
        await planner.Post("budget-capex-planning/rows", new { project = "Boiler", category = "HVAC", plannedDate = "Q1 2027", budget = 900, status = "Approved" }, 403);
        await planner.Post("budget-capex-planning/rows", new { project = "Boiler", category = "HVAC", plannedDate = "Q1 2027", budget = 900 });
        await planner.Put("budget-capex-planning/rows/Boiler", new { status = "Approved" }, 403);
        await _full.Put("budget-capex-planning/rows/Boiler", new { status = "Approved" });
        await planner.Post("budget-capex-planning/rows", new { project = "X", category = "HVAC", plannedDate = "next year", budget = 900 }, 400);
    }

    [Fact]
    public async Task An_opening_balance_is_set_from_either_book_screen()
    {
        var row = await _full.Put("net-book-value/rows/AC-003", new { accumDep = 2000 });
        Assert.Equal((2000m, 3000m), (Math.Round(row.Amount("accumDep")!.Value), Math.Round(row.Amount("nbv")!.Value)));
        Assert.Equal(2000m, Math.Round((await _full.Json("accumulated-depreciation/rows/AC-003")).Amount("accumDep")!.Value));
        await _full.Put("net-book-value/rows/AC-003", new { accumDep = 6000 }, 400);
        await _full.Put("net-book-value/rows/AC-003", new { capitalizedCost = 1 }, 400);
        await _full.Put("net-book-value/restore/AC-003", new { });
    }

    [Fact]
    public async Task Import_adds_changes_and_reports_bad_rows()
    {
        object[] rows =
        [
            new { workOrder = "IMP-1", assetName = "Fan", vendor = "Acme", date = "2026-01-05", cost = 10, status = "Completed" }, new { workOrder = "WO-2", cost = 77 },
            new { workOrder = "IMP-1", cost = 1 }, new { workOrder = "IMP-2", cost = 1 }
        ];
        var result = await _full.Post("maintenance-cost/import", new { rows }, 200);
        Assert.Equal((1m, 1m), (result.Amount("added"), result.Amount("updated")));
        Assert.Equal([3, 4], result.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("row").GetInt32()));
        Assert.Equal(77m, (await _full.Json("maintenance-cost/rows/WO-2")).Amount("cost"));
        Assert.Equal("AR2", (await _full.Json("maintenance-cost/rows/IMP-1")).GetProperty("assetRegistrationId").GetString()); // linked by its name
        var creator = await host.As("new|c1|create").Post("maintenance-cost/import", new { rows = new[] { new { workOrder = "WO-2", cost = 78 } } }, 200);
        Assert.Equal((0m, 1), (creator.Amount("updated"), creator.GetProperty("errors").GetArrayLength()));
        // A part that is listed already gets one more consumption.
        var part = await _full.Post("spare-parts-costs/import", new { rows = new[] { new { partNo = "P-1", partName = "Filter", unitCost = 50, qtyConsumed = 1 } } }, 200);
        Assert.Equal(1m, part.Amount("added"));
        await _full.Post("maintenance-cost/import", new { rows = Array.Empty<object>() }, 400);
    }

    [Fact]
    public async Task Two_people_adding_the_same_key_get_one_row()
    {
        var body = new { project = "Race", category = "HVAC", budget = 1 };
        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ => (int)(await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(_full, "budget-capex-planning/rows", body)).StatusCode));
        Assert.Equal(1, codes.Count(c => c == 201));
        Assert.Equal(5, codes.Count(c => c == 409));
    }

    [Fact]
    public async Task The_schedule_groups_and_exports_answer()
    {
        var schedule = await _full.Json("depreciation-method/schedule?assetId=AC-001&method=" + Uri.EscapeDataString("Sum of Years' Digits (SYD)"));
        Assert.Equal(10, schedule.GetProperty("years").GetArrayLength());
        Assert.Equal("AC-001", (await _full.Json("depreciation-method/schedule")).GetProperty("assetId").GetString());
        Assert.Equal(125_000m, (await _full.Json("acquisition-cost/groups?by=category")).GetProperty("totals").Amount("cost"));
        foreach (var (format, start) in new[] { ("CSV", "\uFEFF"), ("XLSX", "PK"), ("PDF", "%PDF") })
        {
            var bytes = await _full.GetByteArrayAsync($"acquisition-cost/export?format={format}");
            Assert.StartsWith(start, System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Without_a_token_the_real_pipeline_refuses()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Guarded.GetAsync("acquisition-cost")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Guarded.GetAsync("/health")).StatusCode);
    }
}

/// <summary>Settings, reports and schedules, on their own database because they change every figure.</summary>
public sealed class ReportEndpointTests(FinancialHost host) : IClassFixture<FinancialHost>
{
    private readonly HttpClient _full = host.As("sara|c1|full");

    [Fact]
    public async Task Settings_change_the_figures_of_their_client_only()
    {
        await _full.Put("settings", new { energyRates = new Dictionary<string, decimal> { ["Electricity"] = -1 } }, 400);
        var saved = await _full.Put("settings", new { energyRates = new Dictionary<string, decimal> { ["Electricity"] = 8 }, downtimeCostPerHour = new Dictionary<string, decimal> { ["Critical"] = 500 } });
        Assert.Equal(8m, saved.GetProperty("energyRates").Amount("Electricity"));
        Assert.Equal(4000m, (await _full.Json("energy-cost")).GetProperty("summary").Amount("totalCost"));
        Assert.Equal(500m, (await _full.Json("downtime-cost")).GetProperty("summary").Amount("totalCost"));
        Assert.Empty((await host.As("eve|c2|full").Json("settings")).GetProperty("energyRates").EnumerateObject());
    }

    [Fact]
    public async Task A_report_is_generated_kept_and_downloaded()
    {
        var run = await _full.Post("reports/runs", new { name = "Maintenance Cost Report", format = "xlsx" });
        Assert.Equal(("maintenance-cost", 2m, "Completed"), (run.GetProperty("slug").GetString(), run.Amount("recordCount"), run.GetProperty("status").GetString()));
        var id = run.GetProperty("id").GetString();
        Assert.Equal((byte)'P', (await _full.GetByteArrayAsync($"reports/runs/{id}/file"))[0]);
        await Http.Read(await host.As("eve|c2|full").GetAsync($"reports/runs/{id}/file"), 404);
        await Http.Read(await host.As("omar|c1|Sharjah").GetAsync($"reports/runs/{id}/file"), 404); // may show other sites
        Assert.Contains((await _full.Json("reports/runs")).EnumerateArray(), r => r.GetProperty("id").GetString() == id);
        await _full.Post("reports/runs", new { name = "Anything", slug = "nope" }, 400);
        foreach (var report in (await _full.Json("reports/available")).EnumerateArray()) await _full.Post("reports/runs", new { name = report.GetProperty("name").GetString() });
    }

    [Fact]
    public async Task A_report_can_show_just_the_rows_on_the_screen_or_their_totals()
    {
        var some = await _full.Post("reports/runs", new { name = "Two", slug = "acquisition-cost", format = "csv", keys = new[] { "AC-003", "AC-001", "gone" }, columns = new[] { "assetId", "cost" } });
        Assert.Equal(2m, some.Amount("recordCount"));
        var preview = await _full.Json($"reports/runs/{some.GetProperty("id").GetString()}/preview");
        Assert.Equal(["Asset ID", "Acquisition Cost"], preview.GetProperty("columns").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["AC-003", "5,000"], preview.GetProperty("rows")[0].EnumerateArray().Select(c => c.GetString()));

        var grouped = await _full.Post("reports/runs", new { name = "By vendor", slug = "acquisition-cost", format = "csv", groupBy = "category" });
        var text = System.Text.Encoding.UTF8.GetString(await _full.GetByteArrayAsync($"reports/runs/{grouped.GetProperty("id").GetString()}/file"));
        Assert.StartsWith("\uFEFFCategory,Records,Acquisition Cost", text, StringComparison.Ordinal);
        Assert.Contains("HVAC,3,125000", text);
        await _full.Post("reports/runs", new { name = "x", slug = "acquisition-cost", groupBy = "cost" }, 400);
        await Http.Read(await host.As("eve|c2|full").GetAsync($"reports/runs/{grouped.GetProperty("id").GetString()}/preview"), 404);
    }

    [Fact]
    public async Task A_due_schedule_is_sent_once_within_its_makers_scope()
    {
        var limited = host.As("omar|c1|Sharjah");
        var today = DateTime.UtcNow.Date;
        object Body(string recipients, string start) => new { name = "Weekly costs", slug = "maintenance-cost", format = "CSV", frequency = "Weekly", recipients = new[] { recipients }, start };
        await limited.Post("reports/schedules", Body("not an address", $"{today:yyyy-MM-dd}"), 400);
        await limited.Post("reports/schedules", Body("a@example.com", "2020-01-01"), 400);
        var schedule = await limited.Post("reports/schedules", Body("a@example.com, b@example.com", $"{today.AddDays(1):yyyy-MM-dd}"));
        var scopes = host.Services.GetRequiredService<IServiceScopeFactory>();
        var due = today.AddDays(1).AddHours(6);
        Assert.Equal(0, await ReportScheduleWorker.RunDueAsync(scopes, due.AddMinutes(-1), default));

        var runs = await Task.WhenAll(ReportScheduleWorker.RunDueAsync(scopes, due, default), ReportScheduleWorker.RunDueAsync(scopes, due, default));
        Assert.Equal(1, runs.Sum());
        var mail = Assert.Single(host.Mailer.Sent);
        Assert.Equal(["a@example.com", "b@example.com"], mail.To);
        var text = System.Text.Encoding.UTF8.GetString(mail.File.Content);
        Assert.Contains("WO-2", text);
        Assert.DoesNotContain("WO-1", text);

        host.Mailer.Broken = true;
        Assert.Equal(1, await ReportScheduleWorker.RunDueAsync(scopes, due.AddDays(7), default));
        var failed = Assert.Single((await limited.Json("reports/runs")).EnumerateArray(), r => r.GetProperty("status").GetString() == "Failed");
        Assert.Equal("mail server down", failed.GetProperty("error").GetString());

        await limited.Delete($"reports/schedules/{schedule.GetProperty("id").GetString()}");
        Assert.Equal(0, await ReportScheduleWorker.RunDueAsync(scopes, due.AddDays(30), default));
    }
}
