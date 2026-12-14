using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Reports;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Exceptions;
using A360.MovementCustody.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Reports;

[Collection(MongoCollection.Name)]
public sealed class MovementCustodyReportTests(MongoFixture mongo)
{
    private sealed record World(
        IMongoDatabase Database, MovementCustodyReportService Service, MovementCustodyReportRepository Reports, string SiteId, string OtherSiteId);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var now = DateTime.UtcNow;
        var site = ObjectId.GenerateNewId();
        var other = ObjectId.GenerateNewId();
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertManyAsync(
        [
            new BsonDocument { { "_id", site }, { "site_name", "Riverside Plant" }, { "code", "RSP" } },
            new BsonDocument { { "_id", other }, { "site_name", "Tech Park Office" }, { "code", "TPO" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertOneAsync(
            new BsonDocument { { "user_id", "USR-1" }, { "name", "Neha Kulkarni" }, { "username", "neha" }, { "email", "neha@example.test" }, { "status", "Active" } });

        var forklift = await Seed.AssetAsync(database, "AST-0012", "Electric Forklift 2 Ton", siteId: site.ToString(), category: "Vehicles");
        var drill = await Seed.AssetAsync(database, "AST-0044", "Drill", siteId: site.ToString());
        var laptop = await Seed.AssetAsync(database, "AST-0049", "Business Laptop", siteId: other.ToString(), category: "IT");
        await Seed.AssetAsync(database, "AST-0050", "Spare Laptop", siteId: other.ToString(), category: "IT");

        var checkOuts = new AssetCheckOutRepository(database);
        Custodian Person(string id, string name) => new() { CustodianType = "Employee", CustodianId = id, CustodianName = name };
        // Forklift: 2 days of the last 10 in use; drill: out now and overdue; laptop: out to someone else.
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-1", AssetId = forklift, AssetCode = "AST-0012", CheckedOutTo = Person("USR-1", "Neha Kulkarni"), Purpose = "Loading",
            CheckedOutAt = now.AddDays(-6), ExpectedReturnAt = now.AddDays(-4), CheckedInAt = now.AddDays(-4), ConditionIn = "Good", Status = CheckOutStatus.CheckedIn
        });
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-2", AssetId = drill, AssetCode = "AST-0044", CheckedOutTo = Person("USR-1", "Neha Kulkarni"), Purpose = "Fit-out",
            CheckedOutAt = now.AddDays(-3), ExpectedReturnAt = now.AddDays(-1), Status = CheckOutStatus.CheckedOut
        });
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-3", AssetId = laptop, AssetCode = "AST-0049", CheckedOutTo = Person("USR-9", "Vikram Joshi"), Purpose = "Travel",
            CheckedOutAt = now.AddDays(-2), ExpectedReturnAt = now.AddDays(5), Status = CheckOutStatus.CheckedOut
        });
        await new AssetMovementRepository(database).CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-2026-0001", MovementType = "Transfer", Status = AssetMovementStatus.Received, RequestedAt = now.AddDays(-8),
            ReceivedAt = now.AddDays(-7), ReceivedBy = "store",
            Assets = [new MovementAsset { AssetId = forklift, AssetTag = "AST-0012" }],
            FromLocation = new MovementLocation { LocationPath = "Central Warehouse › Store" },
            ToLocation = new MovementLocation { LocationPath = "Riverside Plant › Zone C" }
        });

        var catalog = new MongoAssetCatalog(database);
        var places = new MongoVerificationSourceReader(database);
        var reports = new MovementCustodyReportRepository(database);
        await reports.CreateIndexesAsync();
        var builder = new ReportDataBuilder(new RegisteredAssetReader(database), catalog, new AssetCurrentLocationRepository(database),
            new AssetMovementRepository(database), checkOuts, new AssetReservationRepository(database), new CustodyRecordRepository(database),
            new OwnershipAssignmentRepository(database), new TemporaryTransferRepository(database), new MovementCustodyExceptionRepository(database),
            new CustodyComplianceRepository(database), new FakeMaintenance(), places);
        var service = new MovementCustodyReportService(reports, builder, new RegisteredAssetReader(database), new CustodyRecordRepository(database),
            checkOuts, places, new MovementCustodyReportSettings(), new FakeCurrentUser(), new RecordingEventLogger());
        return new World(database, service, reports, site.ToString(), other.ToString());
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        (result as ProblemHttpResult)?.ProblemDetails is HttpValidationProblemDetails details ? details.Errors : new Dictionary<string, string[]>();

    private static async Task<ReportPreviewResponse> PreviewAsync(World world, string code, ReportRunRequest? request = null) =>
        ValueOf<ReportPreviewResponse>(await world.Service.PreviewAsync(code, request ?? new ReportRunRequest(), null, default));

    [Fact]
    public async Task Catalogue_lists_17_reports_with_their_schedules()
    {
        var world = await SetUpAsync();

        var catalogue = ValueOf<ReportCatalogueResponse>(await world.Service.CatalogueAsync(null, null, null, default));

        Assert.Equal((17, 15, 2, 0, 4), (catalogue.ReportsInCatalogue, catalogue.Scheduled, catalogue.OnDemand, catalogue.GeneratedToday, catalogue.Categories));
        Assert.Equal(new Dictionary<string, int> { ["Location & Tracking"] = 4, ["Movement & Security"] = 3, ["Assignment & Custody"] = 5, ["Usage & Availability"] = 5 }, catalogue.ByCategory);
        var location = catalogue.Reports.Single(report => report.Code == "RPT-MC-01");
        Assert.Equal(("Current Asset Location", "Daily · 07:00"), (location.Name, location.Schedule.Label));
        Assert.Equal(["Assets", "Location Service", "Tracking & IoT"], location.DataSources);
        Assert.Equal("Weekly · Fri 17:00", catalogue.Reports.Single(report => report.Name == "Gate Pass").Schedule.Label);
        Assert.Equal("Monthly · 1st 07:00", catalogue.Reports.Single(report => report.Name == "Assignment Register").Schedule.Label);
        Assert.Equal(["PDF", "Excel"], catalogue.Reports.Single(report => report.Name == "Unauthorized Movement").Formats);
        Assert.NotNull(location.Schedule.NextRunAt);

        Assert.Equal(3, ValueOf<ReportCatalogueResponse>(await world.Service.CatalogueAsync("movement", null, null, default)).Reports.Count(report => report.Category == "Movement & Security"));
        Assert.Equal(5, ValueOf<ReportCatalogueResponse>(await world.Service.CatalogueAsync(null, "usage & availability", null, default)).Reports.Count);
        Assert.Equal(404, StatusOf(await world.Service.GetAsync("RPT-XX", null, default)));
        var detail = ValueOf<ReportDetailResponse>(await world.Service.GetAsync("rpt-mc-13", null, default));
        Assert.Contains(detail.Columns, column => column.Label == "Checked Out To");
        Assert.Equal(["From", "To", "Site", "Asset Category", "Custodian"], detail.Filters);

        var options = ValueOf<ReportOptionsResponse>(await world.Service.OptionsAsync(null, default));
        Assert.Equal(["Riverside Plant", "Tech Park Office"], options.Sites.Select(site => site.Name).Order());
        Assert.Equal(["IT", "Tools", "Vehicles"], options.AssetCategories);
        Assert.Equal(["Neha Kulkarni", "Vikram Joshi"], options.Custodians.Select(item => item.Name));
    }

    [Fact]
    public async Task Preview_reads_the_source_modules_and_applies_the_filters()
    {
        var world = await SetUpAsync();

        var register = await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(DateTime.UtcNow.AddDays(-10), DateTime.UtcNow));
        Assert.Equal(3, register.TotalRows);
        var drill = register.Rows.Single(row => row["transaction"] == "CO-2");
        Assert.Equal(("AST-0044", "Drill", "Tools", "Riverside Plant", "Overdue"), (drill["asset"], drill["asset_name"], drill["category"], drill["site"], drill["status"]));

        Assert.Equal(2, (await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(SiteId: world.SiteId))).TotalRows);
        Assert.Equal(["CO-3"], (await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(Category: "it"))).Rows.Select(row => row["transaction"]));
        Assert.Equal(2, (await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(Custodian: "Neha Kulkarni"))).TotalRows);
        Assert.Equal(2, (await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(Custodian: "usr-1"))).TotalRows);
        Assert.Equal(1, (await PreviewAsync(world, "RPT-MC-13", new ReportRunRequest(DateTime.UtcNow.AddDays(-2.5), DateTime.UtcNow))).TotalRows);

        var bad = await world.Service.PreviewAsync("RPT-MC-13", new ReportRunRequest(DateTime.UtcNow, DateTime.UtcNow.AddDays(-3), ObjectId.GenerateNewId().ToString()), null, default);
        Assert.Contains("To", ErrorsOf(bad).Keys);
        Assert.Contains("SiteId", ErrorsOf(bad).Keys);

        var overdue = await PreviewAsync(world, "RPT-MC-14");
        Assert.Equal(["CO-2"], overdue.Rows.Select(row => row["reference"]));
        Assert.Equal("1", overdue.Rows[0]["overdue_days"]);

        var availability = await PreviewAsync(world, "RPT-MC-17");
        var states = availability.Rows.ToDictionary(row => row["asset"]!, row => row["availability"]);
        Assert.Equal("Checked Out (overdue)", states["AST-0044"]);
        Assert.Equal("Checked Out", states["AST-0049"]);
        Assert.Equal("Available", states["AST-0012"]);
        Assert.Equal("Available", states["AST-0050"]);
        Assert.Equal("2", availability.Summary["Availability: Available"]);

        var utilization = await PreviewAsync(world, "RPT-MC-16", new ReportRunRequest(DateTime.UtcNow.AddDays(-10), DateTime.UtcNow));
        var forklift = utilization.Rows.Single(row => row["asset"] == "AST-0012");
        Assert.Equal(("1", "48.0"), (forklift["check-outs"], forklift["hours_in_use"]));
        Assert.InRange(double.Parse(forklift["utilization_pct"]!, System.Globalization.CultureInfo.InvariantCulture), 19.5, 20.5);

        var moves = await PreviewAsync(world, "RPT-MC-02");
        Assert.Equal(("Central Warehouse › Store", "Riverside Plant › Zone C", "MR-2026-0001"), (moves.Rows[0]["from"], moves.Rows[0]["to"], moves.Rows[0]["movement"]));
        var location = await PreviewAsync(world, "RPT-MC-01");
        Assert.Equal(4, location.TotalRows);
        Assert.All(location.Rows, row => Assert.Equal("Registered", row["confidence"]));
    }

    [Fact]
    public async Task Downloads_runs_and_schedules()
    {
        var world = await SetUpAsync();

        var pdf = Assert.IsType<FileContentHttpResult>(await world.Service.ExportAsync("RPT-MC-13", "pdf", new ReportRunRequest(), default));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.FileContents.Span[..4]));
        Assert.EndsWith(".pdf", pdf.FileDownloadName);
        var excel = Assert.IsType<FileContentHttpResult>(await world.Service.ExportAsync("RPT-MC-13", "Excel", new ReportRunRequest(), default));
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(excel.FileContents.Span[..2]));
        var csv = Assert.IsType<FileContentHttpResult>(await world.Service.ExportAsync("RPT-MC-13", null, new ReportRunRequest(), default));
        var text = System.Text.Encoding.UTF8.GetString(csv.FileContents.ToArray());
        Assert.StartsWith("﻿Transaction,Asset,Asset Name", text);
        Assert.Equal(4, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("Format", ErrorsOf(await world.Service.ExportAsync("RPT-MC-06", "csv", new ReportRunRequest(), default)).Keys); // PDF / Excel only
        Assert.Contains("Format", ErrorsOf(await world.Service.ExportAsync("RPT-MC-13", "docx", new ReportRunRequest(), default)).Keys);

        var runs = ValueOf<List<ReportRunResponse>>(await world.Service.RunsAsync("RPT-MC-13", null, null, default));
        Assert.Equal(3, runs.Count);
        Assert.All(runs, run => Assert.True(run.Downloadable));
        Assert.Equal(3, runs[0].RowCount);
        Assert.IsType<FileContentHttpResult>(await world.Service.DownloadRunAsync(runs[0].Id, default));
        Assert.Equal(3, ValueOf<ReportCatalogueResponse>(await world.Service.CatalogueAsync(null, null, null, default)).GeneratedToday);

        // Schedules.
        var invalid = await world.Service.UpdateScheduleAsync("RPT-MC-13", new ReportScheduleRequest("Weekly", "25:00", "Funday", Formats: ["docx"], Recipients: ["ghost"]), null, default);
        foreach (var field in new[] { "Time", "DayOfWeek", "Formats", "Recipients" })
        {
            Assert.Contains(field, ErrorsOf(invalid).Keys);
        }

        var weekly = ValueOf<ReportScheduleResponse>(await world.Service.UpdateScheduleAsync("RPT-MC-13",
            new ReportScheduleRequest("weekly", "17:30", "fri", Formats: ["pdf", "csv"], Recipients: ["neha"], SiteId: world.SiteId), null, default));
        Assert.Equal(("Weekly · Fri 17:30", DayOfWeek.Friday), (weekly.Label, weekly.NextRunAt!.Value.DayOfWeek));
        Assert.Equal(["neha@example.test"], weekly.Recipients);
        Assert.Equal(["PDF", "CSV"], weekly.Formats);
        var off = ValueOf<ReportScheduleResponse>(await world.Service.UpdateScheduleAsync("RPT-MC-05", new ReportScheduleRequest("On Demand"), null, default));
        Assert.Equal(("On demand", null), (off.Label, off.NextRunAt));
        var catalogue = ValueOf<ReportCatalogueResponse>(await world.Service.CatalogueAsync(null, null, null, default));
        Assert.Equal((14, 3), (catalogue.Scheduled, catalogue.OnDemand));

        // A due schedule runs once, for its site and formats, and moves to the next week.
        var schedule = (await world.Reports.GetScheduleAsync("RPT-MC-13", null))!;
        schedule.NextRunAt = DateTime.UtcNow.AddMinutes(-1);
        await world.Reports.SaveScheduleAsync(schedule);
        Assert.Equal(2, await world.Service.RunDueSchedulesAsync(DateTime.UtcNow, default));
        Assert.Equal(0, await world.Service.RunDueSchedulesAsync(DateTime.UtcNow, default));
        var scheduled = ValueOf<List<ReportRunResponse>>(await world.Service.RunsAsync("RPT-MC-13", null, null, default)).Where(run => run.Trigger == "Scheduled").ToList();
        Assert.Equal(["CSV", "PDF"], scheduled.Select(run => run.Format).Order());
        Assert.All(scheduled, run => Assert.Equal(world.SiteId, run.SiteId));
        var advanced = (await world.Reports.GetScheduleAsync("RPT-MC-13", null))!;
        Assert.True(advanced.NextRunAt > DateTime.UtcNow);
        Assert.Equal(DayOfWeek.Friday, advanced.NextRunAt!.Value.DayOfWeek);
        Assert.NotNull(advanced.LastRunAt);
    }

    [Fact]
    public void Next_run_follows_the_schedule()
    {
        var at = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc); // Monday
        Assert.Equal(new DateTime(2026, 12, 15, 7, 0, 0), MovementCustodyReportService.NextRun(new ReportSchedule { Frequency = "Daily", Time = "07:00" }, at));
        Assert.Equal(new DateTime(2026, 12, 14, 17, 0, 0), MovementCustodyReportService.NextRun(new ReportSchedule { Frequency = "Daily", Time = "17:00" }, at));
        Assert.Equal(new DateTime(2026, 12, 18, 17, 0, 0), MovementCustodyReportService.NextRun(new ReportSchedule { Frequency = "Weekly", Time = "17:00", DayOfWeek = "Friday" }, at));
        Assert.Equal(new DateTime(2026, 12, 21, 7, 0, 0), MovementCustodyReportService.NextRun(new ReportSchedule { Frequency = "Weekly", Time = "07:00", DayOfWeek = "Monday" }, at));
        Assert.Equal(new DateTime(2027, 1, 1, 7, 0, 0), MovementCustodyReportService.NextRun(new ReportSchedule { Frequency = "Monthly", Time = "07:00", DayOfMonth = 1 }, at));
    }
}
