using System.Globalization;

namespace A360.SharedPlatform.Api.WorkflowEngine.WorkflowBuilder;

/// <param name="Severity">Error (publishing is refused) or Warning.</param>
public sealed record WorkflowValidationIssue(string Severity, string? StepKey, string Message)
{
    public const string Error = "Error";
    public const string Warning = "Warning";
}

/// <summary>
/// Checks a workflow design before it is published, so every run can always move on: one Start, at least one End,
/// known step types and assignees, every arrow between existing steps, a sure route for every outcome of every step,
/// every step reachable from Start and able to reach an End, and no loop made only of steps the run passes by itself.
/// </summary>
public static class WorkflowGraphValidator
{
    public const int MaxSteps = 200;

    public static IReadOnlyList<WorkflowValidationIssue> Validate(WorkflowGraph graph)
    {
        var issues = new List<WorkflowValidationIssue>();
        void Error(string? step, string message) => issues.Add(new(WorkflowValidationIssue.Error, step, message));
        void Warn(string? step, string message) => issues.Add(new(WorkflowValidationIssue.Warning, step, message));

        if (graph.Steps.Count == 0)
        {
            Error(null, "Add at least a Start and an End step.");
            return issues;
        }

        if (graph.Steps.Count > MaxSteps)
        {
            Error(null, $"A workflow can have at most {MaxSteps} steps.");
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in graph.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Key))
            {
                Error(null, $"Step \"{step.Name}\" needs a key.");
                continue;
            }

            if (!keys.Add(step.Key))
            {
                Error(step.Key, $"Step key \"{step.Key}\" is used more than once.");
            }

            if (string.IsNullOrWhiteSpace(step.Name)) Error(step.Key, "Step needs a name.");
            if (!WorkflowStepTypes.All.Contains(step.Type)) Error(step.Key, $"Step type must be one of {string.Join(", ", WorkflowStepTypes.All)}.");
        }

        var starts = graph.Steps.Where(s => s.Type == WorkflowStepTypes.Start).ToList();
        if (starts.Count != 1) Error(null, "A workflow needs exactly one Start step.");
        if (!graph.Steps.Any(s => s.Type == WorkflowStepTypes.End)) Error(null, "A workflow needs at least one End step.");

        foreach (var transition in graph.Transitions)
        {
            var from = graph.Step(transition.From);
            var to = graph.Step(transition.To);
            var label = $"{transition.From} → {transition.To}";
            if (from is null) Error(null, $"Arrow {label} starts at a step that doesn't exist.");
            if (to is null) Error(null, $"Arrow {label} ends at a step that doesn't exist.");
            if (to?.Type == WorkflowStepTypes.Start) Error(to.Key, "No arrow may lead back into the Start step.");
            if (from is not null && !string.IsNullOrWhiteSpace(transition.Outcome)
                && !from.AllowedOutcomes.Contains(transition.Outcome.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                Error(from.Key, from.AllowedOutcomes.Count == 0
                    ? $"Arrow {label} names outcome \"{transition.Outcome}\", but a {from.Type} step has no outcomes."
                    : $"Arrow {label} names outcome \"{transition.Outcome}\"; this step's outcomes are {string.Join(", ", from.AllowedOutcomes)}.");
            }

            if (transition.Condition is { } condition)
            {
                if (string.IsNullOrWhiteSpace(condition.Field)) Error(transition.From, $"The condition on arrow {label} needs a field.");
                if (!WorkflowConditionOperators.All.Contains(condition.Operator)) Error(transition.From, $"The condition on arrow {label} has unknown operator \"{condition.Operator}\".");
                else if (condition.Operator is not (WorkflowConditionOperators.Exists or WorkflowConditionOperators.NotExists) && condition.Value is null)
                    Error(transition.From, $"The condition on arrow {label} needs a value.");
            }
        }

        foreach (var step in graph.Steps.Where(s => !string.IsNullOrWhiteSpace(s.Key)))
        {
            ValidateStep(graph, step, Error, Warn);
        }

        if (starts.Count == 1 && issues.All(i => i.Severity != WorkflowValidationIssue.Error))
        {
            ValidateFlow(graph, starts[0], Error);
        }

        return issues;
    }

    private static void ValidateStep(WorkflowGraph graph, WorkflowStep step, Action<string?, string> error, Action<string?, string> warn)
    {
        var outgoing = graph.From(step.Key).ToList();
        switch (step.Type)
        {
            case WorkflowStepTypes.Start:
                if (outgoing.Count != 1 || outgoing[0].Condition is not null || !string.IsNullOrWhiteSpace(outgoing[0].Outcome))
                    error(step.Key, "The Start step needs exactly one plain arrow (no outcome or condition).");
                break;

            case WorkflowStepTypes.End:
                if (outgoing.Count > 0) error(step.Key, "An End step can't have arrows going out.");
                if (step.EndResult is not null && !WorkflowInstanceStatus.EndResults.Contains(step.EndResult))
                    error(step.Key, $"End result must be {string.Join(" or ", WorkflowInstanceStatus.EndResults)}.");
                break;

            case WorkflowStepTypes.Condition:
                if (outgoing.Any(t => !string.IsNullOrWhiteSpace(t.Outcome))) error(step.Key, "Arrows from a Condition step can't name an outcome.");
                if (!outgoing.Any(t => t.Condition is null)) error(step.Key, "A Condition step needs one default arrow (without a condition) for when nothing matches.");
                if (outgoing.Count(t => t.Condition is null) > 1) warn(step.Key, "Only the first default arrow of a Condition step is ever taken.");
                break;

            case WorkflowStepTypes.Automatic:
            case WorkflowStepTypes.Timer:
                if (outgoing.Count != 1 || outgoing[0].Condition is not null || !string.IsNullOrWhiteSpace(outgoing[0].Outcome))
                    error(step.Key, step.Kind == WorkflowStepKinds.Parallel
                        ? $"\"{step.Name}\" needs exactly one plain arrow going out: branches running side by side aren't supported."
                        : $"\"{step.Name}\" needs exactly one plain arrow going out (no outcome or condition).");
                if (step.Type == WorkflowStepTypes.Timer && step.SlaHours is not (> 0 and <= 24 * 365)) error(step.Key, "Say how long the timer waits (more than 0 and at most 8760 hours).");
                foreach (var person in step.Assignees) ValidateAssignee(step.Key, person, error);
                if (step.Kind is "system" or "service" or "integration" or "data")
                    warn(step.Key, $"\"{step.Name}\" is noted in the run's history and passed; it doesn't do anything outside the workflow.");
                break;

            case WorkflowStepTypes.Approval:
            case WorkflowStepTypes.Task:
                ValidatePeopleStep(step, outgoing, error);
                break;
        }
    }

    private static void ValidatePeopleStep(WorkflowStep step, List<WorkflowTransition> outgoing, Action<string?, string> error)
    {
        if (step.Actions.Any(a => !WorkflowStepActions.All.Contains(a))) error(step.Key, $"Actions are {string.Join(", ", WorkflowStepActions.All)}.");
        if (step.Type == WorkflowStepTypes.Approval && !WorkflowStepActions.Allows(step.Actions, WorkflowStepActions.Approve)) error(step.Key, "An approval step must offer Approve.");
        if (step.ReminderHours is < 0 or > 24 * 365) error(step.Key, "The reminder is 0 to 8760 hours before the due time.");
        if (step.Assignees.Count == 0) error(step.Key, "Say who acts on this step (a role, a user, the requester or a data field).");
        foreach (var assignee in step.Assignees.Concat(step.Escalations.SelectMany(e => e.To)))
        {
            ValidateAssignee(step.Key, assignee, error);
        }

        if (step.Type == WorkflowStepTypes.Approval && step.ApprovalMode is not null && !WorkflowApprovalModes.Values.Contains(step.ApprovalMode))
            error(step.Key, $"Approval mode must be {string.Join(" or ", WorkflowApprovalModes.Values)}.");
        if (step.Type == WorkflowStepTypes.Task
            && step.Outcomes.Any(o => string.IsNullOrWhiteSpace(o) || o.Length > 50))
            error(step.Key, "Task outcomes must be 1–50 characters.");
        if (step.Outcomes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != step.Outcomes.Count)
            error(step.Key, "Each outcome may be listed once.");
        if (step.SlaHours is { } sla && (sla <= 0 || sla > 24 * 365)) error(step.Key, "SLA hours must be more than 0 and at most a year.");
        if (step.Escalations.Count > 0 && step.SlaHours is null) error(step.Key, "Escalations need an SLA on the step (they count from its due time).");
        if (step.SlaCalendarCode is { } calendar)
        {
            if (step.SlaHours is null) error(step.Key, "A working calendar needs SLA hours on the step to count.");
            if (calendar.Length > 50) error(step.Key, "The working calendar code is at most 50 characters.");
        }

        foreach (var level in step.Escalations)
        {
            if (level.AfterHours < 0) error(step.Key, "Escalation hours can't be negative.");
            if (!WorkflowEscalationActions.All.Contains(level.Action)) error(step.Key, $"Escalation action must be {string.Join(" or ", WorkflowEscalationActions.All)}.");
            if (level.To.Count == 0) error(step.Key, "Each escalation level needs someone to escalate to.");
        }

        foreach (var outcome in step.AllowedOutcomes)
        {
            // A sure route: an arrow for this outcome (or for any outcome) that has no condition.
            if (!outgoing.Any(t => t.Condition is null && (string.IsNullOrWhiteSpace(t.Outcome) || t.Outcome.Trim().Equals(outcome, StringComparison.OrdinalIgnoreCase))))
            {
                error(step.Key, $"Add an arrow without a condition for outcome \"{outcome}\" (it may be the only way on).");
            }
        }
    }

    private static void ValidateAssignee(string stepKey, WorkflowAssignee assignee, Action<string?, string> error)
    {
        if (!WorkflowAssigneeTypes.All.Contains(assignee.Type))
        {
            error(stepKey, $"Assignee type must be one of {string.Join(", ", WorkflowAssigneeTypes.All)}.");
        }
        else if (WorkflowAssigneeTypes.NeedsValue(assignee.Type) && string.IsNullOrWhiteSpace(assignee.Value))
        {
            error(stepKey, $"A {assignee.Type} assignee needs a value.");
        }
    }

    private static void ValidateFlow(WorkflowGraph graph, WorkflowStep start, Action<string?, string> error)
    {
        // Every step reachable from Start.
        var reached = Walk(start.Key, key => graph.From(key).Select(t => t.To));
        foreach (var step in graph.Steps.Where(s => !reached.Contains(s.Key)))
        {
            error(step.Key, $"Step \"{step.Name}\" can't be reached from Start.");
        }

        // Every step can still finish.
        var ends = graph.Steps.Where(s => s.Type == WorkflowStepTypes.End).Select(s => s.Key);
        var finishing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var end in ends)
        {
            finishing.UnionWith(Walk(end, key => graph.Transitions.Where(t => t.To.Equals(key, StringComparison.OrdinalIgnoreCase)).Select(t => t.From)));
        }

        foreach (var step in graph.Steps.Where(s => reached.Contains(s.Key) && !finishing.Contains(s.Key)))
        {
            error(step.Key, $"No path leads from step \"{step.Name}\" to an End step.");
        }

        // A loop of steps nobody acts on would spin forever.
        var conditionKeys = graph.Steps.Where(s => s.Type is WorkflowStepTypes.Condition or WorkflowStepTypes.Automatic).Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in conditionKeys)
        {
            var loop = Walk(key, k => graph.From(k).Select(t => t.To).Where(conditionKeys.Contains), includeStart: false);
            if (loop.Contains(key))
            {
                error(key, "Automatic steps form a loop with no Approval or Task step in it.");
                break;
            }
        }
    }

    private static HashSet<string> Walk(string from, Func<string, IEnumerable<string>> next, bool includeStart = true)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        if (includeStart)
        {
            seen.Add(from);
            queue.Enqueue(from);
        }
        else
        {
            foreach (var key in next(from).Where(seen.Add)) queue.Enqueue(key);
        }

        while (queue.Count > 0)
        {
            foreach (var key in next(queue.Dequeue()).Where(seen.Add))
            {
                queue.Enqueue(key);
            }
        }

        return seen;
    }
}

/// <summary>Reads a run's data for an arrow's condition: numbers and dates compare as such, text without case.</summary>
public static class WorkflowConditionEvaluator
{
    public static string? Read(IReadOnlyDictionary<string, string?> data, string field) =>
        data.TryGetValue(field, out var exact) ? exact
            : data.FirstOrDefault(pair => pair.Key.Equals(field.Trim(), StringComparison.OrdinalIgnoreCase)).Value;

    public static bool Matches(WorkflowCondition? condition, IReadOnlyDictionary<string, string?> data)
    {
        if (condition is null)
        {
            return true;
        }

        var actual = Read(data, condition.Field);
        var expected = condition.Value?.Trim();
        return condition.Operator switch
        {
            WorkflowConditionOperators.Exists => !string.IsNullOrWhiteSpace(actual),
            WorkflowConditionOperators.NotExists => string.IsNullOrWhiteSpace(actual),
            _ when actual is null || expected is null => condition.Operator == WorkflowConditionOperators.NotEqual && actual != expected,
            WorkflowConditionOperators.Equal => Compare(actual, expected) == 0,
            WorkflowConditionOperators.NotEqual => Compare(actual, expected) != 0,
            WorkflowConditionOperators.GreaterThan => Ordered(actual, expected) is > 0,
            WorkflowConditionOperators.GreaterOrEqual => Ordered(actual, expected) is >= 0,
            WorkflowConditionOperators.LessThan => Ordered(actual, expected) is < 0,
            WorkflowConditionOperators.LessOrEqual => Ordered(actual, expected) is <= 0,
            WorkflowConditionOperators.Contains => actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            WorkflowConditionOperators.In => expected.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(option => Compare(actual, option) == 0),
            _ => false
        };
    }

    private static int Compare(string actual, string expected) =>
        Ordered(actual, expected) ?? string.Compare(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    /// <summary>Numeric or date order when both sides are numbers / dates; null when they can't be ordered.</summary>
    private static int? Ordered(string actual, string expected)
    {
        if (decimal.TryParse(actual, NumberStyles.Number, CultureInfo.InvariantCulture, out var a)
            && decimal.TryParse(expected, NumberStyles.Number, CultureInfo.InvariantCulture, out var b))
        {
            return a.CompareTo(b);
        }

        if (DateTime.TryParse(actual, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var da)
            && DateTime.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var db))
        {
            return da.CompareTo(db);
        }

        return null;
    }
}
