using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Asset.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Asset.Repository.Repositories;

public sealed class AssetRegistrationRepository
    : MongoRepository<AssetRegistration>, IAssetRegistrationRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "AssetRegistration";

    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 200;

    // List columns that can be sorted, mapped to their stored fields.
    private static readonly Dictionary<string, string> SortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["assetName"] = "basic_information.asset_name",
        ["assetTag"] = "basic_information.asset_tag",
        ["category"] = "classification.category",
        ["assetType"] = "classification.asset_type",
        ["location"] = "location_assignment.location.location_path",
        ["custodian"] = "location_assignment.assignment.assigned_to_name",
        ["status"] = "basic_information.status",
        ["criticality"] = CriticalityRankField,
        ["nextMaintenance"] = "additional_information.operational.next_maintenance_date",
        ["createdAt"] = "created_at",
        ["manufacturer"] = "purchase_warranty.purchase.manufacturer",
        ["model"] = "basic_information.model",
        ["condition"] = "basic_information.condition",
        ["warranty"] = "purchase_warranty.warranty.warranty_end_date",
        ["lifecycle"] = "classification.lifecycle_stage",
        ["subCategory"] = "classification.sub_category",
        ["serialNumber"] = "basic_information.serial_number"
    };

    // Criticality sorts by severity (Low → Critical) rather than alphabetically.
    private const string CriticalityRankField = "criticality_rank";

    private const string SortValueMissingField = "sort_value_missing";

    private static readonly BsonDocument AddCriticalityRankStage = new(
        "$addFields",
        new BsonDocument(CriticalityRankField, new BsonDocument("$switch", new BsonDocument
        {
            ["branches"] = new BsonArray(
                new[] { "low", "medium", "high", "critical" }.Select((level, rank) => new BsonDocument
                {
                    ["case"] = new BsonDocument("$eq", new BsonArray { new BsonDocument("$toLower", "$classification.criticality"), level }),
                    ["then"] = rank + 1
                })),
            ["default"] = 0
        })));

    public AssetRegistrationRepository(IMongoDatabase database)
        : base(database.GetCollection<AssetRegistration>(CollectionName))
    {
    }

    public async Task<bool> AssetTagExistsAsync(string assetTag, CancellationToken cancellationToken = default, string? excludeAssetRegistrationId = null)
    {
        return await Collection
            .Find(asset => asset.BasicInformation.AssetTag == assetTag
                && !asset.IsDeleted
                && asset.AssetRegistrationId != excludeAssetRegistrationId)
            .AnyAsync(cancellationToken);
    }

    public async Task<AssetRegistration?> GetByAssetTagAsync(string assetTag, CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(asset => asset.BasicInformation.AssetTag == assetTag && !asset.IsDeleted)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> SoftDeleteByAssetRegistrationIdAsync(string assetRegistrationId, string? deletedBy, CancellationToken cancellationToken = default)
    {
        var update = Builders<AssetRegistration>.Update
            .Set(asset => asset.IsDeleted, true)
            .Set(asset => asset.UpdatedBy, deletedBy)
            .Set(asset => asset.UpdatedAt, DateTime.UtcNow);

        var result = await Collection.UpdateOneAsync(
            asset => asset.AssetRegistrationId == assetRegistrationId && !asset.IsDeleted,
            update,
            cancellationToken: cancellationToken);

        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<AssetRegistration?> GetByAssetRegistrationIdAsync(string assetRegistrationId, CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(asset => asset.AssetRegistrationId == assetRegistrationId && !asset.IsDeleted)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> FindByTagsOrSerialsAsync(IReadOnlyCollection<string> tagsOrSerials, CancellationToken cancellationToken = default)
    {
        if (tagsOrSerials.Count == 0)
        {
            return [];
        }

        var filter = Builders<AssetRegistration>.Filter.And(
            Builders<AssetRegistration>.Filter.Eq(asset => asset.IsDeleted, false),
            Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.In(asset => asset.BasicInformation.AssetTag, tagsOrSerials),
                Builders<AssetRegistration>.Filter.In(asset => asset.BasicInformation.SerialNumber, tagsOrSerials)));

        return await Collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AssetRegistration>> FindByScanCodeAsync(
        string code,
        IReadOnlyCollection<AssetScanCodeType> codeTypes,
        CancellationToken cancellationToken = default)
    {
        // Exact match (so the field indexes are used), tolerating upper/lower case differences
        // between what a scanner reads and what was registered (common with hex RFID/NFC values).
        var trimmed = code.Trim();
        var candidates = new[] { trimmed, trimmed.ToUpperInvariant(), trimmed.ToLowerInvariant() }.Distinct().ToArray();

        var filter = Builders<AssetRegistration>.Filter;
        var codeFilters = codeTypes.Distinct().Select(codeType => codeType switch
        {
            AssetScanCodeType.AssetTag => filter.In(asset => asset.BasicInformation.AssetTag, candidates),
            AssetScanCodeType.Barcode => filter.In(asset => asset.BasicInformation.Barcode, candidates),
            AssetScanCodeType.Rfid => filter.In(asset => asset.BasicInformation.RfidTagId, candidates),
            AssetScanCodeType.Nfc => filter.In(asset => asset.BasicInformation.NfcUid, candidates),
            AssetScanCodeType.AssetRegistrationId => filter.In(asset => asset.AssetRegistrationId, candidates),
            _ => throw new ArgumentOutOfRangeException(nameof(codeTypes), codeType, null)
        }).ToList();

        if (codeFilters.Count == 0)
        {
            return [];
        }

        return await Collection
            .Find(filter.And(filter.Eq(asset => asset.IsDeleted, false), filter.Or(codeFilters)))
            .Limit(10)
            .ToListAsync(cancellationToken);
    }

    public async Task<AssetRegistrationQueryResult> QueryAsync(AssetRegistrationQuery query, CancellationToken cancellationToken = default)
    {
        var filters = new List<FilterDefinition<AssetRegistration>>
        {
            Builders<AssetRegistration>.Filter.Eq(asset => asset.IsDeleted, false)
        };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");
            filters.Add(Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.AssetName, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.AssetTag, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.SerialNumber, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.Barcode, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.RfidTagId, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.NfcUid, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.QrCode, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.Model, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.Classification.SubCategory, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.AssetRegistrationId, pattern)));
        }

        AddEquals(filters, asset => asset.Classification.Category, query.Category);
        AddEquals(filters, asset => asset.Classification.AssetType, query.AssetType);
        AddEquals(filters, asset => asset.Classification.LifecycleStage, query.LifecycleStage);
        AddMaintenanceDue(filters, query.MaintenanceDue);
        AddEquals(filters, asset => asset.Classification.Department, query.Department);
        AddEquals(filters, asset => asset.Classification.Criticality, query.Criticality);
        AddEquals(filters, asset => asset.LocationAssignment.Assignment.AssignedToUserId, query.CustodianUserId);
        AddEquals(filters, asset => asset.PurchaseWarranty.Purchase.Manufacturer, query.Manufacturer);
        // Condition accepts a comma-separated list, e.g. "Poor,Critical".
        var conditions = (query.Condition ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (conditions.Length == 1)
        {
            AddEquals(filters, asset => asset.BasicInformation.Condition, conditions[0]);
        }
        else if (conditions.Length > 1)
        {
            filters.Add(Builders<AssetRegistration>.Filter.In(asset => asset.BasicInformation.Condition, conditions));
        }

        // A location picked anywhere in the hierarchy matches every asset at or below it.
        if (!string.IsNullOrWhiteSpace(query.LocationId))
        {
            var locationId = query.LocationId.Trim();
            filters.Add(Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.CountryId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.SiteId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.BuildingId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.FloorId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.ZoneId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.RoomId, locationId)));
        }

        var filterWithoutStatus = Builders<AssetRegistration>.Filter.And(filters);

        AddEquals(filters, asset => asset.BasicInformation.Status, query.Status);
        var filter = Builders<AssetRegistration>.Filter.And(filters);

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > MaxPageSize ? DefaultPageSize : query.PageSize;

        var sortField = query.SortBy is not null && SortFields.TryGetValue(query.SortBy, out var field) ? field : "created_at";
        var sortDescending = query.SortBy is null || query.SortDescending;
        // Rows without a value (e.g. no next maintenance date) go last in either direction.
        var sort = Builders<AssetRegistration>.Sort.Ascending(SortValueMissingField);
        sort = sortDescending ? sort.Descending(sortField) : sort.Ascending(sortField);

        var pipeline = Collection.Aggregate().Match(filter);
        if (sortField == CriticalityRankField)
        {
            pipeline = pipeline.AppendStage<AssetRegistration>(AddCriticalityRankStage);
        }

        var sortValueField = sortField == CriticalityRankField ? "$classification.criticality" : $"${sortField}";
        pipeline = pipeline.AppendStage<AssetRegistration>(new BsonDocument(
            "$addFields",
            new BsonDocument(SortValueMissingField, new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$in", new BsonArray { sortValueField, new BsonArray { BsonNull.Value, string.Empty } }),
                1,
                0
            }))));

        var items = await pipeline
            .Sort(sort.Ascending(asset => asset.Id))
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        var totalCount = await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

        var statusGroups = await Collection.Aggregate()
            .Match(filterWithoutStatus)
            .Group(new BsonDocument
            {
                ["_id"] = "$basic_information.status",
                ["count"] = new BsonDocument("$sum", 1)
            })
            .ToListAsync(cancellationToken);

        var statusCounts = statusGroups.ToDictionary(
            group => group["_id"].IsBsonNull ? string.Empty : group["_id"].AsString,
            group => (long)group["count"].ToInt32());

        return new AssetRegistrationQueryResult(items, totalCount, statusCounts);
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> GetFilterFieldsAsync(CancellationToken cancellationToken = default)
    {
        var projection = Builders<AssetRegistration>.Projection
            .Include(asset => asset.BasicInformation.Status)
            .Include(asset => asset.BasicInformation.Condition)
            .Include(asset => asset.BasicInformation.Model)
            .Include(asset => asset.Classification.LifecycleStage)
            .Include(asset => asset.Classification.Category)
            .Include(asset => asset.Classification.AssetType)
            .Include(asset => asset.Classification.Department)
            .Include(asset => asset.Classification.Criticality)
            .Include(asset => asset.LocationAssignment.Location)
            .Include(asset => asset.LocationAssignment.Assignment.AssignedToUserId)
            .Include(asset => asset.LocationAssignment.Assignment.AssignedToName)
            .Include(asset => asset.PurchaseWarranty.Purchase.Manufacturer);

        return await Collection
            .Find(asset => !asset.IsDeleted)
            .Project<AssetRegistration>(projection)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> FindInScopeAsync(AssetScopeQuery query, int limit, CancellationToken cancellationToken = default)
    {
        var filters = new List<FilterDefinition<AssetRegistration>>
        {
            Builders<AssetRegistration>.Filter.Eq(asset => asset.IsDeleted, false)
        };

        if (!string.IsNullOrWhiteSpace(query.LocationId))
        {
            var locationId = query.LocationId.Trim();
            filters.Add(Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.CountryId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.SiteId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.BuildingId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.FloorId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.ZoneId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.RoomId, locationId)));
        }

        AddEquals(filters, asset => asset.Classification.Department, query.Department);
        AddEquals(filters, asset => asset.Classification.Category, query.Category);
        AddEquals(filters, asset => asset.BasicInformation.Status, query.Status);
        AddEquals(filters, asset => asset.Classification.AssetType, query.AssetType);
        AddEquals(filters, asset => asset.Classification.Criticality, query.Criticality);

        if (!string.IsNullOrWhiteSpace(query.TagFrom))
        {
            filters.Add(Builders<AssetRegistration>.Filter.Gte(asset => asset.BasicInformation.AssetTag, query.TagFrom.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(query.TagTo))
        {
            filters.Add(Builders<AssetRegistration>.Filter.Lte(asset => asset.BasicInformation.AssetTag, query.TagTo.Trim()));
        }

        if (query.AssetRegistrationIds is not null)
        {
            filters.Add(Builders<AssetRegistration>.Filter.In(asset => asset.AssetRegistrationId, query.AssetRegistrationIds));
        }

        return await Collection
            .Find(Builders<AssetRegistration>.Filter.And(filters))
            .Sort(Builders<AssetRegistration>.Sort.Ascending(asset => asset.BasicInformation.AssetTag).Ascending(asset => asset.AssetRegistrationId))
            .Limit(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> FindByIdsOrTagsAsync(
        IReadOnlyCollection<string> assetRegistrationIds,
        IReadOnlyCollection<string> assetTags,
        CancellationToken cancellationToken = default)
    {
        if (assetRegistrationIds.Count == 0 && assetTags.Count == 0)
        {
            return [];
        }

        var filter = Builders<AssetRegistration>.Filter.And(
            Builders<AssetRegistration>.Filter.Eq(asset => asset.IsDeleted, false),
            Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.In(asset => asset.AssetRegistrationId, assetRegistrationIds),
                Builders<AssetRegistration>.Filter.In(asset => asset.BasicInformation.AssetTag, assetTags)));

        return await Collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> FindForExportAsync(AssetExportQuery query, int limit, CancellationToken cancellationToken = default)
    {
        return await Collection
            .Find(ExportFilter(query))
            .Sort(Builders<AssetRegistration>.Sort.Ascending(asset => asset.BasicInformation.AssetTag).Ascending(asset => asset.AssetRegistrationId))
            .Limit(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, long>> CountByCategoryAsync(CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate()
            .Match(asset => !asset.IsDeleted)
            .Group(new BsonDocument
            {
                ["_id"] = "$classification.category",
                ["count"] = new BsonDocument("$sum", 1)
            })
            .ToListAsync(cancellationToken);

        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (!group["_id"].IsString || string.IsNullOrWhiteSpace(group["_id"].AsString))
            {
                continue;
            }

            var name = group["_id"].AsString.Trim();
            counts[name] = counts.GetValueOrDefault(name) + group["count"].ToInt64();
        }

        return counts;
    }

    public async Task<IReadOnlyCollection<AssetRegistration>> FindPossibleDuplicatesAsync(
        string? serialNumber,
        IReadOnlyCollection<string> identifiers,
        string? excludeAssetRegistrationId,
        CancellationToken cancellationToken = default)
    {
        static string[] Spellings(IEnumerable<string> values) => values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .SelectMany(value => new[] { value, value.ToUpperInvariant(), value.ToLowerInvariant() })
            .Distinct()
            .ToArray();

        var serials = Spellings(serialNumber is null ? [] : [serialNumber]);
        var codes = Spellings(identifiers);
        if (serials.Length == 0 && codes.Length == 0)
        {
            return [];
        }

        var filter = Builders<AssetRegistration>.Filter;
        var matchFilters = new List<FilterDefinition<AssetRegistration>>();
        if (serials.Length > 0)
        {
            matchFilters.Add(filter.In(asset => asset.BasicInformation.SerialNumber, serials));
        }

        if (codes.Length > 0)
        {
            matchFilters.Add(filter.In(asset => asset.BasicInformation.Barcode, codes));
            matchFilters.Add(filter.In(asset => asset.BasicInformation.QrCode, codes));
            matchFilters.Add(filter.In(asset => asset.BasicInformation.RfidTagId, codes));
            matchFilters.Add(filter.In(asset => asset.BasicInformation.NfcUid, codes));
        }

        return await Collection
            .Find(filter.And(
                filter.Eq(asset => asset.IsDeleted, false),
                filter.Ne(asset => asset.AssetRegistrationId, excludeAssetRegistrationId),
                filter.Or(matchFilters)))
            .Limit(10)
            .ToListAsync(cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, long>> CountByModelAsync(CancellationToken cancellationToken = default)
    {
        return CountByFieldAsync("$basic_information.model", cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, long>> CountByAssetTypeAsync(CancellationToken cancellationToken = default)
    {
        return CountByFieldAsync("$classification.asset_type", cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, long>> CountByFieldAsync(string field, CancellationToken cancellationToken)
    {
        var groups = await Collection.Aggregate()
            .Match(asset => !asset.IsDeleted)
            .Group(new BsonDocument
            {
                ["_id"] = field,
                ["count"] = new BsonDocument("$sum", 1)
            })
            .ToListAsync(cancellationToken);

        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (!group["_id"].IsString || string.IsNullOrWhiteSpace(group["_id"].AsString))
            {
                continue;
            }

            var name = group["_id"].AsString.Trim();
            counts[name] = counts.GetValueOrDefault(name) + group["count"].ToInt64();
        }

        return counts;
    }

    public async Task<long> CountForExportAsync(AssetExportQuery query, CancellationToken cancellationToken = default)
    {
        return await Collection.CountDocumentsAsync(ExportFilter(query), cancellationToken: cancellationToken);
    }

    private static FilterDefinition<AssetRegistration> ExportFilter(AssetExportQuery query)
    {
        var filters = new List<FilterDefinition<AssetRegistration>>
        {
            Builders<AssetRegistration>.Filter.Eq(asset => asset.IsDeleted, false)
        };

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(query.Search.Trim()), "i");
            filters.Add(Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.AssetName, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.AssetTag, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.BasicInformation.SerialNumber, pattern),
                Builders<AssetRegistration>.Filter.Regex(asset => asset.AssetRegistrationId, pattern)));
        }

        AddEquals(filters, asset => asset.Classification.Category, query.Category);
        AddEquals(filters, asset => asset.Classification.AssetType, query.AssetType);
        AddEquals(filters, asset => asset.BasicInformation.Status, query.Status);
        AddEquals(filters, asset => asset.Classification.Department, query.Department);
        AddEquals(filters, asset => asset.Classification.Criticality, query.Criticality);
        AddEquals(filters, asset => asset.BasicInformation.Condition, query.Condition);
        AddEquals(filters, asset => asset.PurchaseWarranty.Purchase.Manufacturer, query.Manufacturer);

        if (!string.IsNullOrWhiteSpace(query.LocationId))
        {
            var locationId = query.LocationId.Trim();
            filters.Add(Builders<AssetRegistration>.Filter.Or(
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.CountryId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.SiteId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.BuildingId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.FloorId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.ZoneId, locationId),
                Builders<AssetRegistration>.Filter.Eq(asset => asset.LocationAssignment.Location.RoomId, locationId)));
        }

        if (query.NextMaintenanceFrom is { } from)
        {
            filters.Add(Builders<AssetRegistration>.Filter.Gte(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, from.Date));
        }

        if (query.NextMaintenanceTo is { } to)
        {
            filters.Add(Builders<AssetRegistration>.Filter.Lt(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, to.Date.AddDays(1)));
        }

        return Builders<AssetRegistration>.Filter.And(filters);
    }

    private static void AddMaintenanceDue(List<FilterDefinition<AssetRegistration>> filters, string? maintenanceDue)
    {
        if (string.IsNullOrWhiteSpace(maintenanceDue))
        {
            return;
        }

        var filter = Builders<AssetRegistration>.Filter;
        var today = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);

        switch (maintenanceDue.Trim().ToLowerInvariant())
        {
            case AssetListMaintenanceDue.None:
                filters.Add(filter.Eq(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, null));
                break;
            case AssetListMaintenanceDue.Overdue:
                filters.Add(filter.Lt(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, today));
                break;
            case AssetListMaintenanceDue.Within30Days:
            case AssetListMaintenanceDue.Within90Days:
                var days = int.Parse(maintenanceDue.Trim());
                filters.Add(filter.Gte(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, today));
                filters.Add(filter.Lt(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate, today.AddDays(days + 1)));
                break;
        }
    }

    private static void AddEquals(
        List<FilterDefinition<AssetRegistration>> filters,
        System.Linq.Expressions.Expression<Func<AssetRegistration, string?>> field,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            filters.Add(Builders<AssetRegistration>.Filter.Eq(field, value.Trim()));
        }
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.AssetRegistrationId),
                new CreateIndexOptions { Name = "ix_asset_registration_asset_registration_id", Unique = true }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.BasicInformation.AssetTag),
                new CreateIndexOptions { Name = "ix_asset_registration_asset_tag" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.BasicInformation.SerialNumber),
                new CreateIndexOptions { Name = "ix_asset_registration_serial_number" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys
                    .Ascending(asset => asset.BasicInformation.Status)
                    .Descending(asset => asset.CreatedAt),
                new CreateIndexOptions { Name = "ix_asset_registration_status_created_at" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Descending(asset => asset.CreatedAt),
                new CreateIndexOptions { Name = "ix_asset_registration_created_at" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.BasicInformation.Barcode),
                new CreateIndexOptions { Name = "ix_asset_registration_barcode" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.BasicInformation.RfidTagId),
                new CreateIndexOptions { Name = "ix_asset_registration_rfid_tag_id" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.BasicInformation.NfcUid),
                new CreateIndexOptions { Name = "ix_asset_registration_nfc_uid" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys
                    .Ascending(asset => asset.Classification.Category)
                    .Ascending(asset => asset.Classification.SubCategory)
                    .Ascending(asset => asset.Classification.AssetType),
                new CreateIndexOptions { Name = "ix_asset_registration_category_sub_category_asset_type" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys
                    .Ascending(asset => asset.LocationAssignment.Location.BuildingId)
                    .Ascending(asset => asset.LocationAssignment.Location.FloorId)
                    .Ascending(asset => asset.LocationAssignment.Location.ZoneId),
                new CreateIndexOptions { Name = "ix_asset_registration_building_floor_zone" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.LocationAssignment.Assignment.AssignedToUserId),
                new CreateIndexOptions { Name = "ix_asset_registration_assigned_to_user_id" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.PurchaseWarranty.Purchase.PurchaseOrderNumber),
                new CreateIndexOptions { Name = "ix_asset_registration_purchase_order_number" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.PurchaseWarranty.Purchase.InvoiceNumber),
                new CreateIndexOptions { Name = "ix_asset_registration_invoice_number" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.PurchaseWarranty.Warranty.WarrantyEndDate),
                new CreateIndexOptions { Name = "ix_asset_registration_warranty_end_date" }),
            new CreateIndexModel<AssetRegistration>(
                Builders<AssetRegistration>.IndexKeys.Ascending(asset => asset.AdditionalInformation.Operational.NextMaintenanceDate),
                new CreateIndexOptions { Name = "ix_asset_registration_next_maintenance_date" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
