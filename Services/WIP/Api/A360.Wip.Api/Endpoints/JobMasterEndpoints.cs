using System.Globalization;
using System.Text;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Validation;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using JobMasterEntity = A360.Wip.Domain.Entities.JobMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Job Master (Template) API of the WIP / Operations module.
/// Templates are scoped to the signed-in user's client; Version is server-owned and its minor part rises
/// each time an Active template is edited, with an entry in VersionHistory.
/// </summary>
public static class JobMasterEndpoints
{
    private const string EntityName = "JobMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapJobMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/job-masters")
            .WithTags("JobMasters");

        group.MapGet("", GetJobMastersAsync).WithName("GetJobMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetJobMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetJobMasterFilterOptions");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextJobMasterCode");
        group.MapGet("/export", ExportAsync).WithName("ExportJobMasters");
        group.MapGet("/asset-type/{assetType}", GetActiveByAssetTypeAsync).WithName("GetJobMastersByAssetType");
        group.MapGet("/{id}", GetJobMasterByIdAsync).WithName("GetJobMasterById");

        group.MapPost("", CreateJobMasterAsync).WithName("CreateJobMaster");
        group.MapPut("/{id}", UpdateJobMasterAsync).WithName("UpdateJobMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateJobMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateJobMasterAsync).WithName("DuplicateJobMaster");
        group.MapDelete("/{id}", DeleteJobMasterAsync).WithName("DeleteJobMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteJobMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    private static async Task<IResult> GetJobMastersAsync(
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null,
        string? jobType = null,
        string? status = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new JobMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, jobType, status);
        var (items, total) = await repository.SearchAsync(query, page, pageSize, cancellationToken);

        return Results.Ok(new JobMasterPageResponse(
            items.Select(JobMasterListItemResponse.FromEntity).ToList(),
            total,
            page,
            pageSize));
    }

    /// <summary>The Total / Active / Draft / Inactive cards. Honours every list filter except status.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null,
        string? jobType = null)
    {
        var query = new JobMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, jobType, null);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Values for the Category / Asset Type / Operation Type filter dropdowns, plus the fixed lists.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var options = await repository.GetFilterOptionsAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            options.Categories,
            options.OperationTypes,
            options.LinkedAssetTypes,
            Recurrences = options.Recurrences ?? JobMasterDefaults.Recurrences,
            JobTypes = JobTemplateJobTypes.All,
            Statuses = JobTemplateStatuses.All,
            Priorities = JobTemplatePriorities.All
        });
    }

    private static async Task<IResult> GetNextCodeAsync(
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var code = await repository.GetNextTemplateCodeAsync(ClientOf(currentUser), cancellationToken);
        return Results.Ok(new { templateCode = code });
    }

    /// <summary>CSV of every template matching the list filters (no paging).</summary>
    private static async Task<IResult> ExportAsync(
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null,
        string? jobType = null,
        string? status = null,
        string? ids = null)
    {
        var query = new JobMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, jobType, status);
        var (items, _) = await repository.SearchAsync(query, 1, int.MaxValue, cancellationToken);

        // "Export selected": only the given rows (comma-separated ids or template codes).
        var selected = SelectedIds(ids);
        if (selected.Count > 0)
        {
            items = items.Where(t => selected.Contains(t.Id) || selected.Contains(t.TemplateCode)).ToList();
        }

        var csv = new StringBuilder();
        csv.AppendLine("Template Code,Template Name,Category,Operation Type,Linked Asset Type,Job Type,Est. Duration (h),SLA (h),Priority,Version,Status,Tasks,Resources,Materials,Created At,Updated At");

        foreach (var t in items)
        {
            csv.AppendLine(string.Join(',',
                Csv(t.TemplateCode),
                Csv(t.TemplateName),
                Csv(t.Category),
                Csv(t.OperationType),
                Csv(t.LinkedAssetType),
                Csv(t.JobType),
                JobDuration.Hours(t.EstimatedDurationMinutes).ToString(CultureInfo.InvariantCulture),
                JobDuration.Hours(t.SlaTargetMinutes).ToString(CultureInfo.InvariantCulture),
                Csv(t.Priority),
                Csv(t.Version),
                Csv(t.Status),
                t.Tasks.Count,
                t.Resources.Count,
                t.Materials.Count,
                Csv(t.CreatedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
                Csv(t.UpdatedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"job-templates-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static HashSet<string> SelectedIds(string? ids) =>
        (ids ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Active templates for an asset type (by id or name), for creating Job Orders.</summary>
    private static async Task<IResult> GetActiveByAssetTypeAsync(
        string assetType,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(assetType))
        {
            return Results.BadRequest(new { message = "Asset type is required." });
        }

        var templates = await repository.GetActiveByAssetTypeAsync(ClientOf(currentUser), assetType, cancellationToken);
        return Results.Ok(templates.Select(JobMasterListItemResponse.FromEntity));
    }

    private static async Task<IResult> GetJobMasterByIdAsync(
        string id,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (template, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (template is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, template.Id, template.TemplateCode, EventAction.Viewed, cancellationToken);

        return Results.Ok(JobMasterResponse.FromEntity(template));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>
    /// Create. mode=draft (Save as Draft) or mode=activate (Save &amp; Activate) set the status;
    /// otherwise the body's Status is used (Create Template with the status toggle), defaulting to Draft.
    /// </summary>
    private static async Task<IResult> CreateJobMasterAsync(
        SaveJobMasterRequest request,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        [FromQuery] string? mode = null)
    {
        if (!IsKnownMode(mode) || (!string.IsNullOrWhiteSpace(request.Status) && JobTemplateStatuses.Normalize(request.Status) is null))
        {
            return InvalidStatus();
        }

        var status = ResolveStatus(mode, request.Status) ?? JobTemplateStatuses.Draft;

        var errors = request.Validate(status);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId ?? request.ClientId;
        var userName = user?.UserName ?? request.UserName;

        var code = string.IsNullOrWhiteSpace(request.TemplateCode)
            ? await repository.GetNextTemplateCodeAsync(clientId, cancellationToken)
            : request.TemplateCode.Trim();

        if (await repository.CodeExistsAsync(clientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var now = DateTime.UtcNow;
        var template = new JobMasterEntity
        {
            TemplateCode = code,
            Status = status,
            Version = "v1.0",
            ClientId = clientId,
            TenantId = user?.TenantId ?? request.TenantId,
            CreatedBy = userName,
            CreatedAt = now,
            IsDeleted = false
        };

        request.ApplyTo(template);
        template.EffectiveFrom ??= now.Date;
        template.VersionHistory.Add(new JobTemplateVersionEntry
        {
            Version = template.Version,
            Status = status,
            ChangedBy = userName,
            ChangedAt = now,
            Notes = template.VersionNotes ?? "Created"
        });

        try
        {
            template = await repository.CreateAsync(template, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, template.Id, template.TemplateCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/job-masters/{template.Id}", JobMasterResponse.FromEntity(template));
    }

    /// <summary>Full update of every tab. mode / Status as on create; when both are absent the status is kept.</summary>
    private static async Task<IResult> UpdateJobMasterAsync(
        string id,
        SaveJobMasterRequest request,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        [FromQuery] string? mode = null)
    {
        var (template, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (template is null)
        {
            return error!;
        }

        if (!IsKnownMode(mode) || (!string.IsNullOrWhiteSpace(request.Status) && JobTemplateStatuses.Normalize(request.Status) is null))
        {
            return InvalidStatus();
        }

        var status = ResolveStatus(mode, request.Status) ?? JobTemplateStatuses.Normalize(template.Status) ?? JobTemplateStatuses.Draft;
        var errors = request.Validate(status);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var code = string.IsNullOrWhiteSpace(request.TemplateCode) ? template.TemplateCode : request.TemplateCode.Trim();

        if (!string.Equals(code, template.TemplateCode, StringComparison.OrdinalIgnoreCase)
            && await repository.CodeExistsAsync(template.ClientId, code, template.Id, cancellationToken))
        {
            return CodeTaken(code);
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;
        var wasActive = template.Status == JobTemplateStatuses.Active;
        var previousStatus = template.Status;

        template.TemplateCode = code;
        request.ApplyTo(template);
        template.Status = status;
        template.UpdatedBy = userName;
        template.UpdatedAt = now;

        if (wasActive)
        {
            template.Version = NextMinorVersion(template.Version);
        }

        if (wasActive || previousStatus != status)
        {
            template.VersionHistory.Add(new JobTemplateVersionEntry
            {
                Version = template.Version,
                Status = status,
                ChangedBy = userName,
                ChangedAt = now,
                Notes = request.VersionNotes ?? (wasActive ? "Updated" : $"Status changed to {status}")
            });
        }

        try
        {
            if (!await repository.UpdateAsync(template.Id, template, cancellationToken))
            {
                return Results.NotFound();
            }
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, template.Id, template.TemplateCode, EventAction.Updated, cancellationToken);

        return Results.Ok(JobMasterResponse.FromEntity(template));
    }

    /// <summary>Activate / deactivate / move back to draft. Activating checks the template is complete.</summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateJobMasterStatusRequest request,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var status = JobTemplateStatuses.Normalize(request.Status);

        if (status is null)
        {
            return InvalidStatus();
        }

        var (template, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (template is null)
        {
            return error!;
        }

        if (template.Status == status)
        {
            return Results.Ok(JobMasterResponse.FromEntity(template));
        }

        if (status != JobTemplateStatuses.Draft)
        {
            var missing = MissingForActivation(template);

            if (missing.Count > 0)
            {
                return Results.ValidationProblem(missing);
            }
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;

        template.Status = status;
        template.UpdatedBy = userName;
        template.UpdatedAt = now;
        template.VersionHistory.Add(new JobTemplateVersionEntry
        {
            Version = template.Version,
            Status = status,
            ChangedBy = userName,
            ChangedAt = now,
            Notes = request.Notes ?? $"Status changed to {status}"
        });

        if (!await repository.UpdateAsync(template.Id, template, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, template.Id, template.TemplateCode, EventAction.Updated, cancellationToken);

        return Results.Ok(JobMasterResponse.FromEntity(template));
    }

    /// <summary>The Copy action: a Draft v1.0 copy with a new code (the next JOB-TMP-NNN unless one is given).</summary>
    private static async Task<IResult> DuplicateJobMasterAsync(
        string id,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateJobMasterRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var code = string.IsNullOrWhiteSpace(request?.TemplateCode)
            ? await repository.GetNextTemplateCodeAsync(source.ClientId, cancellationToken)
            : request.TemplateCode.Trim();

        if (await repository.CodeExistsAsync(source.ClientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;
        var now = DateTime.UtcNow;

        // A Mongo round-trip of the source is the simplest deep copy of every nested tab list.
        var copy = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<JobMasterEntity>(
            MongoDB.Bson.BsonExtensionMethods.ToBsonDocument(source));

        copy.Id = null!;
        copy.TemplateCode = code;
        copy.TemplateName = string.IsNullOrWhiteSpace(request?.TemplateName) ? $"{source.TemplateName} (Copy)" : request.TemplateName.Trim();
        copy.Status = JobTemplateStatuses.Draft;
        copy.Version = "v1.0";
        copy.CreatedBy = userName;
        copy.CreatedAt = now;
        copy.UpdatedBy = null;
        copy.UpdatedAt = null;
        copy.VersionHistory =
        [
            new JobTemplateVersionEntry
            {
                Version = copy.Version,
                Status = copy.Status,
                ChangedBy = userName,
                ChangedAt = now,
                Notes = $"Copied from {source.TemplateCode} {source.Version}"
            }
        ];

        try
        {
            copy = await repository.CreateAsync(copy, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, copy.Id, copy.TemplateCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/job-masters/{copy.Id}", JobMasterResponse.FromEntity(copy));
    }

    /// <summary>
    /// Soft delete: the template disappears from every list but its code is not reused.
    /// Refused while job orders raised from it are still open.
    /// </summary>
    private static async Task<IResult> DeleteJobMasterAsync(
        string id,
        IJobMasterRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (template, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (template is null)
        {
            return error!;
        }

        var openOrders = await jobOrders.CountOpenByTemplateAsync(template.Id, cancellationToken);

        if (openOrders > 0)
        {
            return Results.Conflict(new
            {
                message = $"{template.TemplateCode} has {openOrders} open job order(s). Complete or cancel them, or set the template Inactive instead."
            });
        }

        if (!await repository.SoftDeleteAsync(template.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, template.Id, template.TemplateCode, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Delete of the rows ticked in the grid.</summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteJobMastersRequest request,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one template."] });
        }

        var deleted = await repository.SoftDeleteManyAsync(
            request.Ids,
            ClientOf(currentUser),
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        return Results.Ok(new { deleted });
    }

    // ------------------------------------------------------------------ helpers

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    /// <summary>A non-deleted template of the caller's client, or the result to return instead.</summary>
    private static async Task<(JobMasterEntity? Template, IResult? Error)> LoadAsync(
        string id,
        IJobMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid template id." }));
        }

        var template = await repository.GetByIdAsync(id, cancellationToken);
        var clientId = ClientOf(currentUser);

        if (template is null
            || template.IsDeleted
            || (!string.IsNullOrWhiteSpace(clientId) && template.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (template, null);
    }

    private static bool IsKnownMode(string? mode) =>
        string.IsNullOrWhiteSpace(mode)
        || mode.Equals("draft", StringComparison.OrdinalIgnoreCase)
        || mode.Equals("activate", StringComparison.OrdinalIgnoreCase);

    /// <summary>The status a save asks for: from mode first, then the body; null when neither gives one.</summary>
    private static string? ResolveStatus(string? mode, string? bodyStatus)
    {
        if (string.Equals(mode, "draft", StringComparison.OrdinalIgnoreCase))
        {
            return JobTemplateStatuses.Draft;
        }

        if (string.Equals(mode, "activate", StringComparison.OrdinalIgnoreCase))
        {
            return JobTemplateStatuses.Active;
        }

        return JobTemplateStatuses.Normalize(bodyStatus);
    }

    private static Dictionary<string, string[]> MissingForActivation(JobMasterEntity t)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(t.Category)) errors["Category"] = ["Category is required."];
        if (string.IsNullOrWhiteSpace(t.OperationType)) errors["OperationType"] = ["Operation Type is required."];
        if (string.IsNullOrWhiteSpace(t.LinkedAssetType) && string.IsNullOrWhiteSpace(t.LinkedAssetTypeId))
            errors["LinkedAssetType"] = ["Linked Asset Type is required."];
        if (t.EstimatedDurationMinutes <= 0) errors["EstimatedDuration"] = ["Est. Duration is required."];
        if (t.SlaTargetMinutes <= 0) errors["SlaTarget"] = ["SLA Target is required."];
        if (t.RequiresApproval && t.Approvers.Count == 0) errors["Approvers"] = ["Add at least one approver when approval is required."];

        return errors;
    }

    /// <summary>"v1.3" → "v1.4"; anything unparseable restarts at "v1.1".</summary>
    private static string NextMinorVersion(string? version)
    {
        var parts = (version ?? string.Empty).TrimStart('v', 'V').Split('.');

        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return $"v{major}.{minor + 1}";
        }

        return "v1.1";
    }

    private static IResult InvalidStatus() =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["Status"] = [$"Status must be one of: {string.Join(", ", JobTemplateStatuses.All)} (mode: draft or activate)."]
        });

    private static IResult CodeTaken(string code) =>
        Results.Conflict(new { message = $"Template Code '{code}' is already in use." });

    internal static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        // Neutralise spreadsheet formulas and quote when needed.
        if (value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;
    }
}
