using System.Globalization;
using System.Text;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Validation;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using SlaMasterEntity = A360.Wip.Domain.Entities.SlaMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// SLA &amp; Performance API of the WIP / Operations module. SLAs are scoped to the signed-in user's client.
/// Compliance (MTD) and Breached come from the job orders of the job templates that use each SLA.
/// </summary>
public static class SlaMasterEndpoints
{
    private const string EntityName = "SlaMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    private sealed record Context(
        IReadOnlyList<SlaMasterEntity> Slas,
        IReadOnlyDictionary<string, SlaPerformance> Performance,
        IReadOnlyDictionary<string, int> LinkedTemplates,
        DateTime Now)
    {
        public SlaResponse ToResponse(SlaMasterEntity s) =>
            SlaResponse.From(s, Performance.GetValueOrDefault(s.Id), LinkedTemplates.GetValueOrDefault(s.Id), Now);
    }

    public static RouteGroupBuilder MapSlaMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-masters")
            .WithTags("SlaMasters");

        group.MapGet("", GetSlasAsync).WithName("GetSlaMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetSlaMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetSlaMasterFilterOptions");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextSlaMasterCode");
        group.MapGet("/export", ExportAsync).WithName("ExportSlaMasters");
        group.MapGet("/asset/{assetId}", GetByAssetIdAsync).WithName("GetSlaMastersByAssetId");
        group.MapGet("/{id}", GetSlaByIdAsync).WithName("GetSlaMasterById");
        group.MapGet("/{id}/performance", GetPerformanceAsync).WithName("GetSlaMasterPerformance");
        group.MapGet("/{id}/history", GetHistoryAsync).WithName("GetSlaMasterHistory");

        group.MapPost("", CreateSlaAsync).WithName("CreateSlaMaster");
        group.MapPut("/{id}", UpdateSlaAsync).WithName("UpdateSlaMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateSlaMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateSlaAsync).WithName("DuplicateSlaMaster");
        group.MapDelete("/{id}", DeleteSlaAsync).WithName("DeleteSlaMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteSlaMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. slaType, applicableTo (the Asset Type filter, also accepted as assetType), department, priority,
    /// status (Active, Inactive, Expired, or Expiring). sortBy: slaCode (default), slaName, slaType, applicableTo,
    /// priority, responseTime, resolutionTime, compliance, status, expiresOn, createdAt.
    /// </summary>
    private static async Task<IResult> GetSlasAsync(
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? slaType = null,
        string? applicableTo = null,
        string? assetType = null,
        string? department = null,
        string? priority = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var context = await LoadAsync(repository, templates, jobOrders, ClientOf(currentUser), cancellationToken);
        var rows = Sort(Filter(context, search, slaType, applicableTo, department, priority, status, assetType), sortBy, IsDescending(sortDir));

        // History is on GET /{id} and /{id}/history, not in the grid.
        return Results.Ok(new SlaPageResponse(rows.Skip((page - 1) * pageSize).Take(pageSize).Select(r => r with { History = null }).ToList(), rows.Count, page, pageSize));
    }

    /// <summary>
    /// The cards: Total SLAs, Active, Expiring (30 Days), Breached (job orders this month) and Overall Compliance
    /// (Met ÷ measured job orders this month, Active SLAs). Search, type, asset type and department apply.
    /// </summary>
    private static async Task<IResult> GetSummaryAsync(
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? slaType = null,
        string? applicableTo = null,
        string? assetType = null,
        string? department = null)
    {
        var context = await LoadAsync(repository, templates, jobOrders, ClientOf(currentUser), cancellationToken);
        var rows = Filter(context, search, slaType, applicableTo, department, null, null, assetType);
        var active = rows.Where(r => r.Status == SlaStatuses.Active).ToList();
        var measured = active.Sum(r => r.MeasuredMtd);
        var met = active.Sum(r => r.MetMtd);

        return Results.Ok(new SlaSummaryResponse(
            rows.Count,
            active.Count,
            rows.LongCount(r => r.Status == SlaStatuses.Inactive),
            rows.LongCount(r => r.Status == SlaStatuses.Expired),
            rows.LongCount(r => r.IsExpiring),
            rows.Sum(r => (long)r.BreachedMtd),
            measured == 0 ? null : Math.Round(100.0 * met / measured, 1),
            measured,
            rows.LongCount(r => r.BreachedMtd > 0)));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        ISlaMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var slas = await repository.GetAllForClientAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            SlaTypes = Merge(SlaDefaults.Types, slas.Select(s => s.SlaType)),
            ApplicableTo = Merge(SlaDefaults.ApplicableTo, slas.Select(s => s.ApplicableTo)),
            Departments = Merge(SlaDefaults.Departments, slas.Select(s => s.Department).Concat(slas.SelectMany(s => s.Departments))),
            AssetTypes = Merge(SlaDefaults.AssetTypes, slas.SelectMany(s => s.AssetTypes)),
            Locations = Merge([], slas.SelectMany(s => s.Locations)),
            ServiceCategories = Merge(SlaDefaults.ServiceCategories, slas.Select(s => s.ServiceCategory)),
            ApplicableFor = Merge(SlaDefaults.ApplicableFor, slas.SelectMany(s => s.ApplicableFor)),
            RuleStages = SlaRuleStages.All,
            MeasureFrom = SlaRuleStages.MeasureFrom,
            BusinessHours = SlaRuleStages.BusinessHours,
            EscalateTo = Merge(SlaDefaults.EscalateTo, slas.SelectMany(s => s.Escalations).Select(e => e.EscalateTo)),
            Priorities = SlaDefaults.Priorities,
            Statuses = SlaStatuses.All,
            WorkTypes = Merge(["Corrective", "Preventive", "Predictive", "Inspection", "Breakdown"], slas.Select(s => s.WorkType)),
            Defaults = new
            {
                SlaType = SlaDefaults.DefaultType,
                ApplicableTo = SlaDefaults.DefaultApplicableTo,
                Priority = SlaDefaults.DefaultPriority,
                Owner = SlaDefaults.DefaultDepartment,
                ResponseMinutes = SlaDefaults.DefaultResponseMinutes,
                ResolutionMinutes = SlaDefaults.DefaultResolutionMinutes
            }
        });
    }

    /// <summary>The code a new SLA would get, e.g. slaType=Inspection → SLA-INSP-006.</summary>
    private static async Task<IResult> GetNextCodeAsync(
        ISlaMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? slaType = null,
        string? slaName = null) =>
        Results.Ok(new
        {
            SlaCode = await repository.GetNextCodeAsync(
                ClientOf(currentUser), SlaDefaults.Abbreviation(slaType ?? SlaDefaults.DefaultType, slaName), cancellationToken)
        });

    private static async Task<IResult> ExportAsync(
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? slaType = null,
        string? applicableTo = null,
        string? assetType = null,
        string? department = null,
        string? priority = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var context = await LoadAsync(repository, templates, jobOrders, ClientOf(currentUser), cancellationToken);
        var rows = Sort(Filter(context, search, slaType, applicableTo, department, priority, status, assetType), sortBy, IsDescending(sortDir));
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("SLA Code,SLA Name,SLA Type,Applicable To,Owner,Priority,Response Time (min),Resolution Time (min),Compliance MTD (%),Breached MTD,Expires On,Status");

        foreach (var r in rows)
        {
            text.AppendLine(string.Join(',',
                csv(r.SlaCode),
                csv(r.SlaName),
                csv(r.SlaType),
                csv(r.ApplicableTo),
                csv(r.Owner),
                csv(r.Priority),
                r.ResponseTimeMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                r.ResolutionTimeMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                r.ComplianceMtd?.ToString("0.0", CultureInfo.InvariantCulture) ?? string.Empty,
                r.BreachedMtd.ToString(CultureInfo.InvariantCulture),
                r.ExpiresOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                csv(r.Status)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"slas-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetByAssetIdAsync(
        string assetId,
        ISlaMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var slas = (await repository.GetByAssetIdAsync(assetId, cancellationToken)).Where(s => Visible(s, currentUser));
        return Results.Ok(slas.Select(s => SlaResponse.From(s, null, 0, now)));
    }

    private static async Task<IResult> GetSlaByIdAsync(
        string id,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (sla, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (sla is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Viewed, cancellationToken);

        return Results.Ok(context!.ToResponse(sla));
    }

    /// <summary>The job orders measured against the SLA, newest first, with their response / resolution verdicts.</summary>
    private static async Task<IResult> GetPerformanceAsync(
        string id,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (sla, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (sla is null)
        {
            return error!;
        }

        var performance = context!.Performance.GetValueOrDefault(sla.Id) ?? new SlaPerformance(0, 0, 0, null, []);

        return Results.Ok(new
        {
            SlaId = sla.Id,
            SlaCode = sla.SlaId,
            MonthStart = SlaPerformanceCalculator.MonthStart(context.Now),
            performance.Measured,
            performance.Met,
            performance.Breached,
            ComplianceMtd = performance.CompliancePercent,
            performance.AvgResponseMinutes,
            performance.AvgResolutionMinutes,
            LinkedTemplates = context.LinkedTemplates.GetValueOrDefault(sla.Id),
            performance.Orders
        });
    }

    /// <summary>Activity &amp; history of an SLA, newest first.</summary>
    private static async Task<IResult> GetHistoryAsync(
        string id,
        ISlaMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(new { message = "Invalid SLA id." });
        }

        var sla = await repository.GetByIdAsync(id, cancellationToken);

        if (sla is null || !Visible(sla, currentUser))
        {
            return Results.NotFound();
        }

        return Results.Ok(new { SlaId = sla.Id, SlaCode = sla.SlaId, History = sla.History.OrderByDescending(h => h.At).ToList() });
    }

    // ------------------------------------------------------------------ commands

    /// <summary>New SLA. Defaults as the dialog: Maintenance, All Assets, Medium, owner Maintenance; Active.</summary>
    private static async Task<IResult> CreateSlaAsync(
        SaveSlaRequest request,
        ISlaMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId;
        var all = await repository.GetAllForClientAsync(clientId, cancellationToken);

        if (NameTwin(all, request.SlaName!, null) is { } twin)
        {
            return NameTaken(twin);
        }

        var type = SaveSlaRequest.Clean(request.SlaType) ?? SlaDefaults.DefaultType;
        var code = SaveSlaRequest.Clean(request.SlaCode)
            ?? await repository.GetNextCodeAsync(clientId, SlaDefaults.Abbreviation(type, request.SlaName), cancellationToken);

        if (await repository.CodeExistsAsync(clientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var sla = new SlaMasterEntity
        {
            SlaId = code,
            SlaName = request.SlaName!.Trim(),
            SlaType = type,
            ApplicableTo = SlaDefaults.DefaultApplicableTo,
            Priority = SlaDefaults.DefaultPriority,
            Department = SlaDefaults.DefaultDepartment,
            EffectiveFrom = DateTime.UtcNow.Date,
            Status = SlaStatuses.Active,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(sla);
        sla.SlaType = type;
        sla.WorkType ??= SlaDefaults.DefaultWorkType(type, sla.SlaName);
        sla.Status = Stored(request.Status) ?? SlaStatuses.Active;

        if (DateOrderError(sla) is { } dateError)
        {
            return dateError;
        }

        Record(sla, sla.CreatedBy, "Created");
        sla = await repository.CreateAsync(sla, cancellationToken);

        await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/sla-masters/{sla.Id}", SlaResponse.From(sla, null, 0, DateTime.UtcNow));
    }

    /// <summary>Edit. A field left null keeps its value; the code cannot change.</summary>
    private static async Task<IResult> UpdateSlaAsync(
        string id,
        SaveSlaRequest request,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (sla, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (sla is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (SaveSlaRequest.Clean(request.SlaCode) is { } code && !string.Equals(code, sla.SlaId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["SlaCode"] = ["An SLA's code cannot be changed."] });
        }

        if (SaveSlaRequest.Clean(request.SlaName) is { } name && NameTwin(context!.Slas, name, sla.Id) is { } twin)
        {
            return NameTaken(twin);
        }

        // Checked on the merged values, so changing only one of the two targets is still validated.
        var response = request.Response ?? sla.ResponseTimeMinutes;
        var resolution = request.Resolution ?? sla.ResolutionTimeMinutes;

        if (response is > 0 && resolution is > 0 && resolution < response)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ResolutionMinutes"] = ["Resolution cannot be shorter than response."] });
        }

        request.ApplyTo(sla);
        sla.Status = Stored(request.Status) ?? sla.Status;

        if (DateOrderError(sla) is { } dateError)
        {
            return dateError;
        }

        sla.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        sla.UpdatedAt = DateTime.UtcNow;
        Record(sla, sla.UpdatedBy, "Updated");

        if (!await repository.UpdateAsync(sla.Id, sla, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Updated, cancellationToken);

        return Results.Ok(context!.ToResponse(sla));
    }

    /// <summary>Activate / Deactivate.</summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateSlaStatusRequest request,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (Stored(request.Status) is not { } status)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status must be Active or Inactive."] });
        }

        var (sla, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (sla is null)
        {
            return error!;
        }

        var previous = SlaStatuses.Effective(sla, DateTime.UtcNow);
        sla.Status = status;
        sla.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        sla.UpdatedAt = DateTime.UtcNow;
        Record(sla, sla.UpdatedBy, $"Status changed from {previous} to {status}");

        if (!await repository.UpdateAsync(sla.Id, sla, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Updated, cancellationToken);

        return Results.Ok(context!.ToResponse(sla));
    }

    /// <summary>Copy: a new Active SLA with the same targets, named "… (Copy)", effective today with no expiry.</summary>
    private static async Task<IResult> DuplicateSlaAsync(
        string id,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateSlaRequest? request = null)
    {
        var (source, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var name = SaveSlaRequest.Clean(request?.SlaName);

        if (name is not null && NameTwin(context!.Slas, name, null) is { } twin)
        {
            return NameTaken(twin);
        }

        if (name is null)
        {
            name = $"{source.SlaName} (Copy)";

            for (var n = 2; NameTwin(context!.Slas, name, null) is not null; n++)
            {
                name = $"{source.SlaName} (Copy {n})";
            }
        }

        var copy = new SlaMasterEntity
        {
            SlaId = await repository.GetNextCodeAsync(source.ClientId, SlaDefaults.Abbreviation(source.SlaType, source.SlaName), cancellationToken),
            SlaName = name,
            SlaType = source.SlaType,
            ApplicableTo = source.ApplicableTo,
            Department = source.Department,
            Priority = source.Priority,
            ResponseTimeMinutes = source.ResponseTimeMinutes,
            ResolutionTimeMinutes = source.ResolutionTimeMinutes,
            WorkType = source.WorkType,
            EffectiveFrom = DateTime.UtcNow.Date,
            Description = source.Description,
            EscalationLevel1 = source.EscalationLevel1,
            EscalationLevel2 = source.EscalationLevel2,
            EscalationLevel3 = source.EscalationLevel3,
            AssetTypes = [.. source.AssetTypes],
            Departments = [.. source.Departments],
            Locations = [.. source.Locations],
            ServiceCategory = source.ServiceCategory,
            ApplicableFor = [.. source.ApplicableFor],
            Rules = source.Rules.Select(r => new SlaRule { Stage = r.Stage, TargetMinutes = r.TargetMinutes, MeasureFrom = r.MeasureFrom, BusinessHours = r.BusinessHours }).ToList(),
            Escalations = source.Escalations.Select(e => new SlaEscalation { Level = e.Level, AfterMinutes = e.AfterMinutes, EscalateTo = e.EscalateTo, Email = e.Email, Push = e.Push }).ToList(),
            Status = SlaStatuses.Active,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = currentUser.GetCurrentUser()?.UserName ?? request?.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        SlaSync.Apply(copy, rulesSent: false, escalationsSent: false);
        Record(copy, copy.CreatedBy, $"Created as a copy of {source.SlaId}");
        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.SlaId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/sla-masters/{copy.Id}", SlaResponse.From(copy, null, 0, DateTime.UtcNow));
    }

    /// <summary>Delete. Refused (409) while a job template still uses the SLA.</summary>
    private static async Task<IResult> DeleteSlaAsync(
        string id,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (sla, context, error) = await LoadOneAsync(id, repository, templates, jobOrders, currentUser, cancellationToken);

        if (sla is null)
        {
            return error!;
        }

        if (context!.LinkedTemplates.GetValueOrDefault(sla.Id) is var linked and > 0)
        {
            return Results.Conflict(new { message = $"{sla.SlaId} is used by {linked} job template(s). Choose another SLA there first." });
        }

        if (!await repository.SoftDeleteAsync(sla.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Deletes the selected SLAs that no job template uses; returns the deleted count and the codes kept.</summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteSlasRequest request,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one SLA."] });
        }

        var clientId = ClientOf(currentUser);
        var selected = (await repository.GetAllForClientAsync(clientId, cancellationToken))
            .Where(s => request.Ids.Contains(s.Id))
            .ToList();

        var inUse = (await templates.GetBySlaMasterIdsAsync(clientId, selected.Select(s => s.Id).ToList(), cancellationToken))
            .Select(t => t.SlaMasterId)
            .OfType<string>()
            .ToHashSet();

        var deletable = selected.Where(s => !inUse.Contains(s.Id)).ToList();

        var deleted = await repository.SoftDeleteManyAsync(
            deletable.Select(s => s.Id).ToList(),
            clientId,
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        foreach (var sla in deletable)
        {
            await eventLogger.LogAsync(EntityName, sla.Id, sla.SlaId, EventAction.Deleted, cancellationToken);
        }

        return Results.Ok(new
        {
            deleted,
            keptInUse = selected.Where(s => inUse.Contains(s.Id)).Select(s => s.SlaId)
        });
    }

    // ------------------------------------------------------------------ helpers

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    private static void Record(SlaMasterEntity sla, string? by, string action) =>
        sla.History.Add(new SlaHistoryEntry { At = DateTime.UtcNow, By = by, Action = action });

    private static bool Visible(SlaMasterEntity s, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !s.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || s.ClientId == clientId);
    }

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static string? Stored(string? status) =>
        SlaStatuses.Normalize(status) is { } s && SlaStatuses.Stored.Contains(s) ? s : null;

    /// <summary>Loads the client's SLAs, the templates that use them and the job orders of those templates, and measures each SLA.</summary>
    private static async Task<Context> LoadAsync(
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var slas = await repository.GetAllForClientAsync(clientId, cancellationToken);
        var byId = slas.ToDictionary(s => s.Id);

        var linkedTemplates = (await templates.GetBySlaMasterIdsAsync(clientId, byId.Keys.ToList(), cancellationToken))
            .Where(t => t.SlaMasterId is not null)
            .ToList();

        var templateToSla = linkedTemplates.ToDictionary(t => t.Id, t => t.SlaMasterId!);

        var orders = await jobOrders.GetByTemplateIdsAsync(
            clientId, templateToSla.Keys.ToList(), SlaPerformanceCalculator.MonthStart(now).AddDays(-31), cancellationToken);

        var performance = orders
            .Where(o => o.TemplateId is not null && templateToSla.ContainsKey(o.TemplateId))
            .GroupBy(o => templateToSla[o.TemplateId!])
            .Where(g => byId.ContainsKey(g.Key))
            .ToDictionary(g => g.Key, g => SlaPerformanceCalculator.Measure(byId[g.Key], g, now));

        var counts = linkedTemplates.GroupBy(t => t.SlaMasterId!).ToDictionary(g => g.Key, g => g.Count());

        return new Context(slas, performance, counts, now);
    }

    private static async Task<(SlaMasterEntity? Sla, Context? Context, IResult? Error)> LoadOneAsync(
        string id,
        ISlaMasterRepository repository,
        IJobMasterRepository templates,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, null, Results.BadRequest(new { message = "Invalid SLA id." }));
        }

        var context = await LoadAsync(repository, templates, jobOrders, ClientOf(currentUser), cancellationToken);
        var sla = context.Slas.FirstOrDefault(s => s.Id == id);

        return sla is null ? (null, null, Results.NotFound()) : (sla, context, null);
    }

    private static List<SlaResponse> Filter(
        Context context,
        string? search,
        string? slaType,
        string? applicableTo,
        string? department,
        string? priority,
        string? status,
        string? assetType = null)
    {
        static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        IEnumerable<SlaResponse> rows = context.Slas.Select(context.ToResponse);

        if (!string.IsNullOrWhiteSpace(slaType))
        {
            rows = rows.Where(r => Same(r.SlaType, slaType));
        }

        if (!string.IsNullOrWhiteSpace(applicableTo))
        {
            rows = rows.Where(r => Same(r.ApplicableTo, applicableTo));
        }

        if (!string.IsNullOrWhiteSpace(department))
        {
            rows = rows.Where(r => Same(r.Department, department) || r.Departments?.Any(d => Same(d, department)) == true);
        }

        // Asset Type: one of the SLA's asset types (older SLAs: their Applicable To).
        if (!string.IsNullOrWhiteSpace(assetType))
        {
            rows = rows.Where(r => r.AssetTypes?.Any(t => Same(t, assetType)) == true || Same(r.ApplicableTo, assetType));
        }

        if (!string.IsNullOrWhiteSpace(priority))
        {
            rows = rows.Where(r => Same(r.Priority, priority));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            rows = string.Equals(status.Trim(), "Expiring", StringComparison.OrdinalIgnoreCase)
                ? rows.Where(r => r.IsExpiring)
                : rows.Where(r => Same(r.Status, status));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            bool Has(string? value) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

            rows = rows.Where(r => Has(r.SlaCode) || Has(r.SlaName) || Has(r.SlaType) || Has(r.ApplicableTo)
                || Has(r.Department) || Has(r.WorkType) || Has(r.Description) || Has(r.ServiceCategory));
        }

        return rows.ToList();
    }

    private static List<SlaResponse> Sort(List<SlaResponse> rows, string? sortBy, bool descending)
    {
        var text = StringComparer.OrdinalIgnoreCase;

        IOrderedEnumerable<SlaResponse> ordered = sortBy?.Trim().ToLowerInvariant() switch
        {
            "slaname" or "name" => Order(rows, r => r.SlaName, text, descending),
            "slatype" or "type" => Order(rows, r => r.SlaType, text, descending),
            "applicableto" => Order(rows, r => r.ApplicableTo, text, descending),
            "owner" or "department" => Order(rows, r => r.Department, text, descending),
            "priority" => Order(rows, r => PriorityRank(r.Priority), Comparer<int>.Default, descending),
            "responsetime" or "response" => Order(rows, r => r.ResponseTimeMinutes ?? int.MaxValue, Comparer<int>.Default, descending),
            "resolutiontime" or "resolution" => Order(rows, r => r.ResolutionTimeMinutes ?? int.MaxValue, Comparer<int>.Default, descending),
            "compliance" or "compliancemtd" => Order(rows, r => r.ComplianceMtd ?? -1, Comparer<double>.Default, descending),
            "status" => Order(rows, r => r.Status, text, descending),
            "expireson" => Order(rows, r => r.ExpiresOn ?? DateTime.MaxValue, Comparer<DateTime>.Default, descending),
            "createdat" => Order(rows, r => r.CreatedAt, Comparer<DateTime?>.Default, descending),
            _ => Order(rows, r => r.SlaCode, text, descending)
        };

        return ordered.ThenBy(r => r.SlaCode, text).ToList();
    }

    /// <summary>Critical first.</summary>
    private static int PriorityRank(string? priority) =>
        Array.FindIndex(SlaDefaults.Priorities, p => string.Equals(p, priority, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : SlaDefaults.Priorities.Length;

    private static IOrderedEnumerable<SlaResponse> Order<TKey>(
        IEnumerable<SlaResponse> rows, Func<SlaResponse, TKey> key, IComparer<TKey> comparer, bool descending) =>
        descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    private static List<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> inUse) =>
        defaults
            .Concat(inUse.OfType<string>().Where(v => v.Trim().Length > 0).Select(v => v.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static SlaMasterEntity? NameTwin(IEnumerable<SlaMasterEntity> slas, string name, string? excludeId) =>
        slas.FirstOrDefault(s => s.Id != excludeId && string.Equals(s.SlaName?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IResult? DateOrderError(SlaMasterEntity sla) =>
        sla.EffectiveFrom is { } from && sla.ExpiresOn is { } to && to < from
            ? Results.ValidationProblem(new Dictionary<string, string[]> { ["ExpiresOn"] = ["Expiry cannot be before the effective date."] })
            : null;

    private static IResult NameTaken(SlaMasterEntity twin) =>
        Results.Conflict(new { message = $"An SLA named '{twin.SlaName}' already exists ({twin.SlaId})." });

    private static IResult CodeTaken(string code) =>
        Results.Conflict(new { message = $"SLA code '{code}' is already in use." });
}
