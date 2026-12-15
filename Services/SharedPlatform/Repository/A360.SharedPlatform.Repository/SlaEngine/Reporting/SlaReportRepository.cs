using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.Reporting;

/// <summary>Which clocks a report covers: those started in [From, To), narrowed by module, record type, SLA and target.</summary>
public sealed record SlaReportQuery(
    string? ClientId,
    DateTime From,
    DateTime To,
    string GroupBy,
    string? SourceModule = null,
    string? RecordType = null,
    string? DefinitionCode = null,
    string? TargetKey = null);

/// <summary>Breach alerts in one group: how many, how many still open, excluded, and how long acknowledging took.</summary>
public sealed record SlaBreachReportRow(string Group, string? Label, int Breaches, int Warnings, int Unresolved, int Excluded, double? AverageMinutesToAcknowledge);

/// <summary>Compliance figures, computed in the database over the clocks' timers (read-only).</summary>
public sealed class SlaReportRepository(IMongoDatabase database)
{
    private IMongoCollection<BsonDocument> Trackers => database.GetCollection<BsonDocument>(SlaTrackerRepository.CollectionName);

    private IMongoCollection<BsonDocument> Breaches => database.GetCollection<BsonDocument>(SlaBreachRepository.CollectionName);

    public async Task<IReadOnlyList<SlaComplianceRow>> ComplianceAsync(SlaReportQuery query, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument { { "is_deleted", false }, { "started_at", new BsonDocument { { "$gte", query.From }, { "$lt", query.To } } } };
        if (!string.IsNullOrWhiteSpace(query.ClientId)) match["client_id"] = query.ClientId;
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) match["source_module"] = MongoText.Exactly(query.SourceModule);
        if (!string.IsNullOrWhiteSpace(query.RecordType)) match["record_type"] = MongoText.Exactly(query.RecordType);
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) match["definition_code"] = MongoText.Exactly(query.DefinitionCode);

        var timerMatch = new BsonDocument("timers.outcome", new BsonDocument("$ne", "Cancelled"));
        if (!string.IsNullOrWhiteSpace(query.TargetKey)) timerMatch["timers.key"] = MongoText.Exactly(query.TargetKey);

        var (group, label) = Group(query.GroupBy, "started_at");
        var outcome = "$timers.outcome";
        var excluded = new BsonDocument("$eq", new BsonArray { "$timers.excluded", true });
        BsonDocument Count(BsonValue condition) => new("$sum", new BsonDocument("$cond", new BsonArray { condition, 1, 0 }));

        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$unwind", "$timers"),
            new BsonDocument("$match", timerMatch),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", group },
                { "label", new BsonDocument("$first", label) },
                { "total", new BsonDocument("$sum", 1) },
                { "met", Count(new BsonDocument("$or", new BsonArray
                    {
                        new BsonDocument("$eq", new BsonArray { outcome, "Met" }),
                        new BsonDocument("$and", new BsonArray { new BsonDocument("$eq", new BsonArray { outcome, "Breached" }), excluded })
                    })) },
                { "breached", Count(new BsonDocument("$and", new BsonArray
                    {
                        new BsonDocument("$eq", new BsonArray { outcome, "Breached" }), new BsonDocument("$ne", new BsonArray { "$timers.excluded", true })
                    })) },
                { "pending", Count(new BsonDocument("$eq", new BsonArray { outcome, "Pending" })) },
                { "excluded", Count(excluded) },
                { "avg_elapsed", new BsonDocument("$avg", "$timers.elapsed_minutes") },
                { "avg_paused", new BsonDocument("$avg", "$timers.paused_minutes") }
            }),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        };

        var rows = await Trackers.Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(row =>
        {
            var met = row["met"].ToInt32();
            var breached = row["breached"].ToInt32();
            return new SlaComplianceRow(
                Text(row["_id"]) ?? "(none)", Text(row["label"]), row["total"].ToInt32(), met, breached, row["pending"].ToInt32(), row["excluded"].ToInt32(),
                met + breached == 0 ? null : Math.Round(100.0 * met / (met + breached), 1),
                Number(row["avg_elapsed"]), Number(row["avg_paused"]));
        }).ToList();
    }

    /// <summary>Breach alerts raised in [From, To), grouped like compliance (by the time they were raised).</summary>
    public async Task<IReadOnlyList<SlaBreachReportRow>> BreachesAsync(SlaReportQuery query, CancellationToken cancellationToken = default)
    {
        var match = new BsonDocument { { "is_deleted", false }, { "raised_at", new BsonDocument { { "$gte", query.From }, { "$lt", query.To } } } };
        if (!string.IsNullOrWhiteSpace(query.ClientId)) match["client_id"] = query.ClientId;
        if (!string.IsNullOrWhiteSpace(query.SourceModule)) match["source_module"] = MongoText.Exactly(query.SourceModule);
        if (!string.IsNullOrWhiteSpace(query.RecordType)) match["record_type"] = MongoText.Exactly(query.RecordType);
        if (!string.IsNullOrWhiteSpace(query.DefinitionCode)) match["definition_code"] = MongoText.Exactly(query.DefinitionCode);
        if (!string.IsNullOrWhiteSpace(query.TargetKey)) match["target_key"] = MongoText.Exactly(query.TargetKey);

        var (group, label) = Group(query.GroupBy, "raised_at", timerPrefix: "");
        BsonDocument Count(BsonValue condition) => new("$sum", new BsonDocument("$cond", new BsonArray { condition, 1, 0 }));

        var pipeline = new[]
        {
            new BsonDocument("$match", match),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", group },
                { "label", new BsonDocument("$first", label) },
                { "breaches", Count(new BsonDocument("$eq", new BsonArray { "$kind", "Breached" })) },
                { "warnings", Count(new BsonDocument("$eq", new BsonArray { "$kind", "AtRisk" })) },
                { "unresolved", Count(new BsonDocument("$ne", new BsonArray { "$status", "Resolved" })) },
                { "excluded", Count(new BsonDocument("$eq", new BsonArray { "$excluded", true })) },
                { "avg_ack", new BsonDocument("$avg", new BsonDocument("$cond", new BsonArray
                    {
                        new BsonDocument("$gt", new BsonArray { "$acknowledged_at", BsonNull.Value }),
                        new BsonDocument("$divide", new BsonArray { new BsonDocument("$subtract", new BsonArray { "$acknowledged_at", "$raised_at" }), 60000 }),
                        BsonNull.Value
                    })) }
            }),
            new BsonDocument("$sort", new BsonDocument("_id", 1))
        };

        var rows = await Breaches.Aggregate<BsonDocument>(pipeline, cancellationToken: cancellationToken).ToListAsync(cancellationToken);
        return rows.Select(row => new SlaBreachReportRow(
            Text(row["_id"]) ?? "(none)", Text(row["label"]), row["breaches"].ToInt32(), row["warnings"].ToInt32(), row["unresolved"].ToInt32(),
            row["excluded"].ToInt32(), Number(row["avg_ack"]))).ToList();
    }

    /// <summary>The group key and its label: tracker fields, or (for breaches, no "timers." prefix) the alert's own fields.</summary>
    private static (BsonValue Group, BsonValue Label) Group(string groupBy, string dateField, string timerPrefix = "timers.")
    {
        BsonValue Date(string format) => new BsonDocument("$dateToString", new BsonDocument { { "format", format }, { "date", "$" + dateField } });
        var targetKey = "$" + timerPrefix + (timerPrefix.Length > 0 ? "key" : "target_key");
        var targetName = "$" + timerPrefix + (timerPrefix.Length > 0 ? "name" : "target_name");
        return groupBy switch
        {
            SlaReportGroups.Overall => ("all", "All"),
            SlaReportGroups.Module => ("$source_module", "$source_module"),
            SlaReportGroups.Target => (targetKey, targetName),
            SlaReportGroups.RecordType => ("$record_type", "$record_type"),
            SlaReportGroups.Service => (IfNull("$business_service", "$source_module"), IfNull("$business_service", "$source_module")),
            SlaReportGroups.Priority => (IfNull("$priority_level", "(none)"), IfNull("$priority_level", "(none)")),
            SlaReportGroups.Day => (Date("%Y-%m-%d"), Date("%Y-%m-%d")),
            SlaReportGroups.Week => (Date("%G-W%V"), Date("%G-W%V")),
            SlaReportGroups.Month => (Date("%Y-%m"), Date("%Y-%m")),
            _ => ("$definition_code", "$definition_name")
        };
    }

    private static BsonValue IfNull(string field, BsonValue otherwise) => new BsonDocument("$ifNull", new BsonArray { field, otherwise });

    private static string? Text(BsonValue value) => value.IsString ? value.AsString : value.IsBsonNull ? null : value.ToString();

    private static double? Number(BsonValue value) => value.IsNumeric ? Math.Round(value.ToDouble(), 1) : null;
}
