using A360.Financial.Api.Ledger;
using A360.Security;

namespace A360.Financial.Api.Registers;

/// <summary>Who is asking and what they may see and decide.</summary>
public sealed record FinancialCaller(string? UserName, string? ClientId, string? TenantId, CallerAccess Access)
{
    public const string Module = "Financial";

    public bool May(string action) => Access.Allows(Module, action);

    public IReadOnlyList<string>? Sites => Access.FullAccess || Access.Scope?.Sites is not { Count: > 0 } sites ? null : sites;

    public IReadOnlyList<string>? Categories => Access.FullAccess || Access.Scope?.Categories is not { Count: > 0 } categories ? null : categories;

    public bool IsLimited => Sites is not null || Categories is not null;

    public LedgerScope Scope(string? site = null) => new(ClientId, string.IsNullOrWhiteSpace(site) || site.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) ? null : site.Trim(), Sites, Categories);
}

public sealed class FinancialCallerAccessor(ICurrentUserAccessor users, ICallerAccessProvider access)
{
    /// <summary>Null when the caller's permissions can't be read; nothing is shown then.</summary>
    public async Task<FinancialCaller?> GetAsync(CancellationToken cancellationToken)
    {
        var user = users.GetCurrentUser();
        return await access.GetAsync(cancellationToken) is { } granted ? new FinancialCaller(user?.UserName, user?.ClientId, user?.TenantId, granted) : null;
    }
}
