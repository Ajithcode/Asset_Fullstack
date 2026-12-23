using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.IssueExceptionEngine;

/// <summary>A signed-in caller: their user and their Shared Platform Services actions.</summary>
public sealed class IssueActor(string userName, bool fullAccess, params string[] actions) : ICurrentUserAccessor, ICallerAccessProvider
{
    public string UserName { get; } = userName;

    public CurrentUser? GetCurrentUser() => new(null, UserName, UserName, "c1", "t1");

    public Task<CallerAccess?> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<CallerAccess?>(new CallerAccess($"{UserName}@a360.test", fullAccess,
            [new ModuleAccess(PlatformAccess.PermissionModule, [.. actions])]));
}

public sealed class NullEventLogger : IEventLogger
{
    public Task LogAsync(string entityType, string entityId, string entityName, string action, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task LogDetailedAsync(string entityType, string entityId, string entityName, string action, string? details, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task LogAsync(string entityType, string entityId, string entityName, string action, EventActor performedBy, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>The Issue &amp; Exception Engine over a fresh database, called the way the HTTP routes call it.</summary>
public sealed class IssueEngineHarness
{
    public required IMongoDatabase Database { get; init; }
    public required IssueRecordRepository Records { get; init; }
    public required IssueInvestigationRepository Investigations { get; init; }
    public required IssueRootCauseRepository RootCauses { get; init; }
    public required IssueCapaRepository Capas { get; init; }
    public required IssueNumbers Numbers { get; init; }
    public required IssuePeople People { get; init; }
    public IssueExceptionEngineSettings Settings { get; } = new();
    public IssueNotifier Notifier => new(new MongoOutbox(Database, "SharedPlatform"), Settings);
    public IssueEscalationService Escalation => new(Records, Notifier, Settings);

    public async Task<List<NotificationEvent>> InAppAsync() =>
        (await Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == PlatformNotifications.MessageType).ToListAsync())
        .Select(m => m.PayloadAs<NotificationEvent>()).ToList();
    public IEventLogger Log { get; } = new NullEventLogger();

    public static readonly IssueActor Admin = new("admin", true);
    public static readonly IssueActor Tech = new("tech", false);        // assignee, no permissions
    public static readonly IssueActor Isha = new("isha", false);
    public static readonly IssueActor Stranger = new("stranger", false);

    public static async Task<IssueEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertManyAsync(
            new[] { ("admin", "Demo Admin"), ("tech", "Ravi Tech"), ("isha", "Isha Verma K"), ("stranger", "Some One") }
                .Select(u => new BsonDocument { ["user_id"] = u.Item1, ["username"] = u.Item1, ["name"] = u.Item2, ["email"] = $"{u.Item1}@a360.test", ["status"] = "Active" }));
        var harness = new IssueEngineHarness
        {
            Database = database, Records = new IssueRecordRepository(database), Investigations = new IssueInvestigationRepository(database),
            RootCauses = new IssueRootCauseRepository(database), Capas = new IssueCapaRepository(database),
            Numbers = new IssueNumbers(new NumberingService(database, new MongoSequenceGenerator(database))), People = new IssuePeople(new PlatformUsers(database))
        };
        await harness.Records.CreateIndexesAsync();
        await harness.Investigations.CreateIndexesAsync();
        await harness.RootCauses.CreateIndexesAsync();
        await harness.Capas.CreateIndexesAsync();
        await database.CreateCollectionAsync(MongoSequenceGenerator.CollectionName);
        await database.CreateCollectionAsync(MongoOutbox.CollectionName);
        return harness;
    }

    public static HttpContext Http => new DefaultHttpContext();

    // Incident / Defect / Issue
    public Task<IResult> ReportAsync(IssueActor a, SaveIssueRecordRequest r) => IssueRecordEndpoints.CreateAsync(r, Http, Records, Numbers, People, Settings, Notifier, a, a, Log, default);
    public Task<IResult> UpdateRecordAsync(IssueActor a, string id, SaveIssueRecordRequest r) =>
        IssueRecordEndpoints.UpdateAsync(id, r, Http, Records, Investigations, RootCauses, Capas, People, Settings, Notifier, a, a, Log, default);
    public Task<IResult> DeleteRecordAsync(IssueActor a, string id) => IssueRecordEndpoints.DeleteAsync(id, Http, Records, Investigations, RootCauses, Capas, a, a, Log, default);
    public Task<IResult> GetRecordAsync(IssueActor a, string id) => IssueRecordEndpoints.GetAsync(id, Http, Records, Investigations, RootCauses, Capas, Settings, a, a, default);
    public Task<IResult> RecordsAsync(IssueActor a, string? type = null, string? status = null, string? search = null) =>
        IssueRecordEndpoints.SearchAsync(type, null, null, status, null, null, search, 1, 10, Http, Records, Settings, a, a, default);
    public Task<IResult> RecordCardsAsync(IssueActor a, string? type = null) => IssueRecordEndpoints.CardsAsync(type, Http, Records, a, a, default);
    public Task<IResult> ReopenAsync(IssueActor a, string id, string? reason) => IssueRecordEndpoints.ReopenAsync(id, new ReasonRequest(reason), Http, Records, Settings, a, a, Log, default);

    // Investigation
    public Task<IResult> InvestigateAsync(IssueActor a, SaveIssueInvestigationRequest r) =>
        IssueInvestigationEndpoints.CreateAsync(r, Http, Records, Investigations, People, Settings, a, a, Log, default);
    public Task<IResult> UpdateInvestigationAsync(IssueActor a, string id, SaveIssueInvestigationRequest r) =>
        IssueInvestigationEndpoints.UpdateAsync(id, r, Http, Records, Investigations, People, Settings, a, a, Log, default);

    // RCA
    public Task<IResult> RcaAsync(IssueActor a, SaveIssueRootCauseRequest r) => IssueRootCauseEndpoints.CreateAsync(r, Http, Records, RootCauses, Capas, People, a, a, Log, default);
    public Task<IResult> UpdateRcaAsync(IssueActor a, string id, SaveIssueRootCauseRequest r) =>
        IssueRootCauseEndpoints.UpdateAsync(id, r, Http, Records, RootCauses, Capas, People, a, a, Log, default);

    public Task<IssueBoardRow> RowAsync(IssueActor a, string id) => BoardAsync(a).ContinueWith(b => b.Result.Items.Single(i => i.Record.Id == id));
    public async Task<IssueBoard> BoardAsync(IssueActor a, DateTimeOffset? from = null, int? pageSize = null, int? page = null, string? id = null) =>
        Value<IssueBoard>(await IssueBoardEndpoints.BoardAsync(id, from, null, page, pageSize, Http, Records, Investigations, RootCauses, Capas, Settings, a, a, default));

    // CAPA
    public Task<IResult> AddTaskAsync(IssueActor a, string id, string? label, string? owner = null) =>
        IssueCapaEndpoints.AddTaskAsync(id, new AddIssueCapaTaskRequest(label, owner), Http, Records, Capas, People, a, a, default);
    public Task<IResult> SetTaskAsync(IssueActor a, string id, string taskId, bool done) =>
        IssueCapaEndpoints.SetTaskAsync(id, taskId, new SetIssueCapaTaskRequest(done), Http, Records, Capas, a, a, default);
    public Task<IResult> CapaAsync(IssueActor a, SaveIssueCapaRequest r) => IssueCapaEndpoints.CreateAsync(r, Http, Records, RootCauses, Capas, People, a, a, Log, default);
    public Task<IResult> UpdateCapaAsync(IssueActor a, string id, SaveIssueCapaRequest r) =>
        IssueCapaEndpoints.UpdateAsync(id, r, Http, Records, RootCauses, Capas, People, a, a, Log, default);
    public Task<IResult> CompleteCapaAsync(IssueActor a, string id, string? notes) =>
        IssueCapaEndpoints.CompleteAsync(id, new CompleteIssueCapaRequest(notes), Http, Records, RootCauses, Capas, People, a, a, Log, default);

    // Closure
    public Task<IResult> SaveClosureAsync(IssueActor a, string id, SaveIssueClosureRequest r) =>
        IssueClosureEndpoints.SaveAsync(id, r, Http, Records, Investigations, RootCauses, Capas, People, Settings, a, a, Log, default);
    public Task<IResult> DecideAsync(IssueActor a, string id, bool approve, string? comment = null, string? role = null) =>
        IssueClosureEndpoints.DecideAsync(id, approve, new IssueClosureDecisionRequest(comment, role), Http, Records, Investigations, RootCauses, Capas, Settings, a, a, Log, default);
    public Task<IResult> CloseAsync(IssueActor a, string id) => IssueClosureEndpoints.CloseAsync(id, Http, Records, Investigations, RootCauses, Capas, Settings, a, a, Log, default);
    public Task<IResult> ClosuresAsync(IssueActor a, string? view = null) =>
        IssueClosureEndpoints.SearchAsync(view, null, null, null, 1, 10, Http, Records, Capas, Settings, a, a, default);
    public Task<IResult> ClosureCardsAsync(IssueActor a) => IssueClosureEndpoints.CardsAsync(Http, Records, Capas, Settings, a, a, default);

    public Task<IResult> AttachAsync(IssueActor a, string id, string? file, string? url, string? source = null) =>
        IssueRecordEndpoints.AddAttachmentAsync(id, new AddIssueAttachmentRequest(null, file, url, 10, null, source), Http, Records, a, a, default);
    public Task<IResult> DetachAsync(IssueActor a, string id, string attachmentId) =>
        IssueRecordEndpoints.RemoveAttachmentAsync(id, attachmentId, Http, Records, a, a, default);

    public static SaveIssueRecordRequest Change(string? status = null, string? priority = null, string? assignedTo = null) => new(null, null, null, priority, assignedTo, null, Status: status);

    public static SaveIssueRecordRequest Incident(string title = "Compressor stopped unexpectedly", string type = "Incident", string priority = "High") =>
        new(type, "Equipment", title, priority, "tech", "AST-0011 (UPS 100 kVA)", Location: "Plant 1");

    // Reading results
    public static int StatusOf(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;

    public static T Value<T>(IResult result)
    {
        Assert.True(StatusOf(result) is >= 200 and < 300, $"Expected success, got {StatusOf(result)}: {Describe(result)}");
        return Assert.IsType<T>(((IValueHttpResult)result).Value);
    }

    public static IDictionary<string, string[]> Errors(IResult result)
    {
        Assert.Equal(400, StatusOf(result));
        return Assert.IsType<HttpValidationProblemDetails>(Assert.IsType<ProblemHttpResult>(result).ProblemDetails).Errors;
    }

    public static string Describe(IResult result) => result switch
    {
        ProblemHttpResult { ProblemDetails: HttpValidationProblemDetails v } => string.Join("; ", v.Errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}")),
        IValueHttpResult { Value: { } value } => System.Text.Json.JsonSerializer.Serialize(value),
        _ => result.GetType().Name
    };
}
