using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.AssetOverview;

public sealed class AssetOverviewRepository(IMongoDatabase database) : IAssetOverviewRepository
{
    public const string AssetCollection = "AssetRegistration";
    public const string SiteCollection = "master_sites";
    public const string AssetTypeCollection = "master_asset_types";
    public const string AssessmentCollection = "AssetConditionAssessment";
    public const string WorkOrderCollection = "work_orders";
    public const string DocumentCollection = "AssetDocument";
    public const string ImageCollection = "AssetImage";
    public const string TagCollection = "TrackingTag";
    public const string ReadingCollection = "NetworkTimeSeries";

    private static readonly string[] FinishedWorkOrderStatuses = ["Completed", "Closed", "Cancelled", "Canceled", "Rejected"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<OverviewAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        const string basic = "basic_information.", location = "location_assignment.location.", assignment = "location_assignment.assignment.",
            purchase = "purchase_warranty.purchase.", technical = "additional_information.technical.", operational = "additional_information.operational.";

        var rows = await FindAsync(database, AssetCollection, Visible(clientId),
            ["asset_registration_id", "status", "created_at", "updated_at", "basic_information", "classification.category", "classification.sub_category",
             "classification.asset_type", "classification.criticality", "location_assignment.location", assignment + "assigned_to_name", assignment + "custodian_department",
             "purchase_warranty.purchase", "purchase_warranty.documents", "purchase_warranty.warranty.warranty_end_date", technical + "expected_lifespan",
             technical + "expected_lifespan_unit", operational + "last_maintenance_date", operational + "next_maintenance_date", "additional_information.attachments"],
            cancellationToken);

        return rows.Select(d => new OverviewAsset(
            IdOf(d),
            Text(d, "asset_registration_id"),
            Text(d, basic + "asset_tag"),
            Text(d, basic + "asset_name"),
            Text(d, basic + "model"),
            Text(d, basic + "manufacturer") ?? Text(d, purchase + "manufacturer"),
            Text(d, basic + "serial_number"),
            Text(d, basic + "status") ?? Text(d, "status"),
            Text(d, basic + "condition"),
            Text(d, "classification.criticality") ?? Text(d, basic + "criticality"),
            Text(d, "classification.category"),
            Text(d, "classification.sub_category"),
            Text(d, "classification.asset_type"),
            Text(d, basic + "description"),
            Value(d, basic + "images") is { IsBsonArray: true } images ? images.AsBsonArray.FirstOrDefault(i => i.IsString && i.AsString.Length > 0)?.AsString : null,
            new OverviewLocation(
                Text(d, location + "site_id"), Text(d, location + "site_name"), Text(d, location + "building_name"), Text(d, location + "floor_name"),
                Text(d, location + "zone_name"), Text(d, location + "room_name"), Text(d, location + "location_path"),
                Number(d, location + "latitude"), Number(d, location + "longitude")),
            Text(d, assignment + "assigned_to_name"),
            Text(d, assignment + "custodian_department"),
            Date(d, purchase + "purchase_date"),
            Date(d, purchase + "installation_date"),
            Number(d, purchase + "total_cost") ?? Number(d, purchase + "purchase_cost"),
            Text(d, purchase + "currency")?.ToUpperInvariant(),
            Text(d, purchase + "supplier_vendor"),
            Date(d, "purchase_warranty.warranty.warranty_end_date"),
            Years(Number(d, technical + "expected_lifespan"), Text(d, technical + "expected_lifespan_unit")),
            Date(d, operational + "last_maintenance_date"),
            Date(d, operational + "next_maintenance_date"),
            Items(d, "purchase_warranty.documents").Select(f => FileOf(f, "Purchase / Warranty"))
                .Concat(Items(d, "additional_information.attachments").Select(f => FileOf(f, "Attachment"))).ToList(),
            Date(d, "created_at"),
            Date(d, "updated_at"))).ToList();

        static OverviewDocument FileOf(BsonDocument file, string type) => new(Text(file, "file_name"), type, Text(file, "url"), Date(file, "uploaded_at"));
    }

    public async Task<IReadOnlyList<OverviewSite>> GetSitesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, SiteCollection, Visible(clientId), ["site_name", "code"], cancellationToken);
        return rows.Select(d => new OverviewSite(IdOf(d), Text(d, "site_name") ?? Text(d, "code") ?? IdOf(d), Text(d, "code"))).ToList();
    }

    public async Task<IReadOnlyList<OverviewAssetType>> GetAssetTypesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, AssetTypeCollection, Visible(clientId),
            ["asset_type_name", "depreciation_method", "default_lifetime", "financial.salvage_value_percent", "financial.depreciation_rate_percent"], cancellationToken);
        return rows.Where(d => Text(d, "asset_type_name") is not null).Select(d => new OverviewAssetType(
            Text(d, "asset_type_name")!, Text(d, "depreciation_method"), Number(d, "default_lifetime"),
            Number(d, "financial.salvage_value_percent"), Number(d, "financial.depreciation_rate_percent"))).ToList();
    }

    public async Task<IReadOnlyList<OverviewAssessment>> GetAssessmentsAsync(string? clientId, DateTime beforeUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, AssessmentCollection, Visible(clientId) & F.Lt("assessment_date", beforeUtc),
            ["asset_registration_id", "assessment_date", "health_score", "overall_condition"], cancellationToken);
        return rows.Where(d => Text(d, "asset_registration_id") is not null && Date(d, "assessment_date") is not null)
            .Select(d => new OverviewAssessment(Text(d, "asset_registration_id")!, Date(d, "assessment_date")!.Value, Number(d, "health_score"), Text(d, "overall_condition")))
            .OrderBy(a => a.Date).ToList();
    }

    public async Task<IReadOnlyList<OverviewWorkOrder>> GetOpenWorkOrdersAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, WorkOrderCollection, Visible(clientId) & F.Nin("status", FinishedWorkOrderStatuses),
            ["work_order_id", "asset_id", "title", "work_type", "priority", "status", "due_date", "scheduled_date", "planned_start_date"], cancellationToken);
        return rows.Where(d => Text(d, "asset_id") is not null).Select(d => new OverviewWorkOrder(
            IdOf(d), Text(d, "work_order_id"), Text(d, "asset_id")!, Text(d, "title"), Text(d, "work_type"), Text(d, "priority"), Text(d, "status"),
            Date(d, "due_date") ?? Date(d, "scheduled_date") ?? Date(d, "planned_start_date"))).ToList();
    }

    public async Task<IReadOnlyDictionary<string, int>> CountDocumentsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DocumentCollection, Visible(clientId), ["asset_registration_id"], cancellationToken);
        return rows.Select(d => Text(d, "asset_registration_id")).OfType<string>()
            .GroupBy(id => id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<OverviewDocument>> GetDocumentsAsync(string? clientId, string registrationId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DocumentCollection, Visible(clientId) & F.Eq("asset_registration_id", registrationId),
            ["document_name", "file_name", "document_type", "file_url", "created_at"], cancellationToken);
        return rows.Select(d => new OverviewDocument(Text(d, "document_name") ?? Text(d, "file_name"), Text(d, "document_type"), Text(d, "file_url"), Date(d, "created_at"))).ToList();
    }

    public async Task<string?> GetImageUrlAsync(string? clientId, string registrationId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, ImageCollection, Visible(clientId) & F.Eq("asset_registration_id", registrationId), ["file_url", "created_at"], cancellationToken);
        return rows.Where(d => Text(d, "file_url") is not null).OrderBy(d => Date(d, "created_at")).Select(d => Text(d, "file_url")).FirstOrDefault();
    }

    public async Task<IReadOnlyList<OverviewTag>> GetTagsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, TagCollection, Visible(clientId), ["tag_id", "value", "asset_registration_id"], cancellationToken);
        return rows.Select(d => new OverviewTag(Text(d, "tag_id"), Text(d, "value"), Text(d, "asset_registration_id"))).ToList();
    }

    public async Task<IReadOnlyList<OverviewTagReading>> GetTagReadingsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        // Grouped in Mongo so only one row per tag comes back. device_trigger = out marks the worker's own documents, not readings.
        var rows = await database.GetCollection<BsonDocument>(ReadingCollection)
            .Aggregate()
            .Match(F.Gte("timestamp", sinceUtc) & F.Ne("meta.tagid", BsonNull.Value) & F.Ne("device_trigger", "out"))
            .Group(new BsonDocument
            {
                { "_id", "$meta.tagid" },
                { "lastSeen", new BsonDocument("$max", "$timestamp") },
                { "lastStatus", new BsonDocument("$top", new BsonDocument { { "sortBy", new BsonDocument("timestamp", -1) }, { "output", "$status" } }) }
            })
            .ToListAsync(cancellationToken);

        return rows.Where(d => Text(d, "_id") is not null && Date(d, "lastSeen") is not null)
            .Select(d => new OverviewTagReading(Text(d, "_id")!, Date(d, "lastSeen")!.Value, Text(d, "lastStatus"))).ToList();
    }
}
