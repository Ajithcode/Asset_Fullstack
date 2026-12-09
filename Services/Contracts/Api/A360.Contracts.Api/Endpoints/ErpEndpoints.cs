using A360.Contracts.Api.Erp;
using A360.Domain.Erp;
using A360.Repository.Outbox;
using A360.Security;
using MongoDB.Driver;

namespace A360.Contracts.Api.Endpoints;

public sealed record ErpOutboxItem(string Id, string EventType, string? AssetId, string Status, int Attempts, DateTime NextAttemptAt, string? LastError, DateTime CreatedAt);

/// <summary>
/// The ERP connection: other modules post their events here (service token only), queued for the ERP with retries;
/// people can see what is waiting or failed and send a failed event again.
/// </summary>
public static class ErpEndpoints
{
    public static RouteGroupBuilder MapErpEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/erp").WithTags("Erp");
        group.MapPost("/events", ReceiveAsync).WithName("ReceiveErpEvent");
        group.MapGet("/status", (ErpSettings settings) => Results.Ok(new
        {
            settings.Enabled,
            Configured = !string.IsNullOrWhiteSpace(settings.BaseUrl),
            CostCenterSync = settings.CanSync
        })).WithName("GetErpStatus");
        group.MapGet("/outbox", GetOutboxAsync).WithName("GetErpOutbox");
        group.MapPost("/outbox/{id}/retry", RetryAsync).WithName("RetryErpEvent");
        return group;
    }

    private static async Task<IResult> ReceiveAsync(ErpEvent? erpEvent, HttpContext context, ErpGateway erp, CancellationToken cancellationToken)
    {
        if (context.User.FindFirst(A360ClaimTypes.Service) is null)
        {
            return Results.Json(new { message = "Only other Asset360 services may post ERP events." }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (erpEvent is null || string.IsNullOrWhiteSpace(erpEvent.EventId) || string.IsNullOrWhiteSpace(erpEvent.EventType))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["EventId"] = ["EventId and EventType are required"] });
        }

        await erp.QueueAsync(erpEvent with { Data = erpEvent.Data ?? [] }, cancellationToken);
        return Results.Accepted(value: new { erpEvent.EventId });
    }

    private static async Task<IResult> GetOutboxAsync(string? status, IMongoDatabase database, CancellationToken cancellationToken)
    {
        var filter = Builders<OutboxMessage>.Filter;
        var query = filter.Eq(m => m.Type, ErpGateway.MessageType);
        if (!string.IsNullOrWhiteSpace(status)) query &= filter.Eq(m => m.Status, status.Trim());
        var messages = await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName)
            .Find(query).SortByDescending(m => m.CreatedAt).Limit(500).ToListAsync(cancellationToken);
        return Results.Ok(messages.Select(message =>
        {
            var payload = message.PayloadAs<ErpEvent>();
            return new ErpOutboxItem(message.Id, payload.EventType, payload.AssetId, message.Status, message.Attempts, message.NextAttemptAt,
                message.LastError, message.CreatedAt);
        }));
    }

    private static async Task<IResult> RetryAsync(string id, IMongoDatabase database, CancellationToken cancellationToken)
    {
        var result = await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).UpdateOneAsync(
            Builders<OutboxMessage>.Filter.Eq(m => m.Id, id) & Builders<OutboxMessage>.Filter.Eq(m => m.Type, ErpGateway.MessageType)
            & Builders<OutboxMessage>.Filter.Eq(m => m.Status, OutboxStatus.Failed),
            Builders<OutboxMessage>.Update.Set(m => m.Status, OutboxStatus.Pending).Set(m => m.Attempts, 0).Set(m => m.NextAttemptAt, DateTime.UtcNow),
            cancellationToken: cancellationToken);
        return result.ModifiedCount == 0 ? Results.NotFound(new { message = "No failed ERP event with this id." }) : Results.NoContent();
    }
}
