using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Reports;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Movement &amp; Custody Reports: catalogue and KPIs, report details, Run / Preview, PDF / Excel / CSV download,
/// schedules and generated runs. See <see cref="MovementCustodyReportService"/>.
/// </summary>
public static class MovementCustodyReportEndpoints
{
    public static RouteGroupBuilder MapMovementCustodyReportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/movement-custody-reports").WithTags("Movement & Custody Reports");

        group.MapGet("", (string? search, string? category, string? clientId, MovementCustodyReportService service, CancellationToken ct) =>
            service.CatalogueAsync(search, category, clientId, ct)).WithName("GetMovementCustodyReportCatalogue");
        group.MapGet("/options", (string? clientId, MovementCustodyReportService service, CancellationToken ct) => service.OptionsAsync(clientId, ct))
            .WithName("GetMovementCustodyReportOptions");
        group.MapGet("/runs", (string? code, int? limit, string? clientId, MovementCustodyReportService service, CancellationToken ct) =>
            service.RunsAsync(code, limit, clientId, ct)).WithName("GetMovementCustodyReportRuns");
        group.MapGet("/runs/{id}/download", (string id, MovementCustodyReportService service, CancellationToken ct) => service.DownloadRunAsync(id, ct))
            .WithName("DownloadMovementCustodyReportRun");

        group.MapGet("/{code}", (string code, string? clientId, MovementCustodyReportService service, CancellationToken ct) => service.GetAsync(code, clientId, ct))
            .WithName("GetMovementCustodyReport");
        group.MapPost("/{code}/preview", (string code, ReportRunRequest? request, int? limit, MovementCustodyReportService service, CancellationToken ct) =>
            service.PreviewAsync(code, request ?? new ReportRunRequest(), limit, ct)).WithName("PreviewMovementCustodyReport");
        group.MapGet("/{code}/export", ExportAsync).WithName("ExportMovementCustodyReport");
        group.MapGet("/{code}/schedule", (string code, string? clientId, MovementCustodyReportService service, CancellationToken ct) =>
            service.GetScheduleAsync(code, clientId, ct)).WithName("GetMovementCustodyReportSchedule");
        group.MapPut("/{code}/schedule", (string code, ReportScheduleRequest request, string? clientId, MovementCustodyReportService service, CancellationToken ct) =>
            service.UpdateScheduleAsync(code, request, clientId, ct)).WithName("UpdateMovementCustodyReportSchedule");
        return group;
    }

    /// <param name="format">pdf, excel or csv.</param>
    private static Task<IResult> ExportAsync(
        string code, string? format, DateTime? from, DateTime? to, string? siteId, string? category, string? custodian, string? clientId,
        MovementCustodyReportService service, CancellationToken cancellationToken) =>
        service.ExportAsync(code, format, new ReportRunRequest(from, to, siteId, category, custodian, clientId), cancellationToken);
}
