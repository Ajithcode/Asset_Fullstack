using System.Net.Http.Headers;
using System.Text.Json;
using A360.Contracts.Repository.Repositories;
using A360.Domain.Erp;
using A360.Repository.Outbox;

namespace A360.Contracts.Api.Erp;

/// <summary>
/// Generic REST connection to the ERP (section "Erp"). Outbound events are POSTed as JSON to <see cref="EventsPath"/>
/// with an Idempotency-Key header; cost centers are read with GET <see cref="CostCentersPath"/>. Field names of the
/// cost-center response are configurable so any ERP (or middleware in front of it) can be plugged in.
/// </summary>
public sealed class ErpSettings
{
    public const string SectionName = "Erp";

    /// <summary>Off: events wait in the outbox (nothing is lost) and no sync runs.</summary>
    public bool Enabled { get; set; }

    public string? BaseUrl { get; set; }

    /// <summary>Header that carries the credential, e.g. Authorization or x-api-key.</summary>
    public string AuthHeaderName { get; set; } = "Authorization";

    /// <summary>Its value, e.g. "Bearer ...". Set through the environment (Erp__AuthHeaderValue), not in appsettings.</summary>
    public string? AuthHeaderValue { get; set; }

    public string EventsPath { get; set; } = "events";
    public string? CostCentersPath { get; set; } = "cost-centers";

    /// <summary>When the cost-center list is wrapped (e.g. { "value": [...] }): the property holding it.</summary>
    public string? CostCentersItemsField { get; set; }
    public string CostCenterCodeField { get; set; } = "code";
    public string CostCenterNameField { get; set; } = "name";
    public string CostCenterCompanyField { get; set; } = "company";
    public string CostCenterActiveField { get; set; } = "active";

    public int CostCenterSyncMinutes { get; set; } = 60;
    public int TimeoutSeconds { get; set; } = 15;

    public bool CanSync => Enabled && !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(CostCentersPath);
}

/// <summary>The HTTP calls to the ERP (HttpClient "Erp").</summary>
public sealed class ErpClient(IHttpClientFactory httpClientFactory, ErpSettings settings)
{
    public const string ClientName = "Erp";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path.TrimStart('/'));
        if (!string.IsNullOrWhiteSpace(settings.AuthHeaderValue))
        {
            request.Headers.TryAddWithoutValidation(settings.AuthHeaderName, settings.AuthHeaderValue);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    public async Task SendEventAsync(ErpEvent erpEvent, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, settings.EventsPath);
        request.Headers.Add("Idempotency-Key", erpEvent.EventId);
        request.Content = JsonContent.Create(erpEvent, options: Json);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The ERP answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }

    public async Task<IReadOnlyList<ErpCostCenter>> GetCostCentersAsync(CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, settings.CostCentersPath!);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"The ERP answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }

        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return ParseCostCenters(document.RootElement, settings);
    }

    /// <summary>Reads the ERP's cost-center list with the configured field names (case-insensitive).</summary>
    public static IReadOnlyList<ErpCostCenter> ParseCostCenters(JsonElement root, ErpSettings settings)
    {
        var items = root;
        if (!string.IsNullOrWhiteSpace(settings.CostCentersItemsField) && Property(root, settings.CostCentersItemsField) is { } wrapped)
        {
            items = wrapped;
        }

        if (items.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("The ERP cost-center response is not a list; set Erp:CostCentersItemsField.");
        }

        return items.EnumerateArray()
            .Select(item => (Code: Text(item, settings.CostCenterCodeField), Name: Text(item, settings.CostCenterNameField),
                Company: Text(item, settings.CostCenterCompanyField), Active: Property(item, settings.CostCenterActiveField)))
            .Where(item => item.Code is not null)
            .Select(item => new ErpCostCenter(item.Code!, item.Name ?? item.Code!, item.Company,
                item.Active is not { } active || active.ValueKind switch
                {
                    JsonValueKind.False => false,
                    JsonValueKind.String => !(active.GetString() is "false" or "False" or "0" or "N" or "Inactive" or "inactive"),
                    JsonValueKind.Number => active.GetDouble() != 0,
                    _ => true
                }))
            .ToList();
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        Property(element, name) is { } value
            ? value.ValueKind switch
            {
                JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null
            }
            : null;
}

/// <summary>Queues events for the ERP in the outbox (inside the running transaction); the outbox worker sends them with retries.</summary>
public sealed class ErpGateway(IOutbox outbox)
{
    public const string MessageType = "erp.event";

    public Task QueueAsync(ErpEvent erpEvent, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(MessageType, erpEvent.EventId, erpEvent, cancellationToken);
}

public sealed class ErpOutboxHandler(ErpClient client) : IOutboxHandler
{
    public string Type => ErpGateway.MessageType;

    public Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken) =>
        client.SendEventAsync(message.PayloadAs<ErpEvent>(), cancellationToken);
}

/// <summary>Pulls the ERP's cost centers into cost_centers (source ERP).</summary>
public sealed class CostCenterSync(ErpClient client, ICostCenterRepository costCenters, TimeProvider? clock = null)
{
    public async Task<CostCenterSyncResult> RunAsync(string? clientId, CancellationToken cancellationToken) =>
        await costCenters.SyncFromErpAsync(await client.GetCostCentersAsync(cancellationToken), clientId,
            (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, cancellationToken);
}

public sealed class CostCenterSyncWorker(IServiceScopeFactory scopes, ErpSettings settings, ILogger<CostCenterSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.CanSync)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<CostCenterSync>().RunAsync(null, stoppingToken);
                logger.LogInformation("ERP cost centers synced: {Added} added, {Updated} updated, {Deactivated} deactivated.",
                    result.Added, result.Updated, result.Deactivated);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "ERP cost-center sync failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, settings.CostCenterSyncMinutes)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
