using A360.Inspection.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Inspection;
using A360.MovementCustody.Tests.Infrastructure;
using A360.MovementCustody.Tests.SharedServices;
using MongoDB.Bson;
using MongoDB.Driver;
using InspectionEntity = A360.Inspection.Domain.Entities.Inspection;

namespace A360.MovementCustody.Tests.Inspection;

[Collection(MongoCollection.Name)]
public sealed class InspectionIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime Now = new(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc);

    private static InspectionRule Rule(IMongoDatabase database, InspectionIntegrationSettings? settings = null) =>
        new(new MongoInspectionStatusReader(database), new MongoAssetCatalog(database), settings ?? new InspectionIntegrationSettings(),
            new ManualClock(new DateTimeOffset(Now)));

    private static AvailabilityRequest Request(AvailabilityOperation operation, string asset, int days = 1, string movementType = "Transfer") =>
        new(operation, [asset], Now, Now.AddDays(days), MovementTypeByAsset: new Dictionary<string, string> { [asset] = movementType });

    private static Task InspectionAsync(IMongoDatabase database, string assetCode, string code, string status, string? completedAt,
        string? overall = null, string? due = null, string category = "Safety", string type = "Safety Inspection", params string[] results)
    {
        var document = new BsonDocument
        {
            { "inspection_code", code }, { "title", $"Inspection {code}" }, { "asset_code", assetCode }, { "status", status },
            { "category", category }, { "inspection_type_name", type },
            { "completed_at", completedAt is null ? BsonNull.Value : completedAt }, { "due_date", due is null ? BsonNull.Value : due },
            { "responses", new BsonArray(results.Select(result => new BsonDocument { { "task_code", "T" }, { "result", result } })) },
            { "is_deleted", false }
        };
        if (overall is not null)
        {
            document["overall_result"] = overall;
        }

        return database.GetCollection<BsonDocument>("inspections").InsertOneAsync(document);
    }

    private static Task FindingAsync(IMongoDatabase database, string assetCode, string code, string severity, string status) =>
        database.GetCollection<BsonDocument>("inspection_findings").InsertOneAsync(new BsonDocument
        {
            { "finding_code", code }, { "title", $"Finding {code}" }, { "asset_code", assetCode }, { "severity", severity },
            { "status", status }, { "inspection_code", "INS-1" }, { "is_deleted", false }
        });

    private static Task InstrumentAsync(IMongoDatabase database, string code, string? assetId, string serial, string? nextDue, string lastResult = "Pass") =>
        database.GetCollection<BsonDocument>("calibration_instruments").InsertOneAsync(new BsonDocument
        {
            { "instrument_code", code }, { "instrument_name", "Gauge" }, { "asset_id", assetId is null ? BsonNull.Value : assetId },
            { "serial_number", serial }, { "next_due", nextDue is null ? BsonNull.Value : nextDue }, { "last_result", lastResult },
            { "status", "Valid" }, { "is_deleted", false }
        });

    [Fact]
    public async Task A_failed_last_inspection_blocks_until_a_later_one_passes()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000801", tag: "FL-801");
        await InspectionAsync(database, "FL-801", "INS-1", "Completed", "2026-11-01T10:00:00", "Pass");
        await InspectionAsync(database, "FL-801", "INS-2", "Completed", "2026-11-20T10:00:00", "Fail");

        foreach (var operation in new[] { AvailabilityOperation.CheckOut, AvailabilityOperation.Reservation, AvailabilityOperation.Movement })
        {
            var block = Assert.Single(await Rule(database).CheckAsync(Request(operation, asset), default));
            Assert.Equal(SourceModules.Inspection, block.Source);
            Assert.Equal("INS-2", block.Reference);
        }

        // A repair / disposal movement may still take it away.
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, movementType: "Repair / Service"), default));

        await InspectionAsync(database, "FL-801", "INS-3", "Completed", "2026-12-01T10:00:00", "Pass");
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset), default));
    }

    [Fact]
    public async Task An_inspection_saved_without_an_overall_result_counts_as_failed_when_a_checklist_item_failed()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000802", tag: "CNC-802");
        await InspectionAsync(database, "CNC-802", "INS-9", "Completed", "2026-11-20T10:00:00", null, results: ["Pass", "Fail"]);

        Assert.Equal("INS-9", Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset), default)).Reference);
    }

    [Fact]
    public async Task Only_open_findings_of_a_blocking_severity_block()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000803", tag: "CV-803");
        await FindingAsync(database, "CV-803", "FND-1", "Low", "Open");
        await FindingAsync(database, "CV-803", "FND-2", "Critical", "Closed");
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset), default));

        await FindingAsync(database, "cv-803", "FND-3", "Critical", "Open");
        Assert.Equal("FND-3", Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset), default)).Reference);

        var lenient = new InspectionIntegrationSettings { BlockingFindingSeverities = [] };
        Assert.Empty(await Rule(database, lenient).CheckAsync(Request(AvailabilityOperation.CheckOut, asset), default));
    }

    [Fact]
    public async Task An_overdue_statutory_inspection_blocks_but_another_overdue_inspection_does_not()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000804", tag: "FP-804");
        await InspectionAsync(database, "FP-804", "INS-20", "Scheduled", null, due: "2026-12-01", category: "Condition", type: "Condition Check");
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset), default));

        await InspectionAsync(database, "FP-804", "INS-21", "Overdue", null, due: "2026-12-05", category: "Statutory", type: "Statutory Inspection");
        var block = Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, asset), default));
        Assert.Equal("INS-21", block.Reference);
        Assert.Contains("overdue", block.Reason);
    }

    [Fact]
    public async Task Calibration_must_be_valid_for_the_whole_check_out_but_does_not_stop_a_movement()
    {
        var database = mongo.NewDatabase();
        var gauge = await Seed.AssetAsync(database, "AR000805", tag: "PG-805");
        await InstrumentAsync(database, "PG-001", "AR000805", "DPG-1", "2026-12-12");

        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, gauge, days: 2), default));
        var block = Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, gauge, days: 7), default));
        Assert.Contains("before the end of the period", block.Reason);
        Assert.Empty(await Rule(database, new InspectionIntegrationSettings { CalibrationMustCoverPeriod = false })
            .CheckAsync(Request(AvailabilityOperation.CheckOut, gauge, days: 7), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, gauge, days: 7), default));
    }

    [Fact]
    public async Task An_unlinked_instrument_is_matched_by_serial_number_and_expired_or_failed_calibration_blocks()
    {
        var database = mongo.NewDatabase();
        var expired = await Seed.AssetAsync(database, "AR000806");     // serial SN-AR000806
        var failed = await Seed.AssetAsync(database, "AR000807");
        await InstrumentAsync(database, "TP-006", null, "SN-AR000806", "2026-10-15");
        await InstrumentAsync(database, "MM-012", "TAG-AR000807", "X-1", "2027-09-08", lastResult: "Fail");

        Assert.Contains("expired", Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, expired), default)).Reason);
        Assert.Contains("failed calibration", Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, failed), default)).Reason);
    }

    [Fact]
    public async Task Inspection_unavailable_is_reported_as_a_source_module_error()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000808");
        var assets = await new MongoAssetCatalog(database).GetManyAsync([asset]);
        var broken = new MongoClient(new MongoClientSettings
        {
            Server = new MongoServerAddress("127.0.0.1", 1), ServerSelectionTimeout = TimeSpan.FromMilliseconds(200)
        }).GetDatabase("x");

        var error = await Assert.ThrowsAsync<SourceModuleUnavailableException>(() =>
            new MongoInspectionStatusReader(broken).GetAsync(assets.Values.ToList(), Now));
        Assert.Equal(SourceModules.Inspection, error.Module);
    }

    [Fact]
    public void Inspection_works_out_an_overall_result_and_reads_its_date_strings()
    {
        var inspection = new InspectionEntity { Status = "In Progress", Responses = [new InspectionChecklistResponse { Result = "Pass" }] };
        Assert.Null(InspectionResults.Overall(inspection));
        inspection.Status = "Completed";
        Assert.Equal("Pass", InspectionResults.Overall(inspection));
        inspection.Responses.Add(new InspectionChecklistResponse { Result = "fail" });
        Assert.Equal("Fail", InspectionResults.Overall(inspection));

        Assert.Equal(new DateTime(2026, 10, 14, 10, 58, 0, DateTimeKind.Utc), InspectionResults.ParseDate("2026-10-14T10:58:00"));
        Assert.Equal(new DateTime(2026, 10, 22, 0, 0, 0, DateTimeKind.Utc), InspectionResults.ParseDate("2026-10-22"));
        Assert.Null(InspectionResults.ParseDate(""));
    }
}
