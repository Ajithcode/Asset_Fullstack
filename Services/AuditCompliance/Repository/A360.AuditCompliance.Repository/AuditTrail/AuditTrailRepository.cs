using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace A360.AuditCompliance.Repository.AuditTrail;

/// <param name="Actor">Only this user's events.</param>
/// <param name="From">UTC, included.</param>
/// <param name="Until">UTC, not included.</param>
/// <param name="Group">change, access, login or system.</param>
/// <param name="Ids">Only these events (record ids).</param>
public sealed record TrailQuery(
    string? ClientId, string? Actor = null, DateTime? From = null, DateTime? Until = null, string? Group = null, string? Module = null, string? Action = null, string? User = null,
    string? Search = null, IReadOnlyCollection<string>? Ids = null);

/// <summary>An event of the shared log with the words the Audit Trail screen uses for it.</summary>
public sealed record TrailEvent(EventLog Event, string Module, string Action, string? User, string Kind, string Group);

public sealed record TrailCount(string? Module, string? Action, string? User, string? Kind, string? Day, int Count);

/// <summary>
/// Reads the event log every service writes to; never changes it. The screen's module, action, type and tab aren't stored but worked out
/// in the query, so filters, counts and rows always agree.
/// </summary>
public sealed class AuditTrailRepository(IMongoDatabase database)
{
    public const string SystemUser = "System";
    private const string Computed = "trail";

    public static readonly string[] Dimensions = ["module", "action", "user", "kind", "day"];

    private static readonly string[] SignIn =
    [
        EventAction.LoggedIn, EventAction.LoggedOut, EventAction.LoginFailed, EventAction.LoginBlocked, EventAction.OtpSent, EventAction.OtpSendFailed, EventAction.OtpFailed, EventAction.OtpLocked,
        EventAction.TotpSetupStarted, EventAction.TotpEnabled, EventAction.TokenRefreshed, EventAction.TokenRefreshFailed, EventAction.TokenReuseDetected
    ];

    private static readonly string[] AccessRecords = ["User", "SystemUser", "Role", "UserProfile", "UserRole", "Permission", "ModuleAccess", "AccessPolicy"];

    private readonly IMongoCollection<BsonDocument> _events = database.GetCollection<BsonDocument>(EventLogRepository.CollectionName);

    /// <summary>Newest first.</summary>
    public async Task<List<TrailEvent>> ListAsync(TrailQuery query, int skip, int take, CancellationToken cancellationToken = default)
    {
        // Sorted before anything is worked out, so that the index on created_at gives the order.
        List<BsonDocument> stages = [new("$match", Stored(query)), new("$sort", new BsonDocument("created_at", -1)), .. Classified(), new("$match", Worked(query)), new("$skip", skip), new("$limit", take)];
        return [.. (await RunAsync(stages, cancellationToken)).Select(Read)];
    }

    /// <summary>How many events there are per combination of the dimensions asked for; one line with the total when none are.</summary>
    /// <param name="zone">IANA name of the zone that decides which day an event is on.</param>
    public async Task<List<TrailCount>> CountAsync(TrailQuery query, string zone, IReadOnlyCollection<string> by, CancellationToken cancellationToken = default)
    {
        var key = new BsonDocument(by.Select(d => new BsonElement(d, d == "day"
            ? new BsonDocument("$dateToString", new BsonDocument { { "format", "%Y-%m-%d" }, { "date", "$created_at" }, { "timezone", zone } })
            : $"${Computed}.{d}")));
        List<BsonDocument> stages = [new("$match", Stored(query)), .. Classified(), new("$match", Worked(query)), new("$group", new BsonDocument { { "_id", key }, { "n", new BsonDocument("$sum", 1) } })];
        return [.. (await RunAsync(stages, cancellationToken)).Select(d =>
        {
            var id = d["_id"].AsBsonDocument;
            return new TrailCount(Text(id, "module"), Text(id, "action"), Text(id, "user"), Text(id, "kind"), Text(id, "day"), d["n"].ToInt32());
        })];
    }

    private async Task<List<BsonDocument>> RunAsync(List<BsonDocument> stages, CancellationToken cancellationToken)
    {
        using var cursor = await _events.AggregateAsync(PipelineDefinition<BsonDocument, BsonDocument>.Create(stages), new AggregateOptions { AllowDiskUse = true }, cancellationToken);
        return await cursor.ToListAsync(cancellationToken);
    }

    private static TrailEvent Read(BsonDocument document)
    {
        var trail = document[Computed].AsBsonDocument;
        document.Remove(Computed);
        return new TrailEvent(BsonSerializer.Deserialize<EventLog>(document), Text(trail, "module")!, Text(trail, "action")!, Text(trail, "user"), Text(trail, "kind")!, Text(trail, "group")!);
    }

    private static string? Text(BsonDocument document, string name) => document.TryGetValue(name, out var value) && value.IsString ? value.AsString : null;

    /// <summary>The conditions on what is stored.</summary>
    private static BsonDocument Stored(TrailQuery query)
    {
        var match = new BsonDocument("is_deleted", new BsonDocument("$ne", true));
        if (!string.IsNullOrWhiteSpace(query.ClientId)) match["client_id"] = new BsonDocument("$in", new BsonArray { query.ClientId, BsonNull.Value });
        if (query.Actor is not null) match["performed_by"] = query.Actor;
        if (query.Ids is not null) match["_id"] = new BsonDocument("$in", new BsonArray(query.Ids.Select(ObjectId.Parse)));
        var time = new BsonDocument();
        if (query.From is { } from) time["$gte"] = from;
        if (query.Until is { } until) time["$lt"] = until;
        if (time.ElementCount > 0) match["created_at"] = time;
        return match;
    }

    /// <summary>The conditions on what is worked out, and the search, which looks at both.</summary>
    private static BsonDocument Worked(TrailQuery query)
    {
        var match = new BsonDocument();
        if (query.Group is not null) match[$"{Computed}.group"] = query.Group;
        if (query.Module is not null) match[$"{Computed}.module"] = Exactly(query.Module);
        if (query.Action is not null) match[$"{Computed}.action"] = Exactly(query.Action);
        if (query.User is not null) match[$"{Computed}.user"] = Exactly(query.User);
        if (query.Search is { } search)
        {
            var pattern = new BsonRegularExpression(Regex.Escape(search), "i");
            var any = new BsonArray(new[] { "entity_name", "entity_id", "entity_type", "details", "reason", $"{Computed}.user", $"{Computed}.module", $"{Computed}.action" }.Select(f => new BsonDocument(f, pattern)));
            if (TrailNumber.EndOf(search) is { } end) any.Add(new BsonDocument("$expr", EndsWith(end)));
            match["$or"] = any;
        }

        return match;

        static BsonRegularExpression Exactly(string value) => new("^" + Regex.Escape(value) + "$", "i");
    }

    private static BsonDocument EndsWith(string end) => new("$regexMatch", new BsonDocument { { "input", new BsonDocument("$toString", "$_id") }, { "regex", end + "$" } });

    private static BsonDocument[] Classified()
    {
        static BsonDocument In(BsonValue value, params string[] list) => new("$in", new BsonArray { value, new BsonArray(list) });
        static BsonDocument Matches(string field, string regex) => new("$regexMatch", new BsonDocument { { "input", Or(field) }, { "regex", regex } });
        static BsonDocument Or(string field) => new("$ifNull", new BsonArray { "$" + field, "" });
        static BsonDocument And(params BsonValue[] all) => new("$and", new BsonArray(all));
        static BsonDocument Is(BsonValue value, string wanted) => new("$eq", new BsonArray { value, wanted });
        static BsonDocument Switch(BsonValue otherwise, params (BsonValue When, BsonValue Then)[] cases) => new("$switch", new BsonDocument
        {
            { "branches", new BsonArray(cases.Select(c => new BsonDocument { { "case", c.When }, { "then", c.Then } })) }, { "default", otherwise }
        });
        static BsonDocument Set(params (string Name, BsonValue Value)[] fields) => new("$addFields", new BsonDocument(fields.Select(f => new BsonElement($"{Computed}.{f.Name}", f.Value))));

        var action = Or("action");
        var signIn = In(action, SignIn);
        // Nobody signed in and no request: written by a job of the service itself.
        var byItself = new BsonDocument("$or", new BsonArray
        {
            Is("$performed_by", SystemUser),
            And(Is(Or("performed_by"), ""), Is(Or("ip_address"), ""), Is(Or("user_agent"), ""), new BsonDocument("$not", new BsonArray { signIn }))
        });
        var system = Is($"${Computed}.user", SystemUser);
        return
        [
            Set(("user", Switch(new BsonDocument("$cond", new BsonArray { Is(Or("performed_by"), ""), BsonNull.Value, "$performed_by" }), (byItself, SystemUser)))),
            Set(
                ("module", Switch(
                    // Modules the screen has no name for (Movement & Custody, Financial, ...) keep their own.
                    new BsonDocument("$cond", new BsonArray { system, "System", new BsonDocument("$cond", new BsonArray { Is(Or("module"), ""), Or("service_name"), "$module" }) }),
                    (new BsonDocument("$or", new BsonArray { signIn, In(Or("entity_type"), AccessRecords), Is("$service_name", "UserAccount") }), "User & Access"),
                    (new BsonDocument("$or", new BsonArray { In(Or("category"), AuditCategory.Configuration, AuditCategory.Integrations), In(Or("service_name"), "Administration", "MasterDataManagement") }), "Configuration"),
                    (Matches("entity_type", "Permit"), "Permit"),
                    (new BsonDocument("$or", new BsonArray { Is("$service_name", "Inspection"), Matches("entity_type", "^ComplianceInspection") }), "Inspection"),
                    (Is("$service_name", "AuditCompliance"), "Compliance"),
                    (Is("$service_name", "Asset"), "Asset"),
                    (Is("$service_name", "Maintenance"), "Maintenance"),
                    (Is("$service_name", "Inventory"), "Inventory"))),
                ("action", Switch(action, // Rejected, Submitted, ... stay what they are
                    (In(action, EventAction.LoginFailed, EventAction.LoginBlocked, EventAction.OtpFailed, EventAction.OtpLocked), "Failed Login"),
                    (Is(action, EventAction.LoggedIn), "Login"),
                    (Is(action, EventAction.LoggedOut), "Logout"),
                    (system, "Auto"),
                    (Is(action, EventAction.Created), "Create"),
                    (Is(action, EventAction.Updated), "Update"),
                    (Is(action, EventAction.Deleted), "Delete"),
                    (Is(action, EventAction.Approved), "Approve"),
                    (In(action, "Completed", "Closed"), "Complete"),
                    (Is(action, EventAction.Viewed), "View"),
                    (Is(action, EventAction.Exported), "Export"))),
                ("group", Switch("change", (signIn, "login"), (system, "system"), (In(action, EventAction.Viewed, EventAction.Exported), "access")))),
            Set(("kind", Switch("user", (new BsonDocument("$or", new BsonArray { Is($"${Computed}.module", "User & Access"), Is("$category", AuditCategory.Security) }), "security"), (system, "system"))))
        ];
    }
}

/// <summary>The event ID people see, e.g. "AUD-2026-9F03C1": the log doesn't number its events, so it is the end of the record id.</summary>
public static partial class TrailNumber
{
    public static string Of(string id, int year) => $"AUD-{year}-{id[^6..].ToUpperInvariant()}";

    /// <summary>The end of the record id an event ID stands for; null when the text isn't one.</summary>
    public static string? EndOf(string text) => Pattern().Match(text.Trim()) is { Success: true } match ? match.Groups[1].Value.ToLowerInvariant() : null;

    [GeneratedRegex("^AUD-[0-9]{4}-([0-9A-F]{6})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
