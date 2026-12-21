using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Security;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Who is calling and which client's records they see. A signed-in user sees only their client's records; a caller
/// without a client (a service token, or a user with no client) sees all and may name the client it posts for.
/// </summary>
public sealed record InventoryActor(string? UserName, string? ClientId, string? TenantId)
{
    public static readonly InventoryActor System = new("system", null, null);

    public bool IsScoped => !string.IsNullOrWhiteSpace(ClientId);

    /// <summary>The client a new record belongs to: the caller's own, else the one a client-less caller named.</summary>
    public string? ClientFor(string? requested) => IsScoped ? ClientId : Clean(requested);

    public FilterDefinition<T> Filter<T>() where T : BaseEntity =>
        IsScoped ? Builders<T>.Filter.Eq(x => x.ClientId, ClientId) : Builders<T>.Filter.Empty;

    public bool CanSee(BaseEntity? entity) => entity is not null && (!IsScoped || entity.ClientId == ClientId);

    public static InventoryActor From(ICurrentUserAccessor accessor)
    {
        var user = accessor.GetCurrentUser();
        return user is null ? new InventoryActor(null, null, null) : new InventoryActor(user.UserName, Clean(user.ClientId), Clean(user.TenantId));
    }

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
