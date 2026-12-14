using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// Turns the Process Master and its stages (Process Stage / Routing screen) into the immutable routing a Job Order
/// runs on. On release the process's current, non-Inactive stages are mapped to <see cref="RoutedStage"/>s, validated,
/// and pinned as a <see cref="ProcessVersion"/>: the latest snapshot is reused when nothing changed, else a new one is
/// taken. Orders already running keep the version they were released with, whatever is edited later.
/// </summary>
public sealed class ProcessVersioning
{
    private readonly IProcessMasterRepository _processes;
    private readonly IProcessStageRepository _stages;
    private readonly IWipStore<ProcessVersion> _versions;

    public ProcessVersioning(IProcessMasterRepository processes, IProcessStageRepository stages, IWipStore<ProcessVersion> versions)
    {
        _processes = processes;
        _stages = stages;
        _versions = versions;
    }

    public IWipStore<ProcessVersion> Versions => _versions;

    /// <summary>The version an order released now would run on (taking a new snapshot when the stages changed).</summary>
    public async Task<OperationResult<ProcessVersion>> PinAsync(string processId, string? clientId, string? userName, CancellationToken ct)
    {
        var process = await _processes.GetByIdAsync(processId, ct);

        if (process is null || process.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && process.ClientId is not null && process.ClientId != clientId))
        {
            return OperationResult<ProcessVersion>.Conflict("The template's Process Master no longer exists.");
        }

        if (JobTemplateStatuses.Normalize(process.Status) != JobTemplateStatuses.Active)
        {
            return OperationResult<ProcessVersion>.Conflict($"Process {process.ProcessCode} is {process.Status ?? JobTemplateStatuses.Draft}; activate it before releasing orders on it.");
        }

        var stages = (await _stages.GetByProcessAsync(process.Id, ct))
            .Where(s => !s.IsDeleted && JobTemplateStatuses.Normalize(s.Status) != JobTemplateStatuses.Inactive)
            .ToList();

        if (stages.Count == 0)
        {
            return OperationResult<ProcessVersion>.Conflict($"Process {process.ProcessCode} has no stages. Add them under Process Stage / Routing.");
        }

        var routed = Map(stages);
        var errors = ProcessRouting.Validate(routed);

        if (errors.Count > 0)
        {
            return OperationResult<ProcessVersion>.Invalid(errors.ToDictionary(e => $"Process {process.ProcessCode} {e.Key}", e => e.Value));
        }

        var fingerprint = Fingerprint(routed, process.SlaTargetMinutes);
        var latest = await _versions.FirstOrDefaultAsync(
            _versions.Filter.Eq(x => x.ProcessId, process.Id),
            Builders<ProcessVersion>.Sort.Descending(x => x.Version),
            ct);

        if (latest is not null && latest.Fingerprint == fingerprint)
        {
            return OperationResult<ProcessVersion>.Success(latest);
        }

        var version = await _versions.CreateAsync(new ProcessVersion
        {
            ProcessId = process.Id,
            ProcessCode = process.ProcessCode,
            ProcessName = process.ProcessName,
            Version = (latest?.Version ?? 0) + 1,
            VersionLabel = process.Version,
            AllowParallel = routed.Any(s => s.DependsOn.Count > 0),
            EstimatedDurationMinutes = ProcessRouting.EstimateDuration(routed),
            SlaTargetMinutes = process.SlaTargetMinutes,
            Stages = routed,
            Fingerprint = fingerprint,
            Notes = latest is null ? "First release" : $"Stages changed since v{latest.Version}",
            Status = "Published",
            ClientId = process.ClientId,
            TenantId = process.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return OperationResult<ProcessVersion>.Success(version);
    }

    /// <summary>
    /// Maps Process Stage documents to routed stages. Stage numbers come from STG-NN (by sequence when unparsable);
    /// Auto routing gives the pass route; a Conditional rule whose value is a fail / reject result gives the rework
    /// route (RouteToStage), its pass / default rule the pass route. Inspection stages without a fail route hold the job.
    /// </summary>
    public static List<RoutedStage> Map(IReadOnlyList<ProcessStage> stages)
    {
        var ordered = stages.OrderBy(s => s.Sequence).ThenBy(s => s.StageNo, StringComparer.OrdinalIgnoreCase).ToList();
        var numbers = new Dictionary<string, int>();
        var used = new HashSet<int>();

        foreach (var stage in ordered)
        {
            var digits = new string(stage.StageNo.Where(char.IsDigit).ToArray());
            var no = int.TryParse(digits, out var n) && n > 0 && !used.Contains(n) ? n : Enumerable.Range(1, 10_000).First(i => !used.Contains(i));
            used.Add(no);
            numbers[stage.Id] = no;
        }

        int? NoOfId(string? id) => id is not null && numbers.TryGetValue(id, out var n) ? n : null;

        int? NoOfCode(string? code) =>
            code is null ? null : ordered.FirstOrDefault(s => string.Equals(s.StageNo, code.Trim(), StringComparison.OrdinalIgnoreCase)) is { } s ? numbers[s.Id] : null;

        int? Target(string? id, string? code) => NoOfId(id) ?? NoOfCode(code);

        static bool IsFailValue(string? value) =>
            value?.Trim().ToLowerInvariant() is "fail" or "failed" or "reject" or "rejected" or "ng" or "no go" or "rework";

        return ordered.Select(stage =>
        {
            var routing = StageRoutingTypes.Normalize(stage.RoutingType) ?? StageRoutingTypes.Auto;
            int? pass = null;
            int? fail = null;

            if (routing == StageRoutingTypes.Conditional)
            {
                var failRule = stage.RoutingRules.FirstOrDefault(r => IsFailValue(r.Value) || IsFailValue(r.Label));
                var passRule = stage.RoutingRules.FirstOrDefault(r => r != failRule && !r.IsDefault) ?? stage.RoutingRules.FirstOrDefault(r => r.IsDefault && r != failRule);
                fail = failRule is null ? null : Target(failRule.NextStageId, failRule.NextStageNo);
                pass = passRule is null ? null : Target(passRule.NextStageId, passRule.NextStageNo);
            }
            else if (routing is StageRoutingTypes.Auto or StageRoutingTypes.Approval)
            {
                pass = Target(stage.NextStageId, stage.NextStageNo);
            }

            fail = NoOfCode(stage.ReworkStageNo) ?? fail;

            var failAction = StageFailActions.Normalize(stage.FailAction)
                ?? (fail is not null ? StageFailActions.RouteToStage : null);

            var type = stage.StageType?.Trim().ToLowerInvariant() switch
            {
                "inspection" => ProcessStageTypes.Inspection,
                _ when routing == StageRoutingTypes.Approval || stage.RequiresApproval => ProcessStageTypes.Approval,
                _ => ProcessStageTypes.Operation
            };

            if (ProcessStageTypes.Quality.Contains(type) && failAction is null)
            {
                failAction = StageFailActions.Hold;
            }

            if (failAction == StageFailActions.RouteToStage && fail is null)
            {
                failAction = StageFailActions.Hold; // a rework route without a target holds the job instead
            }

            return new RoutedStage
            {
                StageNo = numbers[stage.Id],
                StageName = stage.StageName,
                StageType = type,
                Sequence = stage.Sequence,
                PlannedDurationMinutes = Math.Max(0, stage.PlannedDurationMinutes),
                Weight = stage.Weight,
                EntryCriteria = stage.EntryCriteria,
                ExitCriteria = stage.ExitCriteria,
                RoutingType = routing == StageRoutingTypes.Conditional ? ProcessRoutingTypes.Conditional : ProcessRoutingTypes.Manual,
                NextStageOnPass = pass,
                FailAction = failAction,
                NextStageOnFail = failAction == StageFailActions.RouteToStage ? fail : null,
                ReworkLimit = failAction == StageFailActions.RouteToStage ? stage.ReworkLimit is > 0 ? stage.ReworkLimit : 1 : stage.ReworkLimit,
                DependsOn = stage.DependsOn.Select(NoOfCode).OfType<int>().Where(n => n != numbers[stage.Id]).Distinct().ToList(),
                WorkCenterId = stage.WorkCenterId,
                StationId = stage.StationId,
                ExpectedEntryZoneId = stage.ExpectedEntryZoneId,
                ExpectedExitZoneId = stage.ExpectedExitZoneId,
                Tasks = stage.Tasks.OrderBy(t => t.Sequence).Select((t, i) => new RoutedStageTask
                {
                    Sequence = t.Sequence > 0 ? t.Sequence : i + 1,
                    TaskMasterId = t.TaskMasterId,
                    TaskName = t.TaskName,
                    IsMandatory = t.IsMandatory,
                    EstimatedDurationMinutes = t.EstimatedMinutes > 0 ? t.EstimatedMinutes : null,
                    ExecutionMethod = string.IsNullOrWhiteSpace(t.ExecutionMethod) ? "ManualConfirmation" : t.ExecutionMethod.Trim(),
                    RequiresEvidence = t.RequiresEvidence
                }).ToList(),
                RequiredSkills = stage.RequiredSkills.ToList(),
                RequiredPermitTypes = stage.RequiredPermitTypes.ToList(),
                Capacity = stage.Capacity,
                MinDwellMinutes = stage.MinDwellMinutes,
                MaxDwellMinutes = stage.MaxDwellMinutes,
                MaxQueueMinutes = stage.MaxQueueMinutes,
                SlaMinutes = stage.SlaTargetMinutes > 0 ? stage.SlaTargetMinutes : null,
                RequiresEvidence = stage.RequiresEvidence,
                OverrideRequiresApproval = stage.OverrideRequiresApproval,
                StartOnEvents = stage.StartOnEvents.Select(e => DeviceEventTypes.Normalize(e) ?? e).ToList(),
                CompleteOnEvents = stage.CompleteOnEvents.Select(e => DeviceEventTypes.Normalize(e) ?? e).ToList()
            };
        }).ToList();
    }

    private static string Fingerprint(IReadOnlyList<RoutedStage> stages, int slaTargetMinutes)
    {
        var json = JsonSerializer.Serialize(new { stages, slaTargetMinutes });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
