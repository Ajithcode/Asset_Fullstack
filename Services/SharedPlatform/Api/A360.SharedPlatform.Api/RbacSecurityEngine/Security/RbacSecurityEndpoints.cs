using A360.Domain.Entities;
using A360.Security;

namespace A360.SharedPlatform.Api.RbacSecurityEngine.Security;

/// <summary>
/// Security Settings: lockout after failed sign-ins, session timeouts, business hours (for time rules), invitation expiry
/// and the default time zone. Reading needs view, saving edit on Shared Platform Services.
/// </summary>
public static class RbacSecurityEndpoints
{
    public static void MapRbacSecurityEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/rbac-engine/security-settings").WithTags("RBAC & Security Engine · Security Settings");
        group.MapGet("", GetAsync).WithName("GetRbacSecuritySettings");
        group.MapGet("/options", () => Results.Ok(new
        {
            Days = Enum.GetValues<DayOfWeek>().Select(d => new { Value = d, Label = d.ToString() }),
            TimeZones = RbacTimeZones.List()
        })).WithName("GetRbacSecuritySettingsOptions");
        group.MapPut("", SaveAsync).WithName("SaveRbacSecuritySettings");
    }

    private static Task<IResult> GetAsync(
        HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var s = await service.GetAsync(caller.ClientId, cancellationToken);
            return Results.Ok(View(s));
        }, A360Actions.View);

    private static object View(RbacSecuritySettings s) => new
    {
        s.Lockout, s.Session, s.BusinessHours, s.Invitations, s.DefaultTimeZone, s.TrustedNetworks, s.ApproveNewDevices, s.NotifyPrivilegeChange, s.MaskPersonalData,
        AuditRetentionDays = s.AuditRetention.Enabled ? s.AuditRetention.RetentionDays : 0, s.UpdatedAt, s.UpdatedBy
    };

    private static Task<IResult> SaveAsync(
        SaveRbacSecuritySettingsRequest request, HttpContext context, RbacSecurityService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        RbacEndpoint.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var s = await service.SaveSecurityAsync(request, caller.ClientId, RbacAuditContext.Of(caller, context), cancellationToken);
            return Results.Ok(View(s));
        }, A360Actions.Edit);
}

/// <summary>Time zones for the lists on screen (id and display name).</summary>
public static class RbacTimeZones
{
    private static readonly Lazy<object[]> All = new(() =>
        TimeZoneInfo.GetSystemTimeZones().OrderBy(z => z.BaseUtcOffset).ThenBy(z => z.DisplayName)
            .Select(z => (object)new { z.Id, Name = z.DisplayName, OffsetMinutes = (int)z.BaseUtcOffset.TotalMinutes }).ToArray());

    public static object[] List() => All.Value;
}

/// <summary>Like PlatformAccess.RunAsync, also answering validation refusals with 400.</summary>
public static class RbacEndpoint
{
    public static Task<IResult> RunAsync(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken, Func<PlatformCaller, Task<IResult>> body,
        string action) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            try
            {
                return await body(caller);
            }
            catch (RbacValidationException invalid)
            {
                return Results.ValidationProblem(invalid.Errors);
            }
        }, action);
}
