using System.Text.Json.Nodes;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IntegrationEngine.ErpIntegration;

public sealed record SubmitErpPostingRequest(
    string? Connector, string? DocumentType, JsonNode? Payload, string? SourceModule, string? SourceRecordType, string? SourceRecordId, string? SourceReference,
    string? IdempotencyKey, bool? PostNow);

/// <summary>
/// Posts platform documents to the ERP: takes each once per idempotency key, maps it with the connector's document mapping,
/// sends it through the API operation, keeps the ERP's document number, and retries failures (timeouts, 408, 429, 5xx)
/// with growing waits until the connector's tries are used up. Refusals (4xx) and mapping problems fail at once. People
/// are told when a posting fails.
/// </summary>
public sealed class ErpPostingService(
    ErpConnectorRepository connectors, ErpPostingRepository postings, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
    IntegrationHttp http, IntegrationNumbers numbers, IntegrationNotifier notifier, IntegrationEngineSettings settings, TimeProvider? clock = null)
{
    public const int MaxPayloadBytes = 256 * 1024;
    public const string WorkerActor = "system (Integration Engine)";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>The record the mapping reads: the payload, plus the connector's code, company code and currency under "connector".</summary>
    public static JsonObject SourceOf(JsonObject payload, ErpConnector connector)
    {
        var source = (JsonObject)payload.DeepClone();
        if (!source.ContainsKey("connector"))
        {
            source["connector"] = new JsonObject { ["code"] = connector.Code, ["companyCode"] = connector.CompanyCode, ["currency"] = connector.Currency };
        }

        return source;
    }

    public static ErpDocumentMapping? MappingOf(ErpConnector connector, string? documentType) =>
        connector.Documents.FirstOrDefault(d => d.DocumentType.Equals(documentType?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes a document for posting; the same idempotency key again returns the posting already made (Created false).</summary>
    public async Task<(ErpPosting Posting, bool Created)> SubmitAsync(
        SubmitErpPostingRequest request, string? clientId, string? tenantId, string actor, CancellationToken cancellationToken)
    {
        var errors = new IntegrationErrors();
        var connector = string.IsNullOrWhiteSpace(request.Connector) ? null : await connectors.FindAsync(request.Connector.Trim(), clientId, cancellationToken);
        if (connector is null) errors.Add("Connector", "There is no such ERP connector");
        else if (connector.Status != ErpConnectorStatus.Active) errors.Add("Connector", $"{connector.Code} is inactive");
        var mapping = connector is null ? null : MappingOf(connector, request.DocumentType);
        if (connector is not null && mapping is null)
            errors.Add("DocumentType", $"{connector.Code} doesn't post \"{request.DocumentType}\" ({IntegrationText.Join(connector.Documents.Select(d => d.DocumentType))})");
        else if (mapping is { Active: false }) errors.Add("DocumentType", $"Posting {mapping.DocumentType} to {connector!.Code} is switched off");
        if (request.Payload is not JsonObject payload) errors.Add("Payload", "Send the document as a JSON object");
        else if (payload.ToJsonString().Length > MaxPayloadBytes) errors.Add("Payload", $"The document is larger than {MaxPayloadBytes / 1024} KB");
        foreach (var (field, value) in new[]
                 {
                     ("SourceModule", request.SourceModule), ("SourceRecordType", request.SourceRecordType), ("SourceRecordId", request.SourceRecordId),
                     ("SourceReference", request.SourceReference)
                 })
        {
            if (value?.Trim().Length > 200) errors.Add(field, $"{field} is at most 200 characters");
        }

        var key = IntegrationText.Clean(request.IdempotencyKey);
        if (key is null && IntegrationText.Clean(request.SourceRecordId) is { } recordId && mapping is not null)
            key = $"{mapping.DocumentType}:{IntegrationText.Clean(request.SourceModule)}:{IntegrationText.Clean(request.SourceRecordType)}:{recordId}";
        if (key is null) errors.Add("IdempotencyKey", "Give an idempotency key or the source record id, so the document is posted only once");
        else if (key.Length > 300) errors.Add("IdempotencyKey", "At most 300 characters");

        if (errors.Count == 0 && await postings.GetByIdempotencyKeyAsync(connector!.Id, key!, cancellationToken) is { } existing)
        {
            return (existing, false);
        }

        if (errors.Count == 0)
        {
            var preview = IntegrationMapper.Map(SourceOf((JsonObject)request.Payload!, connector!), mapping!.Fields);
            foreach (var problem in preview.Errors) errors.Add("Payload", problem);
        }

        if (errors.Count > 0) throw new IntegrationValidationException(errors);

        var now = Now();
        var posting = new ErpPosting
        {
            Number = await numbers.PostingAsync(clientId, cancellationToken), ConnectorId = connector!.Id, ConnectorCode = connector.Code, DocumentType = mapping!.DocumentType,
            IdempotencyKey = key!, SourceModule = IntegrationText.Clean(request.SourceModule), SourceRecordType = IntegrationText.Clean(request.SourceRecordType),
            SourceRecordId = IntegrationText.Clean(request.SourceRecordId), SourceReference = IntegrationText.Clean(request.SourceReference),
            PayloadJson = request.Payload!.ToJsonString(), MaxAttempts = connector.MaxAttempts, NextAttemptAt = now, Status = ErpPostingStatus.Pending,
            ClientId = clientId, TenantId = tenantId, CreatedAt = now, CreatedBy = actor, UpdatedAt = now, UpdatedBy = actor,
            History = [new ErpPostingStep { At = now, Status = ErpPostingStatus.Pending, By = actor, Message = "Submitted" }]
        };
        try
        {
            posting = await postings.CreateAsync(posting, cancellationToken);
        }
        catch (MongoWriteException duplicate) when (duplicate.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return ((await postings.GetByIdempotencyKeyAsync(connector.Id, key!, cancellationToken))!, false);   // sent twice at the same moment
        }

        if (request.PostNow == true && await postings.ClaimAsync(posting.Id, now, now.AddMinutes(settings.LeaseMinutes), cancellationToken) is { } claimed)
        {
            posting = await AttemptAsync(claimed, actor, cancellationToken);
        }

        return (posting, true);
    }

    /// <summary>Tries the postings whose time has come; returns how many were tried.</summary>
    public async Task<int> ProcessDueAsync(int limit, CancellationToken cancellationToken)
    {
        var tried = 0;
        while (tried < limit)
        {
            var now = Now();
            if (await postings.ClaimDueAsync(now, now.AddMinutes(settings.LeaseMinutes), cancellationToken) is not { } posting) break;
            await AttemptAsync(posting, WorkerActor, cancellationToken);
            tried++;
        }

        return tried;
    }

    /// <summary>Tries a Pending posting now.</summary>
    public async Task<ErpPosting> PostNowAsync(string id, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var posting = await GetAsync(id, clientId, cancellationToken);
        if (posting.Status != ErpPostingStatus.Pending) throw PlatformException.Conflict($"{posting.Number} is {posting.Status}; only Pending postings can be sent now.");
        var now = Now();
        var claimed = await postings.ClaimAsync(posting.Id, now, now.AddMinutes(settings.LeaseMinutes), cancellationToken)
                      ?? throw PlatformException.Conflict($"{posting.Number} is being sent already.");
        return await AttemptAsync(claimed, actor, cancellationToken);
    }

    /// <summary>A Failed posting goes back in the queue with a fresh set of tries.</summary>
    public async Task<ErpPosting> RetryAsync(string id, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var posting = await GetAsync(id, clientId, cancellationToken);
        if (posting.Status != ErpPostingStatus.Failed) throw PlatformException.Conflict($"{posting.Number} is {posting.Status}; only Failed postings can be retried.");
        var now = Now();
        posting.Status = ErpPostingStatus.Pending;
        posting.Attempts = 0;
        posting.NextAttemptAt = now;
        posting.History.Add(new ErpPostingStep { At = now, Status = ErpPostingStatus.Pending, By = actor, Message = "Retry requested" });
        await SaveAsync(posting, actor, cancellationToken);
        return posting;
    }

    public async Task<ErpPosting> CancelAsync(string id, string? reason, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var posting = await GetAsync(id, clientId, cancellationToken);
        if (posting.Status is not (ErpPostingStatus.Pending or ErpPostingStatus.Failed))
            throw PlatformException.Conflict($"{posting.Number} is {posting.Status}; only Pending or Failed postings can be cancelled.");
        posting.Status = ErpPostingStatus.Cancelled;
        posting.NextAttemptAt = null;
        posting.History.Add(new ErpPostingStep
        {
            At = Now(), Status = ErpPostingStatus.Cancelled, By = actor, Message = IntegrationText.Cut(IntegrationText.Clean(reason), 500) ?? "Cancelled"
        });
        await SaveAsync(posting, actor, cancellationToken);
        return posting;
    }

    public async Task<ErpPosting> GetAsync(string id, string? clientId, CancellationToken cancellationToken) =>
        await postings.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("ERP posting not found.");

    /// <summary>One try of a posting this worker holds (Status Posting).</summary>
    public async Task<ErpPosting> AttemptAsync(ErpPosting posting, string actor, CancellationToken cancellationToken)
    {
        posting.Attempts++;
        var connector = await connectors.GetByIdAsync(posting.ConnectorId, cancellationToken);
        if (connector is null || connector.IsDeleted || connector.Status != ErpConnectorStatus.Active)
            return await FinishAsync(posting, false, false, null, $"ERP connector {posting.ConnectorCode} is missing or inactive", null, actor, cancellationToken);
        var mapping = MappingOf(connector, posting.DocumentType);
        if (mapping is null || !mapping.Active)
            return await FinishAsync(posting, false, false, null, $"{connector.Code} no longer posts {posting.DocumentType}", null, actor, cancellationToken);
        var endpoint = await endpoints.GetByCodeAsync(mapping.EndpointCode, posting.ClientId, cancellationToken);
        if (endpoint is null) return await FinishAsync(posting, false, false, null, $"API {mapping.EndpointCode} no longer exists", null, actor, cancellationToken);
        var system = await systems.GetVisibleAsync(connector.SystemId, posting.ClientId, cancellationToken);
        if (system is null) return await FinishAsync(posting, false, false, null, $"System {connector.SystemCode} no longer exists", null, actor, cancellationToken);

        var source = SourceOf(IntegrationJson.TryParse(posting.PayloadJson) as JsonObject ?? new JsonObject(), connector);
        var mapped = IntegrationMapper.Map(source, mapping.Fields);
        if (!mapped.Ok) return await FinishAsync(posting, false, false, null, string.Join("; ", mapped.Errors), null, actor, cancellationToken);

        posting.RequestJson = mapped.Output.ToJsonString();
        var response = await http.CallAsync(system, endpoint, source, mapped.Output, null, new IntegrationCall(IntegrationTriggers.Erp, posting.Number, posting.ClientId),
            cancellationToken);
        var number = response.Success && mapping.ResultNumberPath is { } path ? IntegrationJson.Text(IntegrationJson.Get(response.Json, path)) : null;
        var note = response.Success && mapping.ResultNumberPath is not null && number is null ? $"Posted, but the answer had no {mapping.ResultNumberPath}" : null;
        return await FinishAsync(posting, response.Success, response.Retryable, response.StatusCode, response.Error, number, actor, cancellationToken, note);
    }

    private async Task<ErpPosting> FinishAsync(
        ErpPosting posting, bool success, bool retryable, int? statusCode, string? error, string? erpNumber, string actor, CancellationToken cancellationToken,
        string? note = null)
    {
        var now = Now();
        posting.LeaseUntil = null;
        posting.LastStatusCode = statusCode;
        if (success)
        {
            posting.Status = ErpPostingStatus.Posted;
            posting.PostedAt = now;
            posting.NextAttemptAt = null;
            posting.LastError = null;
            posting.ErpDocumentNumber = IntegrationText.Cut(erpNumber, 100);
            posting.History.Add(new ErpPostingStep
            {
                At = now, Status = posting.Status, By = actor, Message = note ?? (erpNumber is null ? $"Posted ({statusCode})" : $"Posted as {erpNumber}")
            });
        }
        else if (retryable && posting.Attempts < posting.MaxAttempts)
        {
            var waits = settings.ErpRetryMinutes.Length == 0 ? [5] : settings.ErpRetryMinutes;
            posting.Status = ErpPostingStatus.Pending;
            posting.NextAttemptAt = now.AddMinutes(waits[Math.Min(posting.Attempts - 1, waits.Length - 1)]);
            posting.LastError = IntegrationText.Cut(error, 1000);
            posting.History.Add(new ErpPostingStep
            {
                At = now, Status = posting.Status, By = actor, Message = $"Try {posting.Attempts} failed, next at {posting.NextAttemptAt:HH:mm} UTC: {IntegrationText.Cut(error, 300)}"
            });
        }
        else
        {
            posting.Status = ErpPostingStatus.Failed;
            posting.NextAttemptAt = null;
            posting.LastError = IntegrationText.Cut(error, 1000);
            posting.History.Add(new ErpPostingStep
            {
                At = now, Status = posting.Status, By = actor,
                Message = $"Failed after {posting.Attempts} tr{(posting.Attempts == 1 ? "y" : "ies")}: {IntegrationText.Cut(error, 300)}"
            });
        }

        if (posting.History.Count > 50) posting.History.RemoveRange(1, posting.History.Count - 50);
        await SaveAsync(posting, actor, cancellationToken);
        if (posting.Status == ErpPostingStatus.Failed) await notifier.PostingFailedAsync(posting, now, cancellationToken);
        return posting;
    }

    private async Task SaveAsync(ErpPosting posting, string actor, CancellationToken cancellationToken)
    {
        posting.UpdatedAt = Now();
        posting.UpdatedBy = actor;
        await postings.UpdateAsync(posting.Id, posting, cancellationToken);
    }
}
