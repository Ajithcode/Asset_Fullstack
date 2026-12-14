namespace A360.Wip.Domain.Entities;

/// <summary>Pure routing rules over a list of process stages: validation, duration, prerequisites, next stage, weights.</summary>
public static class ProcessRouting
{
    /// <summary>The stages a stage waits for: its DependsOn, else the previous stage by sequence.</summary>
    public static IReadOnlyList<int> PrerequisitesOf(RoutedStage stage, IReadOnlyList<RoutedStage> stages)
    {
        if (stage.DependsOn.Count > 0)
        {
            return stage.DependsOn;
        }

        var previous = stages
            .Where(s => s.Sequence < stage.Sequence || (s.Sequence == stage.Sequence && s.StageNo < stage.StageNo))
            .OrderByDescending(s => s.Sequence)
            .ThenByDescending(s => s.StageNo)
            .FirstOrDefault();

        return previous is null ? [] : [previous.StageNo];
    }

    /// <summary>
    /// Estimated duration in minutes along the longest prerequisite path. For a purely sequential process this is the
    /// sum of the stage durations; parallel branches only count their longest branch. Failure / rework routes are excluded.
    /// </summary>
    public static int EstimateDuration(IReadOnlyList<RoutedStage> stages)
    {
        if (stages.Count == 0)
        {
            return 0;
        }

        var byNo = stages.ToDictionary(s => s.StageNo);
        var finish = new Dictionary<int, int>();
        var visiting = new HashSet<int>();

        int FinishOf(int no)
        {
            if (finish.TryGetValue(no, out var known)) return known;
            if (!byNo.TryGetValue(no, out var stage) || !visiting.Add(no)) return 0; // missing or cyclic: validation reports it

            var start = PrerequisitesOf(stage, stages).Select(FinishOf).DefaultIfEmpty(0).Max();
            visiting.Remove(no);
            return finish[no] = start + Math.Max(0, stage.PlannedDurationMinutes);
        }

        return stages.Max(s => FinishOf(s.StageNo));
    }

    /// <summary>Validation errors of a stage list, keyed like the API's validation problems.</summary>
    public static Dictionary<string, string[]> Validate(IReadOnlyList<RoutedStage> stages)
    {
        var errors = new Dictionary<string, List<string>>();
        void Add(string key, string message)
        {
            if (!errors.TryGetValue(key, out var list)) errors[key] = list = [];
            list.Add(message);
        }

        var numbers = stages.Select(s => s.StageNo).ToList();

        foreach (var duplicate in numbers.GroupBy(n => n).Where(g => g.Count() > 1))
        {
            Add("Stages", $"Stage No. {duplicate.Key} is used more than once.");
        }

        var known = numbers.ToHashSet();

        foreach (var stage in stages)
        {
            var key = $"Stages[{stage.StageNo}]";

            if (stage.StageNo <= 0) Add(key, "Stage No. must be greater than 0.");
            if (string.IsNullOrWhiteSpace(stage.StageName)) Add(key, "Stage Name is required.");
            if (ProcessStageTypes.Normalize(stage.StageType) is null) Add(key, $"Stage Type must be one of: {string.Join(", ", ProcessStageTypes.All)}.");
            if (ProcessRoutingTypes.Normalize(stage.RoutingType) is null) Add(key, $"Routing Type must be one of: {string.Join(", ", ProcessRoutingTypes.All)}.");
            if (stage.PlannedDurationMinutes < 0) Add(key, "Planned duration cannot be negative.");
            if (stage.Weight is < 0) Add(key, "Weight cannot be negative.");

            if (stage.MinDwellMinutes is { } min && stage.MaxDwellMinutes is { } max && min > max)
            {
                Add(key, "Minimum dwell time cannot exceed maximum dwell time.");
            }

            if (stage.NextStageOnPass is { } pass && !known.Contains(pass)) Add(key, $"Next stage on pass ({pass}) does not exist.");

            foreach (var dep in stage.DependsOn.Where(d => !known.Contains(d) || d == stage.StageNo))
            {
                Add(key, $"Depends-on stage {dep} is not a valid other stage.");
            }

            var failAction = StageFailActions.Normalize(stage.FailAction);

            if (!string.IsNullOrWhiteSpace(stage.FailAction) && failAction is null)
            {
                Add(key, $"Fail action must be one of: {string.Join(", ", StageFailActions.All)}.");
            }

            if (ProcessStageTypes.Quality.Contains(ProcessStageTypes.Normalize(stage.StageType)) && failAction is null)
            {
                Add(key, $"{stage.StageType} stage '{stage.StageName}' needs a failure / rejection route (Fail Action).");
            }

            if (failAction == StageFailActions.RouteToStage)
            {
                if (stage.NextStageOnFail is not { } fail) Add(key, "Next stage on fail is required when Fail Action is RouteToStage.");
                else if (!known.Contains(fail)) Add(key, $"Next stage on fail ({fail}) does not exist.");
                if (stage.ReworkLimit is null or <= 0) Add(key, "Set a rework limit (> 0) when failures are routed back for rework.");
            }
        }

        if (HasDependencyCycle(stages))
        {
            Add("Stages", "Stage dependencies form a cycle.");
        }

        var weighted = stages.Where(s => s.Weight is not null).Sum(s => s.Weight!.Value);

        if (weighted > 100.0001)
        {
            Add("Stages", $"Stage weights add up to {weighted:0.##}%; they cannot exceed 100%.");
        }

        return errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }

    /// <summary>Weights summing to 100: given weights are kept, blank ones share the remainder (by duration, else equally).</summary>
    public static Dictionary<int, double> ResolveWeights(IReadOnlyList<RoutedStage> stages)
    {
        var result = new Dictionary<int, double>();

        if (stages.Count == 0) return result;

        var given = stages.Where(s => s.Weight is not null).ToList();
        var blank = stages.Where(s => s.Weight is null).ToList();
        var remainder = Math.Max(0, 100 - given.Sum(s => s.Weight!.Value));

        foreach (var s in given) result[s.StageNo] = s.Weight!.Value;

        var totalMinutes = blank.Sum(s => Math.Max(0, s.PlannedDurationMinutes));

        foreach (var s in blank)
        {
            result[s.StageNo] = totalMinutes > 0
                ? remainder * Math.Max(0, s.PlannedDurationMinutes) / totalMinutes
                : remainder / blank.Count;
        }

        var sum = result.Values.Sum();

        if (sum > 0 && Math.Abs(sum - 100) > 0.0001)
        {
            foreach (var key in result.Keys.ToList()) result[key] = result[key] * 100 / sum;
        }

        return result;
    }

    /// <summary>
    /// The stage that follows on a pass: NextStageOnPass, else the next stage by sequence. Null at the end of the route.
    /// </summary>
    public static RoutedStage? NextOnPass(RoutedStage stage, IReadOnlyList<RoutedStage> stages)
    {
        if (stage.NextStageOnPass is { } next)
        {
            return stages.FirstOrDefault(s => s.StageNo == next);
        }

        return stages
            .Where(s => s.Sequence > stage.Sequence || (s.Sequence == stage.Sequence && s.StageNo > stage.StageNo))
            .OrderBy(s => s.Sequence)
            .ThenBy(s => s.StageNo)
            .FirstOrDefault();
    }

    private static bool HasDependencyCycle(IReadOnlyList<RoutedStage> stages)
    {
        var byNo = stages.GroupBy(s => s.StageNo).ToDictionary(g => g.Key, g => g.First());
        var state = new Dictionary<int, int>(); // 1 visiting, 2 done

        bool Visit(int no)
        {
            if (state.TryGetValue(no, out var s)) return s == 1;
            if (!byNo.TryGetValue(no, out var stage)) return false;

            state[no] = 1;
            if (stage.DependsOn.Any(Visit)) return true;
            state[no] = 2;
            return false;
        }

        return byNo.Keys.Any(Visit);
    }
}
