namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>
/// What a job still needs before it can run, and the mappings a bi-directional job uses each way. A job made from the
/// Create Flow or Create Sync Job form starts without field mapping; it is kept, shown as needing setup, and runs (by hand
/// or on its schedule) once mapped.
/// <para>Bi-directional jobs keep records in Asset360's shape: the mapping reads the outside system's record into
/// Asset360 fields (inbound), and the same mapping turned round sends changed Asset360 records out.</para>
/// </summary>
public static class SyncJobSetup
{
    public static List<string> Missing(SyncJob job)
    {
        var missing = new List<string>();
        if (job.Fields.Count == 0) missing.Add("the field mapping");
        if (string.IsNullOrEmpty(job.KeyField)) missing.Add("the key field");
        if (job.Direction == IntegrationDirections.Outbound && job.EndpointCode is null) missing.Add("the API each record is sent to");
        if (job.Direction == IntegrationDirections.BiDirectional && job.OutboundEndpointCode is null) missing.Add("the API changed Asset360 records are sent to");
        return missing;
    }

    public static bool Ready(SyncJob job) => Missing(job).Count == 0;

    /// <summary>A run would do something: set up, and an API to pull from or send to.</summary>
    public static bool Runnable(SyncJob job) => Ready(job) && (job.Direction != IntegrationDirections.Inbound || job.EndpointCode is not null);

    /// <summary>When the job should next run on its own (null: not scheduled, or not ready).</summary>
    public static DateTime? NextRun(SyncJob job, DateTime now) =>
        job.Status == SyncJobStatus.Active && Runnable(job) ? SyncSchedule.Next(job, now) : null;

    /// <summary>Bi-directional: the mapping for Asset360 records handed to the job (their own fields, as kept).</summary>
    public static List<IntegrationFieldMapping> StageFields(SyncJob job) =>
        job.Direction != IntegrationDirections.BiDirectional ? job.Fields
        : job.Fields.Select(f => f.Target).Distinct().Select(target => new IntegrationFieldMapping
        {
            Source = target, Target = target, Required = job.Fields.Any(f => f.Target == target && f.Required) || target == job.KeyField
        }).ToList();

    /// <summary>Bi-directional: the mapping turned round, Asset360 field → outside field (constants, defaults, formulas and lookups stay behind; value and code maps are read backwards).</summary>
    public static List<IntegrationFieldMapping> SendFields(SyncJob job) =>
        job.Fields.Where(f => f.Source is not null && IntegrationText.IsTargetPath(f.Source) && f.Transform is not (IntegrationTransforms.Constant or IntegrationTransforms.Default or IntegrationTransforms.Formula or IntegrationTransforms.Lookup))
            .Select(f => new IntegrationFieldMapping
            {
                Source = f.Target, Target = f.Source!,
                Transform = f.Transform is IntegrationTransforms.Trim or IntegrationTransforms.ValueMap or IntegrationTransforms.CodeMap ? f.Transform : IntegrationTransforms.None,
                Value = f.Transform is IntegrationTransforms.ValueMap or IntegrationTransforms.CodeMap
                    ? string.Join("; ", IntegrationMapper.Pairs(f.Value).Where(p => p.From != "*" && p.To.Length > 0).Select(p => $"{p.To}={p.From}")) : null
            }).ToList();
}
