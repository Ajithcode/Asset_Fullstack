using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IntegrationEngine.Apis;

public sealed record SaveIntegrationApiKeyRequest(string? Name, string? SystemId, List<string>? JobCodes, List<string>? AllowedIps, DateTime? ExpiresAt);

public sealed record RevokeIntegrationApiKeyRequest(string? Reason);

/// <summary>A key as shown: never the key itself or its hash.</summary>
public sealed record IntegrationApiKeyView(
    string Id, string Name, string? SystemId, string? SystemCode, string KeyPrefix, DateTime IssuedAt, DateTime? ExpiresAt, List<string> JobCodes, List<string> AllowedIps,
    DateTime? LastUsedAt, string? LastUsedIp, long Uses, string? Status, DateTime? RevokedAt, string? RevokedBy, string? RevokeReason, string? CreatedBy)
{
    public static IntegrationApiKeyView From(IntegrationApiKey k) => new(
        k.Id, k.Name, k.SystemId, k.SystemCode, k.KeyPrefix, k.IssuedAt, k.ExpiresAt, k.JobCodes, k.AllowedIps, k.LastUsedAt, k.LastUsedIp, k.Uses, k.Status,
        k.RevokedAt, k.RevokedBy, k.RevokeReason, k.CreatedBy);
}

/// <summary>A new or rotated key: the only time it is shown.</summary>
public sealed record IntegrationApiKeyIssued(IntegrationApiKeyView ApiKey, string Key, string Header, string InboundPath);

/// <summary>
/// APIs › Inbound keys: keys outside systems use to push records to inbound sync jobs (no sign-in), limited to given jobs,
/// optionally to given IP addresses, until they expire or are revoked. Needs the Shared Platform Services permissions.
/// </summary>
public static class IntegrationApiKeyEndpoints
{
    private const string Entity = "IntegrationApiKey";

    public static void MapIntegrationApiKeyEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/integration-engine/api-keys").WithTags("Integration Engine · APIs");
        group.MapGet("", SearchAsync).WithName("GetIntegrationApiKeys");
        group.MapGet("/{id}", GetAsync).WithName("GetIntegrationApiKey");
        group.MapPost("", CreateAsync).WithName("CreateIntegrationApiKey");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIntegrationApiKey");
        group.MapPost("/{id}/rotate", RotateAsync).WithName("RotateIntegrationApiKey");
        group.MapPost("/{id}/revoke", RevokeAsync).WithName("RevokeIntegrationApiKey");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? systemId, HttpContext context, IntegrationApiKeyRepository keys, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await keys.SearchAsync(caller.ClientId, status, systemId, cancellationToken)).Select(IntegrationApiKeyView.From)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IntegrationApiKeyRepository keys, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await keys.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } key ? Results.Ok(IntegrationApiKeyView.From(key)) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveIntegrationApiKeyRequest request, HttpContext context, IntegrationApiKeyRepository keys, IntegrationSystemRepository systems, SyncJobRepository jobs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var secret = IntegrationKeys.NewKey();
            var key = new IntegrationApiKey
            {
                Status = IntegrationApiKeyStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name, KeyHash = IntegrationKeys.Hash(secret), KeyPrefix = IntegrationKeys.Prefix(secret), IssuedAt = now
            };
            await ApplyAsync(key, request, systems, jobs, caller.ClientId, now, cancellationToken);
            key = await keys.CreateAsync(key, cancellationToken);
            await eventLogger.LogAsync(Entity, key.Id, $"{key.Name} ({key.KeyPrefix}…)", EventAction.Created, cancellationToken);
            return Results.Created($"/api/integration-engine/api-keys/{key.Id}",
                new IntegrationApiKeyIssued(IntegrationApiKeyView.From(key), secret, IntegrationEngineSettings.KeyHeader, SyncInboundEndpoints.InboundPath));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveIntegrationApiKeyRequest request, HttpContext context, IntegrationApiKeyRepository keys, IntegrationSystemRepository systems, SyncJobRepository jobs,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        IntegrationAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await keys.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } key) return Results.NotFound();
            if (key.Status == IntegrationApiKeyStatus.Revoked) return Results.Conflict(new { message = "A revoked key can't change. Issue a new one." });
            await ApplyAsync(key, request, systems, jobs, caller.ClientId, DateTime.UtcNow, cancellationToken);
            key.UpdatedAt = DateTime.UtcNow;
            key.UpdatedBy = caller.Actor.Name;
            await keys.UpdateAsync(key.Id, key, cancellationToken);
            await eventLogger.LogAsync(Entity, key.Id, $"{key.Name} ({key.KeyPrefix}…)", EventAction.Updated, cancellationToken);
            return Results.Ok(IntegrationApiKeyView.From(key));
        }, A360Actions.Edit);

    /// <summary>A new key replaces the old one at once (the old one stops working).</summary>
    private static Task<IResult> RotateAsync(
        string id, HttpContext context, IntegrationApiKeyRepository keys, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await keys.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } key) return Results.NotFound();
            if (key.Status == IntegrationApiKeyStatus.Revoked) return Results.Conflict(new { message = "A revoked key can't be rotated. Issue a new one." });
            var secret = IntegrationKeys.NewKey();
            key.KeyHash = IntegrationKeys.Hash(secret);
            key.KeyPrefix = IntegrationKeys.Prefix(secret);
            key.IssuedAt = DateTime.UtcNow;
            key.UpdatedAt = key.IssuedAt;
            key.UpdatedBy = caller.Actor.Name;
            await keys.UpdateAsync(key.Id, key, cancellationToken);
            await eventLogger.LogAsync(Entity, key.Id, $"{key.Name} ({key.KeyPrefix}…)", "Key rotated", cancellationToken);
            return Results.Ok(new IntegrationApiKeyIssued(IntegrationApiKeyView.From(key), secret, IntegrationEngineSettings.KeyHeader, SyncInboundEndpoints.InboundPath));
        }, A360Actions.Edit);

    private static Task<IResult> RevokeAsync(
        string id, RevokeIntegrationApiKeyRequest? request, HttpContext context, IntegrationApiKeyRepository keys, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await keys.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } key) return Results.NotFound();
            if (key.Status == IntegrationApiKeyStatus.Revoked) return Results.Conflict(new { message = "The key is already revoked." });
            key.Status = IntegrationApiKeyStatus.Revoked;
            key.RevokedAt = DateTime.UtcNow;
            key.UpdatedAt = key.RevokedAt;
            key.RevokedBy = caller.Actor.Name;
            key.UpdatedBy = caller.Actor.Name;
            key.RevokeReason = IntegrationText.Cut(IntegrationText.Clean(request?.Reason), 500);
            await keys.UpdateAsync(key.Id, key, cancellationToken);
            await eventLogger.LogAsync(Entity, key.Id, $"{key.Name} ({key.KeyPrefix}…)", "Revoked", cancellationToken);
            return Results.Ok(IntegrationApiKeyView.From(key));
        }, A360Actions.Edit);

    private static async Task ApplyAsync(
        IntegrationApiKey key, SaveIntegrationApiKeyRequest request, IntegrationSystemRepository systems, SyncJobRepository jobs, string? clientId, DateTime now,
        CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        IntegrationSystem? system = null;
        if (!string.IsNullOrWhiteSpace(request.SystemId) && (system = await systems.FindAsync(request.SystemId.Trim(), clientId, cancellationToken)) is null)
            errors.Add("SystemId", "There is no such system");
        var jobCodes = new List<string>();
        foreach (var code in IntegrationText.List(request.JobCodes))
        {
            var job = await jobs.GetByCodeAsync(code, clientId, cancellationToken);
            if (job is null) errors.Add("JobCodes", $"There is no sync job {code}");
            else if (job.Direction != IntegrationDirections.Inbound) errors.Add("JobCodes", $"{job.Code} sends records out; keys push only to inbound jobs");
            else jobCodes.Add(job.Code);
        }

        if (jobCodes.Count == 0 && !errors.ContainsKey("JobCodes")) errors.Add("JobCodes", "Choose the inbound sync job(s) the key may push to");
        var ips = IntegrationText.List(request.AllowedIps);
        foreach (var rule in ips.Where(r => !IntegrationKeys.IsIpRule(r))) errors.Add("AllowedIps", $"\"{rule}\" isn't an IP address or CIDR range");
        if (ips.Count > 50) errors.Add("AllowedIps", "At most 50 addresses");
        var expires = request.ExpiresAt?.ToUniversalTime();
        if (expires <= now) errors.Add("ExpiresAt", "The expiry must be in the future");
        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        key.Name = request.Name!.Trim();
        key.SystemId = system?.Id;
        key.SystemCode = system?.Code;
        key.JobCodes = jobCodes;
        key.AllowedIps = ips;
        key.ExpiresAt = expires;
    }
}
