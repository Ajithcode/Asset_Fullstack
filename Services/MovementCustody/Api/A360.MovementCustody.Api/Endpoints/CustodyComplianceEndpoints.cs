using A360.MovementCustody.Api.Compliance;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Custody Compliance: rules CR-01…CR-08, Run Compliance Check, violations, score and KPIs, breakdowns by department
/// and custodian, the 6-month trend and Export. The rules are in <see cref="CustodyComplianceService"/>.
/// </summary>
public static class CustodyComplianceEndpoints
{
    public static RouteGroupBuilder MapCustodyComplianceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/custody-compliance").WithTags("Custody Compliance");

        group.MapGet("", (string? clientId, CustodyComplianceService service, CancellationToken ct) => service.DashboardAsync(clientId, ct))
            .WithName("GetCustodyComplianceDashboard");
        group.MapGet("/options", (string? clientId, CustodyComplianceService service, CancellationToken ct) => service.OptionsAsync(clientId, ct))
            .WithName("GetCustodyComplianceOptions");
        group.MapPost("/run", (string? clientId, CustodyComplianceService service, CancellationToken ct) => service.RunAsync(clientId, ct))
            .WithName("RunCustodyComplianceCheck");

        group.MapGet("/rules", (string? clientId, CustodyComplianceService service, CancellationToken ct) => service.GetRulesAsync(clientId, ct))
            .WithName("GetCustodyComplianceRules");
        group.MapPut("/rules/{code}", (string code, UpdateComplianceRuleRequest request, string? clientId, CustodyComplianceService service, CancellationToken ct) =>
            service.UpdateRuleAsync(code, request, clientId, ct)).WithName("UpdateCustodyComplianceRule");

        group.MapGet("/violations", ListViolationsAsync).WithName("GetCustodyComplianceViolations");
        group.MapGet("/violations/{id}", (string id, CustodyComplianceService service, CancellationToken ct) => service.GetViolationAsync(id, ct))
            .WithName("GetCustodyComplianceViolation");
        group.MapPost("/violations/{id}/acknowledge", (string id, AcknowledgeViolationRequest? request, CustodyComplianceService service, CancellationToken ct) =>
            service.AcknowledgeAsync(id, request, ct)).WithName("AcknowledgeCustodyComplianceViolation");
        group.MapPost("/violations/{id}/resolve", (string id, ResolveViolationRequest? request, CustodyComplianceService service, CancellationToken ct) =>
            service.ResolveAsync(id, request, ct)).WithName("ResolveCustodyComplianceViolation");

        group.MapGet("/by-department", (string? siteId, string? clientId, CustodyComplianceService service, CancellationToken ct) =>
            service.ByDepartmentAsync(clientId, siteId, ct)).WithName("GetCustodyComplianceByDepartment");
        group.MapGet("/by-custodian", (string? siteId, string? department, int? top, string? clientId, CustodyComplianceService service, CancellationToken ct) =>
            service.ByCustodianAsync(clientId, siteId, department, top ?? 10, ct)).WithName("GetCustodyComplianceByCustodian");
        group.MapGet("/trend", (int? months, string? clientId, CustodyComplianceService service, CancellationToken ct) =>
            service.TrendAsync(months, clientId, ct)).WithName("GetCustodyComplianceTrend");
        group.MapGet("/export", ExportAsync).WithName("ExportCustodyCompliance");

        // Evidence the rules need, captured on the custody record itself.
        var records = routes.MapGroup("/api/custody-records").WithTags("Custody Compliance");
        records.MapPost("/{id}/evidence", (string id, HandoverEvidenceRequest request, CustodyComplianceService service, CancellationToken ct) =>
            service.RecordEvidenceAsync(id, request, ct)).WithName("RecordCustodyHandoverEvidence");
        records.MapPut("/{id}/secondary-custodian", (string id, SecondaryCustodianRequest request, CustodyComplianceService service, CancellationToken ct) =>
            service.SetSecondaryCustodianAsync(id, request, ct)).WithName("SetSecondaryCustodian");
        records.MapDelete("/{id}/secondary-custodian", (string id, CustodyComplianceService service, CancellationToken ct) =>
            service.RemoveSecondaryCustodianAsync(id, ct)).WithName("RemoveSecondaryCustodian");
        records.MapPost("/{id}/confirm", (string id, CustodyConfirmationRequest request, CustodyComplianceService service, CancellationToken ct) =>
            service.ConfirmAsync(id, request, ct)).WithName("ConfirmCustody");

        return group;
    }

    /// <param name="status">"Open+Acknowledged" (default), Open, Acknowledged, Resolved or All.</param>
    private static Task<IResult> ListViolationsAsync(
        string? search, string? status, string? rule, string? severity, string? siteId, string? department, string? custodianId, string? clientId,
        CustodyComplianceService service, CancellationToken cancellationToken) =>
        service.ListViolationsAsync(new ComplianceViolationFilter(search, status, rule, severity, siteId, department, custodianId, clientId), cancellationToken);

    /// <param name="type">violations (default), rules, departments or custodians; the violation filters apply.</param>
    private static Task<IResult> ExportAsync(
        string? type, string? search, string? status, string? rule, string? severity, string? siteId, string? department, string? custodianId,
        string? clientId, CustodyComplianceService service, CancellationToken cancellationToken) =>
        service.ExportAsync(type, new ComplianceViolationFilter(search, status, rule, severity, siteId, department, custodianId, clientId), cancellationToken);
}
