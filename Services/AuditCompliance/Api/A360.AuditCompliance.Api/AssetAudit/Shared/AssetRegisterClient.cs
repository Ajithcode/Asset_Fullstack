using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Domain.AssetAudit;
using MongoDB.Bson;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <param name="Error">Why the register wasn't changed, for the person; null when it was.</param>
/// <param name="RegistrationId">The new registration's id, for an added asset.</param>
public sealed record RegisterResult(string? Error, string? RegistrationId = null);

/// <summary>Changes the asset register through the Asset service, so its checks, history and permissions apply.</summary>
public interface IAssetRegister
{
    /// <param name="location">A location section as the register stores it; null keeps the asset's.</param>
    Task<RegisterResult> UpdateAsync(string registrationId, BsonDocument? location, string? condition, string? status, CancellationToken cancellationToken = default);

    /// <summary>Starts a registration draft; the purchase and classification details are completed in Assets.</summary>
    Task<RegisterResult> AddDraftAsync(CampaignAsset asset, string campaignCode, BsonDocument? location, CancellationToken cancellationToken = default);
}

/// <summary>Called with the signed-in user's token: the user needs Edit (or Create) on Assets.</summary>
public sealed class HttpAssetRegister(IHttpClientFactory factory, ILogger<HttpAssetRegister> logger) : IAssetRegister
{
    public const string ClientName = "Asset";

    public Task<RegisterResult> UpdateAsync(string registrationId, BsonDocument? location, string? condition, string? status, CancellationToken cancellationToken = default) =>
        TryAsync(async client =>
        {
            var url = $"api/asset-registrations/{Uri.EscapeDataString(registrationId)}";
            var (current, error) = await SendAsync(client, HttpMethod.Get, url, null, cancellationToken);
            if (current is null) return new RegisterResult(error);

            // Only the sections that change are sent; the service keeps the others.
            var body = new JsonObject();
            if (condition is not null || status is not null)
            {
                var basic = current["basicInformation"]?.DeepClone().AsObject() ?? [];
                if (condition is not null) basic["condition"] = condition;
                if (status is not null) basic["status"] = status;
                body["basicInformation"] = basic;
            }

            if (location is not null)
            {
                var section = current["locationAssignment"]?.DeepClone().AsObject() ?? [];
                section["location"] = Location(location);
                body["locationAssignment"] = section;
            }

            return new RegisterResult((await SendAsync(client, HttpMethod.Put, url, body, cancellationToken)).Error);
        }, cancellationToken);

    public Task<RegisterResult> AddDraftAsync(CampaignAsset asset, string campaignCode, BsonDocument? location, CancellationToken cancellationToken = default) =>
        TryAsync(async client =>
        {
            const string drafts = "api/asset-registrations/drafts", asDraft = "?saveAsDraft=true";
            var (draft, error) = await SendAsync(client, HttpMethod.Post, drafts + asDraft, new JsonObject
            {
                ["basicInformation"] = new JsonObject
                {
                    ["assetName"] = asset.Name, ["serialNumber"] = asset.Serial, ["condition"] = asset.Audit?.Condition, ["status"] = "Active",
                    ["description"] = $"Found during audit {campaignCode} ({asset.Key})."
                }
            }, cancellationToken);
            if (draft?["assetRegistrationId"]?.GetValue<string>() is not { } id) return new RegisterResult(error ?? "The Asset service gave no registration id.");

            // The draft exists from here on: what can't be filled in is left for the person completing it.
            if (asset.Category is not null || asset.AssetType is not null)
            {
                await SendAsync(client, HttpMethod.Put, $"{drafts}/{id}/classification{asDraft}", new JsonObject { ["category"] = asset.Category, ["assetType"] = asset.AssetType }, cancellationToken);
            }

            if (location is not null)
            {
                await SendAsync(client, HttpMethod.Put, $"{drafts}/{id}/location-assignment{asDraft}", new JsonObject { ["location"] = Location(location) }, cancellationToken);
            }

            return new RegisterResult(null, id);
        }, cancellationToken);

    private async Task<RegisterResult> TryAsync(Func<HttpClient, Task<RegisterResult>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await work(factory.CreateClient(ClientName));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "The Asset service could not be reached.");
            return new RegisterResult("The Asset service can't be reached. Try again in a moment.");
        }
    }

    private static async Task<(JsonObject? Body, string? Error)> SendAsync(HttpClient client, HttpMethod method, string url, JsonObject? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, cancellationToken);
        JsonObject? answer = null;
        try
        {
            answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)) as JsonObject;
        }
        catch (JsonException)
        {
            // Not JSON: the status says enough.
        }

        if (response.IsSuccessStatusCode) return (answer ?? [], null);
        return (null, response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "Your role doesn't allow you to change assets. Ask an administrator for access to Assets.",
            HttpStatusCode.NotFound => "The asset is no longer in the register.",
            _ when answer?["errors"] is JsonObject errors => "The asset's record is incomplete; complete it in Assets first: " + string.Join("; ", errors.Take(5).Select(e => e.Value?.AsArray().FirstOrDefault()?.ToString() ?? e.Key)),
            _ => answer?["message"]?.ToString() ?? $"The Asset service answered {(int)response.StatusCode}."
        });
    }

    /// <summary>site_id → siteId. The coordinates are the other asset's own, so they aren't copied.</summary>
    private static JsonObject Location(BsonDocument stored)
    {
        var result = new JsonObject();
        foreach (var element in stored.Where(e => e.Value.IsString && e.Name != "location_path"))
        {
            var words = element.Name.Split('_');
            result[words[0] + string.Concat(words.Skip(1).Select(w => char.ToUpperInvariant(w[0]) + w[1..]))] = element.Value.AsString;
        }

        return result;
    }
}
