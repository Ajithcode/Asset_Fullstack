using System.Text.Json;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.IssueExceptionEngine;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using static A360.SharedPlatform.Tests.SlaEngine.SlaEngineHarness;

namespace A360.SharedPlatform.Tests.SlaEngine;

/// <summary>The SLA screens' rules without a database: target units and the record figures.</summary>
public sealed class SlaScreenRuleTests
{
    [Theory]
    [InlineData(15, "min", 15, "15 min")]
    [InlineData(4, "Hours", 240, "4 hrs")]
    [InlineData(1, "hr", 60, "1 hr")]
    [InlineData(1, "day", 1440, "1 day")]
    public void Targets_are_entered_in_units(int value, string unit, int minutes, string label)
    {
        var canonical = SlaTimeUnits.Of(unit)!;
        Assert.Equal(minutes, SlaTimeUnits.ToMinutes(value, canonical));
        Assert.Equal(label, SlaTimeUnits.Label(value, canonical));
        Assert.Equal(label, new SlaTargetDefinition { TargetMinutes = minutes }.Label);  // also shown from minutes alone
    }

    [Fact]
    public void Records_are_within_sla_at_risk_or_breached()
    {
        SlaTracker Clock(string priority, string service, params (string Outcome, string State, bool Excluded)[] timers) => new()
        {
            Status = SlaTrackerStatus.Running, IsOpen = true, StartedAt = T0, PriorityLevel = priority, BusinessService = service, SourceModule = "M",
            Timers = timers.Select(t => new SlaTimer { Outcome = t.Outcome, State = t.State, Excluded = t.Excluded, Status = SlaTimerStatus.Running }).ToList()
        };
        var within = Clock("Low", "Maintenance", (SlaOutcomes.Pending, SlaStates.OnTrack, false));
        var atRisk = Clock("High", "Incident Management", (SlaOutcomes.Pending, SlaStates.AtRisk, false));
        var breached = Clock("High", "Incident Management", (SlaOutcomes.Breached, SlaStates.Breached, false), (SlaOutcomes.Pending, SlaStates.AtRisk, false));
        var excused = Clock("Medium", "Incident Management", (SlaOutcomes.Breached, SlaStates.Breached, true));
        var cancelled = Clock("High", "Maintenance");
        cancelled.Status = SlaTrackerStatus.Cancelled;
        var all = new[] { within, atRisk, breached, excused, cancelled };

        Assert.Equal(SlaStatistics.AtRisk, SlaStatistics.StatusOf(atRisk));
        Assert.Equal(SlaStatistics.Breached, SlaStatistics.StatusOf(breached));    // a breach outranks a target at risk
        Assert.Equal(SlaStatistics.WithinSla, SlaStatistics.StatusOf(excused));    // excluded breaches don't count

        var total = SlaStatistics.Count("all", "All", all);
        Assert.Equal((4, 2, 1, 1, 75.0), (total.Total, total.WithinSla, total.AtRisk, total.Breached, total.CompliancePercent));
        Assert.Equal(["High", "Medium", "Low"], SlaStatistics.ByPriority(all).Select(p => p.Key));
        Assert.Equal("Incident Management", SlaStatistics.ByService(all)[0].Key);
        Assert.Equal([0, 0, 4, 0], SlaStatistics.Aging([within, atRisk, breached, excused], T0.AddMinutes(90)).Select(b => b.Count));  // > 4, 2–4, 1–2, ≤ 1 hrs
        Assert.Equal(-24.0, SlaStatistics.Change(7.6, 10));
    }
}

/// <summary>The SLA Definition, Monitoring, Breach Alerts and Reporting screens, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class SlaScreenTests(MongoFixture mongo)
{
    private static readonly IssueActor Admin = new("admin", true);
    private static readonly IssueActor Viewer = new("viewer", false, "View");
    private static readonly NullEventLogger Log = new();
    private static HttpContext Http => new DefaultHttpContext();

    private sealed record Screens(SlaEngineHarness Engine, SlaNumbers Numbers, PlatformUsers Users, SlaTimeSource Times, SlaReportRunRepository Runs, SlaReportBuilder Builder);

    private async Task<Screens> CreateAsync()
    {
        var engine = await SlaEngineHarness.CreateAsync(mongo);
        await engine.Database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
            new[] { ("admin", "Demo Admin"), ("tech", "Ravi Tech"), ("isha", "Isha Verma") }
                .Select(u => new BsonDocument { ["user_id"] = u.Item1, ["username"] = u.Item1, ["name"] = u.Item2, ["status"] = "Active" }));
        var users = new PlatformUsers(engine.Database);
        var runs = new SlaReportRunRepository(engine.Database);
        await runs.CreateIndexesAsync();
        return new Screens(engine, new SlaNumbers(new NumberingService(engine.Database, new MongoSequenceGenerator(engine.Database))), users,
            new SlaTimeSource(new CalendarService(engine.Calendars, new HolidayListRepository(engine.Database)), engine.Setups), runs,
            new SlaReportBuilder(engine.Trackers, engine.Breaches, users, engine.Settings));
    }

    private static SaveSlaDefinitionRequest Screen(
        string name = "INC – High Priority", string? service = "incident management", string? priority = "high", SlaTargetInput? response = null,
        SlaTargetInput? resolution = null, List<string>? applicableTo = null, string status = "Draft") =>
        new(null, name, "Incidents of high priority", status, null, null, null, null, null, null, null, service, priority, applicableTo ?? ["incident"],
            response ?? new SlaTargetInput(15, "min"), resolution ?? new SlaTargetInput(4, "hrs"));

    private Task<IResult> CreateDefinitionAsync(Screens s, SaveSlaDefinitionRequest request, IssueActor? actor = null) =>
        SlaDefinitionEndpoints.CreateAsync(request, Http, s.Engine.Definitions, s.Engine.Calendars, s.Numbers, s.Engine.Settings, actor ?? Admin, actor ?? Admin, Log, default);

    private Task<IResult> BulkAsync(Screens s, string action, params string[] ids) =>
        SlaDefinitionEndpoints.BulkAsync(new SlaDefinitionBulkRequest([.. ids], action), Http, s.Engine.Definitions, s.Engine.Trackers, Admin, Admin, Log, default);

    /// <summary>An incident of the Issue &amp; Exception engine starting its clock, as client c1.</summary>
    private static Task<SlaStartResult> IncidentAsync(Screens s, string id, string priority, string owner = "tech") =>
        s.Engine.Service.StartAsync(new StartSlaCommand("Issue & Exception", "Incident", id, $"INC-{id}", "UPS switched to bypass", "AST-0011", null,
            new Dictionary<string, string> { ["priority"] = priority }, [owner], null, null, null), Module, "c1", null, default);

    [Fact]
    public async Task An_sla_is_defined_from_the_screen_and_only_times_records_once_active_and_of_its_priority()
    {
        var s = await CreateAsync();

        var created = Json(await CreateDefinitionAsync(s, Screen()), 201);
        Assert.Equal("Incident Management", created.GetProperty("businessService").GetString());
        Assert.Equal("High", created.GetProperty("priorityLevel").GetString());
        Assert.Equal("15 min", created.GetProperty("responseTarget").GetString());
        Assert.Equal("4 hrs", created.GetProperty("resolutionTarget").GetString());
        Assert.Equal("Incident", created.GetProperty("recordType").GetString());
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        var id = created.GetProperty("id").GetString()!;
        var definition = (await s.Engine.Definitions.GetByIdAsync(id))!;
        Assert.Equal([15, 240], definition.Targets.Select(t => t.TargetMinutes));
        Assert.Null(definition.SourceModule);                                       // any module's incidents

        var missing = Json(await CreateDefinitionAsync(s, new SaveSlaDefinitionRequest(null, "x", null, null, null, null, null, null, null, null, null,
            null, null, ["Incident"], new SlaTargetInput(0, "weeks"))), 400).GetProperty("errors");
        Assert.True(missing.TryGetProperty("BusinessService", out _));
        Assert.True(missing.TryGetProperty("PriorityLevel", out _));
        Assert.True(missing.TryGetProperty("ResponseTarget", out _));
        Assert.True(missing.TryGetProperty("ResolutionTarget", out _));
        Assert.Equal(403, Status(await CreateDefinitionAsync(s, Screen(), Viewer)));

        Assert.False((await IncidentAsync(s, "1", "High")).Tracked);                // Draft: not used yet
        var activated = Json(await BulkAsync(s, "Activate", id, "000000000000000000000000"));
        Assert.Equal(1, activated.GetProperty("done").GetArrayLength());
        Assert.Equal("Not found", activated.GetProperty("skipped")[0].GetProperty("reason").GetString());

        var high = await IncidentAsync(s, "1", "high");
        Assert.True(high.Tracked);
        Assert.Equal(("Incident Management", "High"), (high.Tracker!.BusinessService, high.Tracker.PriorityLevel));
        Assert.Equal(T0.AddMinutes(15), high.Tracker.Timers[0].DueAt);
        Assert.False((await IncidentAsync(s, "2", "Medium")).Tracked);              // another priority: not this SLA

        var cards = Json(await SlaDefinitionEndpoints.SummaryAsync(Http, s.Engine.Definitions, Admin, Admin, default));
        Assert.Equal((1, 1, 0), (cards.GetProperty("total").GetInt32(), cards.GetProperty("active").GetInt32(), cards.GetProperty("draft").GetInt32()));

        var deleted = Json(await BulkAsync(s, "Delete", id));
        Assert.StartsWith("Still times 1 open", deleted.GetProperty("skipped")[0].GetProperty("reason").GetString());
        Assert.Equal(1, Json(await BulkAsync(s, "Expire", id)).GetProperty("done").GetArrayLength());
        Assert.False((await IncidentAsync(s, "3", "High")).Tracked);                // expired: new records aren't timed

        var list = Json(await SlaDefinitionEndpoints.SearchAsync(null, null, "Expired", "incident", "Incident Management", "High", Http, s.Engine.Definitions,
            Admin, Admin, default));
        Assert.Equal(1, list.GetArrayLength());
    }

    [Fact]
    public async Task A_breach_shows_on_the_board_and_is_worked_from_its_details_panel()
    {
        var s = await CreateAsync();
        Json(await CreateDefinitionAsync(s, Screen(status: "Active")), 201);
        var incident = (await IncidentAsync(s, "100478", "High")).Tracker!;
        await s.Engine.ScanAtAsync(T0.AddMinutes(20));                             // response (15 min) is late

        var breach = Assert.Single(await s.Engine.AlertsAsync(incident.Id));
        Assert.Equal(("Incident Management", "High", "tech"), (breach.BusinessService, breach.PriorityLevel, breach.AssignedTo));
        var row = SlaBreachSummary.From(breach, T0.AddMinutes(20));
        Assert.Equal("Open", row.BoardStatus);
        Assert.Equal("SLA breached – Incident not responded to", row.Summary);
        Assert.Equal("Response within 15 min", row.SlaTarget);
        Assert.Equal("+5 min", row.BreachBy);

        var board = Json(await SlaDefinitionBoardAsync(s, "Open"));
        Assert.Equal(1, board.GetProperty("total").GetInt32());
        Assert.Equal("Ravi Tech", board.GetProperty("items")[0].GetProperty("assignedToName").GetString());
        Assert.Equal(0, Json(await SlaDefinitionBoardAsync(s, "In Progress")).GetProperty("total").GetInt32());

        var admin = Person("admin");
        var working = await s.Engine.BreachService.UpdateAsync(breach.Id, new SlaBreachUpdate("In Progress", "Compressor stopped unexpectedly.", "isha", "Isha Verma", null),
            admin, true, "c1", default);
        Assert.Equal((SlaBreachStatus.InProgress, "isha", "admin"), (working.Status, working.AssignedTo, working.AcknowledgedBy));
        Assert.Contains("user:isha", working.RecipientKeys);                       // the new assignee may now act on it
        Assert.Equal(1, Json(await SlaDefinitionBoardAsync(s, "In Progress")).GetProperty("total").GetInt32());

        var isha = Person("isha");
        await Assert.ThrowsAsync<PlatformException>(() => s.Engine.BreachService.UpdateAsync(breach.Id, new SlaBreachUpdate("Resolved", null, null, null, null), isha, false, "c1", default));
        var resolved = await s.Engine.BreachService.UpdateAsync(breach.Id, new SlaBreachUpdate("Resolved", null, null, null, "Restarted the UPS"), isha, false, "c1", default);
        Assert.Equal(SlaBreachStatus.Resolved, resolved.Status);
        var reopen = await Assert.ThrowsAsync<PlatformException>(() =>
            s.Engine.BreachService.UpdateAsync(breach.Id, new SlaBreachUpdate("Open", null, null, null, null), admin, true, "c1", default));
        Assert.Equal(409, reopen.StatusCode);
        await Assert.ThrowsAsync<PlatformException>(() =>
            s.Engine.BreachService.UpdateAsync(breach.Id, new SlaBreachUpdate("In Progress", null, null, null, null), Person("stranger"), false, "c1", default));

        var detail = Json(await SlaBreachEndpoints.GetAsync(breach.Id, Http, s.Engine.Breaches, s.Engine.Trackers, s.Times, s.Users, Admin, Admin, default));
        Assert.Equal("Compressor stopped unexpectedly.", detail.GetProperty("details").GetProperty("description").GetString());
        Assert.Contains(detail.GetProperty("timeline").EnumerateArray(), e => e.GetProperty("action").GetString() == "Assigned");
        Assert.Equal("INC-100478", detail.GetProperty("relatedRecords").GetProperty("record").GetProperty("reference").GetString());
    }

    [Fact]
    public async Task Charts_and_reports_count_records_and_reports_are_kept_for_download()
    {
        var s = await CreateAsync();
        Json(await CreateDefinitionAsync(s, Screen(status: "Active")), 201);
        Json(await CreateDefinitionAsync(s, Screen("INC – Low Priority", priority: "Low", response: new SlaTargetInput(1, "hrs"), resolution: new SlaTargetInput(1, "day"),
            status: "Active")), 201);
        var late = (await IncidentAsync(s, "1", "High")).Tracker!;
        await IncidentAsync(s, "2", "Low");
        await IncidentAsync(s, "3", "Low");
        await s.Engine.ScanAtAsync(T0.AddMinutes(30));                             // the High one is late; the Low ones are fine
        await s.Engine.ActAsync(late, SlaTrackerActions.Completed);

        var day = T0.Date;
        var overview = Json(await SlaMonitoringEndpoints.OverviewAsync(day, day, null, null, null, Http, s.Engine.Trackers, s.Engine.Settings, Admin, Admin, default));
        var status = overview.GetProperty("status");
        Assert.Equal((3, 2, 1), (status.GetProperty("total").GetInt32(), status.GetProperty("withinSla").GetInt32(), status.GetProperty("breached").GetInt32()));
        Assert.Equal(["High", "Low"], overview.GetProperty("byPriority").EnumerateArray().Select(p => p.GetProperty("key").GetString()));
        Assert.Equal(2, overview.GetProperty("openRecords").GetInt32());

        var cards = Json(await SlaBreachEndpoints.SummaryAsync(day, day, null, null, Http, s.Engine.Trackers, s.Engine.Breaches, s.Engine.Settings, Admin, Admin, default));
        Assert.Equal(1, cards.GetProperty("totalBreaches").GetInt32());
        Assert.Equal(33.3, cards.GetProperty("breachRatePercent").GetDouble());
        Assert.Equal(0.5, cards.GetProperty("averageResolutionHoursBreached").GetDouble());

        foreach (var kind in SlaStandardReports.All.Append(SlaStandardReports.CustomKind))
        {
            var table = await s.Builder.BuildAsync(kind, new SlaPeriod(day, day.AddDays(1)), "c1", null, null, null, T0.AddHours(1), default);
            Assert.NotEmpty(table.Rows);
            Assert.All(table.Rows, r => Assert.Equal(table.Headers.Count, r.Count));
            Assert.NotEmpty(SlaReportBuilder.Excel(table));
        }

        var generated = await SlaReportEndpoints.GenerateAsync(new GenerateSlaReportRequest("Priority-wise SLA Report", day, day, "Excel", null, null, null, null),
            Http, s.Builder, s.Runs, s.Users, Admin, Admin, Log, default);
        var run = Json(generated, 201);
        Assert.Equal("Excel", run.GetProperty("format").GetString());
        Assert.EndsWith(".xlsx", run.GetProperty("fileName").GetString());
        Assert.Equal("Demo Admin", run.GetProperty("generatedBy").GetString());
        Assert.Equal(400, Status(await SlaReportEndpoints.GenerateAsync(new GenerateSlaReportRequest("custom", day, day, "PDF", null, null, "colour", null),
            Http, s.Builder, s.Runs, s.Users, Admin, Admin, Log, default)));

        var recent = Json(await SlaReportEndpoints.RunsAsync(null, null, Http, s.Runs, Admin, Admin, default));
        Assert.Equal(1, recent.GetProperty("total").GetInt32());
        var file = await SlaReportEndpoints.DownloadAsync(run.GetProperty("id").GetString()!, Http, s.Runs, Admin, Admin, default);
        Assert.Equal(200, Status(file));
        Assert.IsAssignableFrom<IFileHttpResult>(file);
        Assert.Equal(403, Status(await SlaReportEndpoints.DeleteRunAsync(run.GetProperty("id").GetString()!, Http, s.Runs, Viewer, Viewer, Log, default)));
    }

    private Task<IResult> SlaDefinitionBoardAsync(Screens s, string status) =>
        SlaBreachEndpoints.BoardAsync(null, null, status, null, null, null, null, null, null, Http, s.Engine.Breaches, s.Users, Admin, Admin, default);

    private static int Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;

    private static JsonElement Json(IResult result, int status = 200)
    {
        var value = (result as IValueHttpResult)?.Value;
        Assert.True(Status(result) == status, $"Expected {status}, got {Status(result)}: {JsonSerializer.Serialize(value)}");
        return JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
