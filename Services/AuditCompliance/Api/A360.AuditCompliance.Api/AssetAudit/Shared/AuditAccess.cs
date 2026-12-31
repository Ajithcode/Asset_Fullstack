using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Domain.AssetAudit;
using A360.Security;

namespace A360.AuditCompliance.Api.AssetAudit.Shared;

/// <summary>A request that can't be carried out; answered with the status and message (or the errors per field).</summary>
public sealed class AuditProblem(int status, string message, Dictionary<string, string[]>? errors = null) : Exception(message)
{
    public int Status => status;

    public static AuditProblem NotFound(string message) => new(StatusCodes.Status404NotFound, message);

    public static AuditProblem Conflict(string message) => new(StatusCodes.Status409Conflict, message);

    public static AuditProblem Forbidden(string message) => new(StatusCodes.Status403Forbidden, message);

    public static AuditProblem Invalid(string field, string message) => Invalid(new Dictionary<string, string[]> { [field] = [message] });

    public static AuditProblem Invalid(Dictionary<string, string[]> errors) => new(StatusCodes.Status400BadRequest, errors.First().Value[0], errors);

    public static AuditProblem Changed() => Conflict("Somebody else changed this meanwhile. Reload and try again.");

    public IResult ToResult() => errors is null ? Results.Json(new { message = Message }, statusCode: status) : Results.ValidationProblem(errors);
}

/// <summary>Who is asking and what they may see and decide.</summary>
public sealed record AuditCaller(string UserName, string? ClientId, string? TenantId, CallerAccess Access)
{
    public bool May(string action) => Access.Allows(AuditComplianceServiceCollectionExtensions.PermissionModule, action);

    /// <summary>True when the caller's role is limited to some sites or categories.</summary>
    public bool IsLimited => !Access.FullAccess && (Access.Scope?.Sites is { Count: > 0 } || Access.Scope?.Categories is { Count: > 0 });

    public bool Sees(CampaignAsset asset) =>
        (Access.AllowsSite(asset.SiteId) || (asset.SiteName is not null && Access.AllowsSite(asset.SiteName))) && Access.AllowsCategory(asset.Category);

    public void Need(string action)
    {
        if (!May(action)) throw AuditProblem.Forbidden($"Your role doesn't allow you to {action} in Audit & Compliance. Ask an administrator for access.");
    }
}

/// <summary>The request's caller; set by <see cref="AuditEndpointFilter"/> before the endpoint runs.</summary>
public sealed class AuditCallerAccessor(ICurrentUserAccessor users, ICallerAccessProvider access)
{
    private AuditCaller? _caller;

    public AuditCaller Caller => _caller ?? throw new InvalidOperationException("The caller is only known inside an Audit & Compliance endpoint.");

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var granted = await access.GetAsync(cancellationToken)
            ?? throw new AuditProblem(StatusCodes.Status503ServiceUnavailable, "Your permissions could not be checked. Try again in a moment.");
        var user = users.GetCurrentUser();
        _caller = new AuditCaller(user?.UserName ?? user?.UserId ?? user?.Id ?? granted.Email ?? throw AuditProblem.Forbidden("Your sign-in has no user name."), user?.ClientId, user?.TenantId, granted);
        _caller.Need(A360Actions.View);
    }
}

/// <summary>Every Asset Audit endpoint: needs View (reads included) and turns an <see cref="AuditProblem"/> into its answer.</summary>
public sealed class AuditEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            await context.HttpContext.RequestServices.GetRequiredService<AuditCallerAccessor>().LoadAsync(context.HttpContext.RequestAborted);
            return await next(context);
        }
        catch (AuditProblem problem)
        {
            return problem.ToResult();
        }
    }
}
