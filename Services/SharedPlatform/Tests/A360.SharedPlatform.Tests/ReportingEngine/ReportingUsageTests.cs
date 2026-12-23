using System.Net;
using System.Text;
using A360.Repository.Outbox;
using A360.Security;
using A360.SharedPlatform.Api.Common;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.ReportingEngine;

/// <summary>What the screens needed added: settings, API usage and limits, data feeds, run counts, dashboard access and drill-down, sending to a list.</summary>
public sealed partial class ReportingScreensTests
{
    [Fact]
    public async Task Settings_are_the_clients_own_and_apply_to_exports()
    {
        var h = await HarnessAsync();
        var before = await h.Settings.GetAsync("c1", default);
        Assert.Equal((false, 1000, false), (before.Saved, before.RateLimitPerHour, before.Watermark));
        Assert.Equal(403, await StatusOf(() => h.Settings.SaveAsync(new SaveReportingSettingsRequest(Watermark: true), Ian, default)));
        Assert.Equal(400, await StatusOf(() => h.Settings.SaveAsync(new SaveReportingSettingsRequest(IpAllowlist: ["10.0.0.0/99"]), Ada, default)));
        Assert.Equal(400, await StatusOf(() => h.Settings.SaveAsync(new SaveReportingSettingsRequest(RefreshSeconds: 5), Ada, default)));

        await h.Settings.SaveAsync(new SaveReportingSettingsRequest(DefaultFormat: "PDF", RetentionDays: 90, Watermark: true), Ada, default);
        await h.Settings.SaveAsync(new SaveReportingSettingsRequest(RateLimitPerHour: 50), Ada, default);   // the rest stays
        var saved = await h.Settings.GetAsync("c1", default);
        Assert.Equal((ExportFormats.Pdf, 90, 50, true), (saved.DefaultFormat, saved.RetentionDays, saved.RateLimitPerHour, saved.Watermark));
        Assert.False((await h.Settings.GetAsync("c2", default)).Saved);

        var (export, file) = await h.Exports.ExportAsync(new ExportRequest("STD-018"), Ada, new ExportContext(), default);
        Assert.Equal(ExportFormats.Pdf, export.Format);
        Assert.InRange((export.FileExpiresAt!.Value - DateTime.UtcNow).TotalDays, 89.9, 90.1);
        var pages = Encoding.Latin1.GetString(file.Content);
        Assert.Contains("(CONFIDENTIAL) Tj", pages);
        await h.Settings.SaveAsync(new SaveReportingSettingsRequest(Watermark: false), Ada, default);
        Assert.DoesNotContain("CONFIDENTIAL", Encoding.Latin1.GetString((await h.Exports.ExportAsync(new ExportRequest("STD-018"), Ada, new ExportContext(), default)).File.Content));
    }

    [Fact]
    public async Task Api_calls_are_limited_by_address_and_by_the_hour_and_logged()
    {
        var h = await HarnessAsync();
        var (key, _) = await h.ApiKeys.CreateAsync(new CreateApiKeyRequest("BI", "Reports: Read", null, "30 days", null), Ada, default);
        var home = IPAddress.Parse("52.18.4.10");
        await h.Settings.SaveAsync(new SaveReportingSettingsRequest(RateLimitPerHour: 2, IpAllowlist: ["52.18.4.0/24"]), Ada, default);

        Assert.Equal(403, await StatusOf(() => h.Usage.CheckAsync(key, IPAddress.Parse("8.8.8.8"), new DefaultHttpContext(), default)));
        Assert.Equal(403, await StatusOf(() => h.Usage.CheckAsync(key, null, new DefaultHttpContext(), default)));
        await h.Usage.CheckAsync(key, home, new DefaultHttpContext(), default);
        await h.Usage.CheckAsync(key, home, new DefaultHttpContext(), default);
        var context = new DefaultHttpContext();
        Assert.Equal(429, await StatusOf(() => h.Usage.CheckAsync(key, home, context, default)));
        Assert.InRange(int.Parse(context.Response.Headers.RetryAfter!), 1, 3600);

        context.Request.Method = "GET";
        context.Request.Path = "/api/reporting-engine/external/v1/reports";
        await h.Usage.LogAsync(key, context, home, 200, 40, null);
        await h.Usage.LogAsync(key, context, home, 429, 2, "Too many");
        await h.Usage.LogAsync(key, context, home, 500, 60, "The call failed");
        var (all, total) = await h.Usage.SearchAsync(null, null, null, 0, 20, Ada, default);
        Assert.Equal((3, 3L), (all.Count, total));
        Assert.Equal(2, (await h.Usage.SearchAsync("error", null, null, 0, 20, Ada, default)).Total);
        Assert.Equal(1, (await h.Usage.SearchAsync("ok", null, null, 0, 20, Ada, default)).Total);
        Assert.Equal(0, (await h.Usage.SearchAsync(null, null, null, 0, 20, Ada with { ClientId = "c2" }, default)).Total);

        await h.Exports.ExportAsync(new ExportRequest("STD-018", "CSV"), Ada, new ExportContext(), default);
        var cards = (await h.Usage.SummaryAsync(Ada, default)).ToBsonDocumentOfJson();
        Assert.Equal((1, 3, 1, 34), (cards["ExportsThisMonth"].ToInt32(), cards["ApiCallsThisMonth"].ToInt32(), cards["ActiveKeys"].ToInt32(), cards["AverageResponseMs"].ToInt32()));
        Assert.Equal(66.67, cards["AnsweredPercent"].ToDouble());
    }

    [Fact]
    public async Task Data_feeds_post_a_reports_rows_with_the_owners_permissions()
    {
        var h = await HarnessAsync();
        var request = new SaveFeedRequest("Assets to BI", "STD-018", "CSV", "https://bi.example.com/hook", "t0ken", "Hourly");
        Assert.Equal(403, await StatusOf(() => h.Feeds.SaveAsync(null, request, Ian, default)));
        foreach (var bad in new[] { "ftp://x.example.com", "http://bi.example.com/hook", "https://10.0.0.5/hook", "https://a:b@bi.example.com", "nonsense" })
        {
            Assert.Equal(400, await StatusOf(() => h.Feeds.SaveAsync(null, request with { Url = bad }, Ada, default)));
        }

        Assert.Equal(400, await StatusOf(() => h.Feeds.SaveAsync(null, request with { Format = "PDF" }, Ada, default)));
        var feed = await h.Feeds.SaveAsync(null, request, Ada, default);
        Assert.Equal(("FED-001", ExportFormats.Csv, 0), (feed.Code, feed.Format, feed.NextRunAt!.Value.Minute));
        Assert.DoesNotContain("t0ken", feed.TokenProtected);
        Assert.Equal(409, await StatusOf(() => h.Feeds.SaveAsync(null, request, Ada, default)));
        Assert.Equal(400, await StatusOf(() => h.Feeds.SaveAsync(feed.Id, new SaveFeedRequest(Url: "https://other.example.com/hook"), Ada, default)));   // the token isn't sent elsewhere

        var sent = await h.Feeds.SendNowAsync(feed.Id, Ada, default);
        Assert.Equal(("Sent", 1L), (sent.LastStatus, sent.RunCount));
        Assert.True(sent.LastRows > 0);
        var seen = Assert.Single(h.Fake.Requests);
        Assert.Equal(("POST", "Bearer t0ken", "FED-001"), (seen.Method, seen.Headers["Authorization"], seen.Headers["X-A360-Feed"]));
        Assert.Contains("A-1", seen.Body);

        h.Fake.Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway);
        await h.Database.GetCollection<ReportDataFeed>(ReportDataFeedRepository.CollectionName).UpdateOneAsync(x => x.Id == feed.Id,
            Builders<ReportDataFeed>.Update.Set(x => x.NextRunAt, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal(1, await h.Feeds.RunDueAsync(default));
        Assert.Equal(0, await h.Feeds.RunDueAsync(default));
        var failed = (await h.FeedRows.GetAsync(feed.Id, "c1"))!;
        Assert.Equal("Failed", failed.LastStatus);
        Assert.Contains("502", failed.LastError);
        Assert.True(failed.NextRunAt > DateTime.UtcNow);
        Assert.Equal(1, await h.Database.GetCollection<BsonDocument>(MongoOutbox.CollectionName).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));

        var paused = await h.Feeds.SetStatusAsync(feed.Id, ReportScheduleStatus.Paused, Ada, default);
        Assert.Null(paused.NextRunAt);
        Assert.Equal(403, await StatusOf(() => h.Feeds.DeleteAsync(feed.Id, Ian, default)));
        await h.Feeds.DeleteAsync(feed.Id, Ada, default);
        Assert.Empty(await h.Feeds.SearchAsync(Ada, default));
    }

    [Fact]
    public async Task Runs_are_counted_and_calendar_words_follow_the_date()
    {
        var h = await HarnessAsync();
        await h.Reports.RunAsync("STD-018", null, new RunOptions(), Ada, default);
        await h.Reports.RunAsync("STD-018", null, new RunOptions(Skip: 1), Ada, default);   // a further page
        await h.Exports.ExportAsync(new ExportRequest("STD-018", "CSV"), Ada, new ExportContext(), default);
        var found = (await h.Reports.SearchAsync(null, null, null, "STD-018", Ada, default)).ToList();
        var row = Assert.Single(await h.Reports.RowsAsync(found, Ada, default));
        Assert.Equal(2, row.ToBsonDocumentOfJson()["Runs"].ToInt32());

        SaveReportCommand Created(string from, string to) => new(Name: "Work", Source: "work-orders", Measures: [new ReportMeasure { Function = ReportFunctions.Count }],
            Filters: [new ReportFilter { Field = "createdAt", Operator = ReportOperators.Between, Value = from, ValueTo = to }]);
        var year = await h.Reports.PreviewAsync(Created("yearStart", "today"), null, false, Ada, default);
        Assert.Single(year.Rows);
        var quarter = await h.Reports.PreviewAsync(Created("lastQuarterStart", "lastQuarterEnd"), null, false, Ada, default);
        Assert.True(quarter.Rows.Count <= 1);
        Assert.Equal(400, await StatusOf(() => h.Reports.PreviewAsync(Created("someday", "today"), null, false, Ada, default)));
    }

    [Fact]
    public async Task Dashboard_access_is_given_by_role_and_bars_open_their_records()
    {
        var h = await HarnessAsync();
        var board = await h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "Plant", Arrange: true,
            Widgets: [new DashboardWidget { LibraryCode = "STD-WGT-002" }, new DashboardWidget { LibraryCode = "STD-WGT-001" }]), Ada, default);
        Assert.Equal(["STD-WGT-002", "STD-WGT-001"], board.Widgets.Select(w => w.LibraryCode));   // in the order given
        PlatformCaller Editor(string role) => Ian with { Actor = Ian.Actor with { Roles = [role] } };
        Assert.Equal(404, await StatusOf(() => h.Dashboards.GetAsync(board.Id, Editor("Technician"), default)));

        var shared = await h.Dashboards.SetAccessAsync(board.Id, new SaveDashboardAccessRequest([new("Technician", "Edit"), new("Planner", "View"), new("Auditor", "None")]), Ada, default);
        Assert.Equal(ReportVisibility.Team, shared.Visibility);
        Assert.Equal([("Technician", "Edit"), ("Planner", "View"), ("Auditor", "None")], DashboardService.Access(shared, ["Technician", "Planner", "Auditor"]).Select(r => (r.Role, r.Permission)));
        Assert.True(DashboardService.CanEdit(shared, Editor("Technician")));
        Assert.False(DashboardService.CanEdit(shared, Editor("Planner")));
        Assert.Equal(404, await StatusOf(() => h.Dashboards.GetAsync(board.Id, Editor("Auditor"), default)));
        Assert.Equal("Renamed", (await h.Dashboards.UpdateAsync(board.Id, new SaveDashboardCommand(Name: "Renamed"), Editor("Technician"), default)).Name);
        Assert.Equal(403, await StatusOf(() => h.Dashboards.UpdateAsync(board.Id, new SaveDashboardCommand(Visibility: "Private"), Editor("Technician"), default)));
        Assert.Equal(403, await StatusOf(() => h.Dashboards.SetAccessAsync(board.Id, new SaveDashboardAccessRequest([new("Planner", "None")]), Editor("Technician"), default)));
        Assert.Equal(409, await StatusOf(() => h.Dashboards.SetAccessAsync("STD-DSH-003", new SaveDashboardAccessRequest([new("Planner", "None")]), Ada, default)));
        Assert.Equal(ReportVisibility.Private, (await h.Dashboards.SetAccessAsync(board.Id, new SaveDashboardAccessRequest([new("Planner", "None")]), Ada, default)).Visibility);

        var open = await h.Dashboards.GetAsync("STD-DSH-003", Ada, default);
        var orders = open.Widgets.Single(w => w.ReportCode == "STD-024" || w.LibraryCode == "STD-WGT-002");
        var records = await h.Dashboards.DrillAsync(open.Id, orders.Key, "Open", new Dictionary<string, string?>(), Ada, default);
        Assert.Equal(2, records.Total);
        Assert.InRange(records.Columns.Count, 1, 6);
        Assert.Equal(0, (await h.Dashboards.DrillAsync(open.Id, orders.Key, null, new Dictionary<string, string?>(), Ada, default)).Total);
        Assert.Null((await h.Dashboards.LibraryDataAsync("STD-WGT-001", Ada, default)).Error);
    }

    [Fact]
    public async Task Dashboard_figures_are_reused_only_when_set_and_only_for_the_same_person()
    {
        var h = await HarnessAsync();
        var none = new Dictionary<string, string?>();
        var first = await h.Dashboards.DataAsync("STD-DSH-003", none, null, Ada, default, fresh: false);
        Assert.NotSame(first, await h.Dashboards.DataAsync("STD-DSH-003", none, null, Ada, default, fresh: false));
        await h.Settings.SaveAsync(new SaveReportingSettingsRequest(CacheSeconds: 60), Ada, default);
        var kept = await h.Dashboards.DataAsync("STD-DSH-003", none, null, Ada, default, fresh: false);
        Assert.Same(kept, await h.Dashboards.DataAsync("STD-DSH-003", none, null, Ada, default, fresh: false));
        Assert.NotSame(kept, await h.Dashboards.DataAsync("STD-DSH-003", none, null, Ada, default));
        Assert.NotSame(kept, await h.Dashboards.DataAsync("STD-DSH-003", none, null, Person("Ada", true, "Assets"), default, fresh: false));
    }

    [Fact]
    public async Task Send_now_on_a_list_runs_its_active_schedules_for_it_alone()
    {
        var h = await HarnessAsync();
        var list = await h.Schedules.SaveListAsync(null, new SaveDistributionListCommand("Heads", null, [new RecipientInput("User", "u-ada", null)]), Ada, default);
        Assert.Equal(409, await StatusOf(() => h.Schedules.SendToListAsync(list.Id, Ada, default)));
        var schedule = await h.Schedules.CreateAsync(new SaveScheduleCommand(Name: "Weekly", Report: "STD-018", Frequency: "Weekly", TimeOfDay: "08:00", DaysOfWeek: ["Monday"], Format: "CSV",
            Recipients: [new RecipientInput("List", list.Code, null), new RecipientInput("User", "u-ada", null)]), Ada, default);
        Assert.Equal(1, (await h.Schedules.ReportsOfListsAsync(Ada, default))[list.Code]);
        var (after, deliveries) = await h.Schedules.SendToListAsync(list.Id, Ada, default);
        Assert.Equal("Sent", Assert.Single(deliveries).Outcome);
        Assert.NotNull(after.LastSentAt);
        Assert.Equal(2, (await h.Schedules.GetAsync(schedule.Id, Ada, default)).Recipients.Count);   // the schedule itself is unchanged
        Assert.Equal(403, await StatusOf(() => h.Schedules.SendToListAsync(list.Id, Ian, default)));
    }
}

internal static class JsonViews
{
    /// <summary>An endpoint's anonymous answer, readable by name.</summary>
    public static BsonDocument ToBsonDocumentOfJson(this object value) => BsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(value));
}
