using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NumberingEngine.AllModules;

public sealed record RegisterRecordTypeRequest(string? Module, string? RecordType, string? Description, string? Example);

/// <summary>
/// All Modules: the catalogue of numbered record types across the platform's modules, grouped by module, with the rule
/// that numbers each one now (format, Administration sequence or the module's default), its next number and how many
/// were issued. Modules (or administrators) may register record types before their first number.
/// </summary>
public static class AllModulesEndpoints
{
    private const string Entity = "NumberedRecordType";

    public static void MapAllModulesEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/numbering-engine/modules").WithTags("Numbering Engine · All Modules");
        group.MapGet("", ModulesAsync).WithName("GetNumberedModules");
        group.MapGet("/record-type", RecordTypeAsync).WithName("GetNumberedRecordType");
        group.MapPost("/record-types", RegisterAsync).WithName("RegisterNumberedRecordType");
    }

    private static Task<IResult> ModulesAsync(
        string? module, HttpContext context, NumberingCatalog catalog, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var modules = await catalog.ModulesAsync(caller.ClientId, module, cancellationToken);
            return Results.Ok(new
            {
                Modules = modules,
                Totals = new
                {
                    Modules = modules.Count,
                    RecordTypes = modules.Sum(m => m.RecordTypes),
                    WithFormat = modules.Sum(m => m.WithFormat),
                    WithSequence = modules.Sum(m => m.WithSequence),
                    WithDefault = modules.Sum(m => m.WithDefault)
                }
            });
        }, A360Actions.View);

    /// <summary>One record type: how it is numbered, its formats (any status) and the latest numbers issued through the engine.</summary>
    private static Task<IResult> RecordTypeAsync(
        string? module, string? recordType, HttpContext context, NumberingCatalog catalog, NumberFormatRepository formats, IssuedNumberRepository issued,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (NumberingText.Clean(module) is not { } m || NumberingText.Clean(recordType) is not { } r)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["RecordType"] = ["Give module and recordType"] });
            }

            var type = await catalog.FindAsync(m, r, caller.ClientId, cancellationToken) ?? new CatalogRecordType(m, r, null, null, null, 0, null, null, null);
            return Results.Ok(new
            {
                Numbering = await catalog.DescribeAsync(type, caller.ClientId, cancellationToken),
                Known = type.IssuedCount > 0 || type.Description is not null,
                Formats = await formats.SearchAsync(caller.ClientId, m, r, null, null, cancellationToken),
                Recent = await issued.SearchAsync(new IssuedNumberQuery(caller.ClientId, m, r, Limit: 20), cancellationToken)
            });
        }, A360Actions.View);

    private static Task<IResult> RegisterAsync(
        RegisterRecordTypeRequest request, HttpContext context, NumberedRecordTypeRepository catalog, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var module = NumberingText.Clean(request.Module);
            var recordType = NumberingText.Clean(request.RecordType);
            var errors = new Dictionary<string, string[]>();
            if (module is null || module.Length > 80) errors["Module"] = ["A module is required (at most 80 characters)"];
            if (recordType is null || recordType.Length > 80) errors["RecordType"] = ["A record type is required (at most 80 characters)"];
            if (NumberingText.Clean(request.Description) is { Length: > 300 }) errors["Description"] = ["At most 300 characters"];
            if (NumberingText.Clean(request.Example) is { Length: > 60 }) errors["Example"] = ["At most 60 characters"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var entry = await catalog.RegisterAsync(module!, recordType!, caller.ClientId, NumberingText.Clean(request.Description) ?? "",
                NumberingText.Clean(request.Example), null, caller.Actor.Name, cancellationToken);
            await eventLogger.LogAsync(Entity, entry.Id, $"{entry.Module} · {entry.RecordType}", EventAction.Created, cancellationToken);
            return Results.Ok(entry);
        }, A360Actions.Create);
}
