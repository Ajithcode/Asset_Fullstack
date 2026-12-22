using A360.Domain.Entities;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

/// <summary>Plumbing shared by the screens added for Job Planning, Material Requirements, Quality Gate, Job Costing and Asset Linking.</summary>
internal static class WipScreenSupport
{
    public static string? Client(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;

    public static string? UserName(ICurrentUserAccessor user) => user.GetCurrentUser()?.UserName;

    /// <summary>Fills owner and audit fields of a new record.</summary>
    public static T Stamp<T>(T entity, ICurrentUserAccessor user) where T : BaseEntity
    {
        var me = user.GetCurrentUser();
        entity.ClientId = me?.ClientId;
        entity.TenantId = me?.TenantId;
        entity.CreatedBy = me?.UserName;
        entity.CreatedAt = DateTime.UtcNow;
        entity.Status ??= "Active";
        entity.IsDeleted = false;
        return entity;
    }

    public static T Touch<T>(T entity, ICurrentUserAccessor user) where T : BaseEntity
    {
        entity.UpdatedBy = UserName(user);
        entity.UpdatedAt = DateTime.UtcNow;
        return entity;
    }

    /// <summary>A date-time from the client as UTC: "2026-11-18T06:00" (no zone) is taken as UTC.</summary>
    public static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    public static DateTime? Utc(DateTime? value) => value is { } v ? Utc(v) : null;

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Matches(string? search, params string?[] values) =>
        Clean(search) is not { } q || values.Any(v => v?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>The value from the list that equals the text (case ignored), or null.</summary>
    public static string? OneOf(IEnumerable<string> values, string? text) => values.FirstOrDefault(v => Same(v, text));

    public static double R2(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static IResult Invalid(string field, string message) => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    public static IResult Invalid(Dictionary<string, string[]> errors) => Results.ValidationProblem(errors);

    public static IResult Conflict(string message) => Results.Conflict(new { message });

    public static IResult NotFound(string what) => Results.NotFound(new { message = $"{what} not found." });

    public static object Page<T>(IReadOnlyList<T> rows, int? page, int? pageSize, int defaultSize = 20)
    {
        var size = pageSize is < 1 or > 500 ? defaultSize : pageSize ?? defaultSize;
        var number = Math.Max(1, page ?? 1);
        return new
        {
            items = rows.Skip((number - 1) * size).Take(size).ToList(),
            total = rows.Count,
            page = number,
            pageSize = size,
            totalPages = (int)Math.Ceiling(rows.Count / (double)size)
        };
    }

    /// <summary>A job order by id or by number (JO-000785), within the user's client.</summary>
    public static async Task<JobOrder?> JobAsync(IWipStore<JobOrder> jobs, string? idOrNo, string? clientId, CancellationToken ct)
    {
        if (Clean(idOrNo) is not { } key) return null;
        if (MongoObjectId.IsValid(key)) return await jobs.GetScopedAsync(key, clientId, ct);
        return await jobs.FirstOrDefaultAsync(jobs.Scope(clientId) & jobs.Filter.Eq(x => x.JobOrderNo, key.ToUpperInvariant()), cancellationToken: ct);
    }

    /// <summary>A record by id within the user's client (not deleted).</summary>
    public static Task<T?> ScopedAsync<T>(IWipStore<T> store, string id, ICurrentUserAccessor user, CancellationToken ct) where T : BaseEntity =>
        store.GetScopedAsync(id, Client(user), ct);

    public static Task<List<T>> AllAsync<T>(IWipStore<T> store, ICurrentUserAccessor user, CancellationToken ct, FilterDefinition<T>? filter = null) where T : BaseEntity =>
        store.FindAsync(store.Scope(Client(user)) & (filter ?? store.Filter.Empty), cancellationToken: ct);

    public static Task SoftDeleteAsync<T>(IWipStore<T> store, T entity, ICurrentUserAccessor user, CancellationToken ct) where T : BaseEntity
    {
        entity.IsDeleted = true;
        Touch(entity, user);
        return store.UpdateAsync(entity.Id, entity, ct);
    }

    /// <summary>A CSV cell: text quoted, formula-like text neutralised.</summary>
    public static string Cell(object? value) => value switch
    {
        null => string.Empty,
        double d => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DateTime t => t.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        _ => WipEndpointHelpers.Csv(value.ToString())
    };
}
