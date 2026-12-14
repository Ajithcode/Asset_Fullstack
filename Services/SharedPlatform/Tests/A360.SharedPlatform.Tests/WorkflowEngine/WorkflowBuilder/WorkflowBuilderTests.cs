using A360.Domain.Notifications;
using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.WorkflowEngine.WorkflowEngineHarness;

namespace A360.SharedPlatform.Tests.WorkflowEngine.WorkflowBuilder;

public sealed class WorkflowGraphValidatorTests
{
    [Fact]
    public void A_complete_design_passes_and_gaps_are_reported_per_step()
    {
        Assert.DoesNotContain(WorkflowGraphValidator.Validate(Purchase()), i => i.Severity == WorkflowValidationIssue.Error);

        var noRejectRoute = Purchase();
        noRejectRoute.Transitions.RemoveAll(t => t.From == "manager" && t.Outcome == WorkflowOutcomes.Rejected);
        Assert.Contains(WorkflowGraphValidator.Validate(noRejectRoute), i => i.StepKey == "manager" && i.Message.Contains("Rejected"));

        var orphan = Purchase();
        orphan.Steps.Add(Approval("orphan", assignees: Role("X")));
        orphan.Transitions.Add(Arrow("orphan", "done"));
        Assert.Contains(WorkflowGraphValidator.Validate(orphan), i => i.StepKey == "orphan" && i.Message.Contains("can't be reached"));

        var noDefault = Purchase();
        noDefault.Transitions.RemoveAll(t => t.From == "check" && t.Condition is null);
        Assert.Contains(WorkflowGraphValidator.Validate(noDefault), i => i.StepKey == "check" && i.Message.Contains("default arrow"));

        var loop = new WorkflowGraph
        {
            Steps = [Start(), new WorkflowStep { Key = "a", Name = "a", Type = WorkflowStepTypes.Condition },
                new WorkflowStep { Key = "b", Name = "b", Type = WorkflowStepTypes.Condition }, End("done")],
            Transitions = [Arrow("start", "a"), Arrow("a", "b"), Arrow("a", "done", condition: new WorkflowCondition { Field = "x", Operator = "exists" }),
                Arrow("b", "a")]
        };
        Assert.Contains(WorkflowGraphValidator.Validate(loop), i => i.Message.Contains("loop"));

        var noAssignee = Purchase();
        noAssignee.Steps.Single(s => s.Key == "finance").Assignees.Clear();
        Assert.Contains(WorkflowGraphValidator.Validate(noAssignee), i => i.StepKey == "finance" && i.Message.Contains("who acts"));
    }

    [Fact]
    public void Builder_input_is_normalized_before_checking()
    {
        var graph = new WorkflowGraph
        {
            Steps =
            [
                new WorkflowStep { Key = " start ", Name = "Start", Type = "start" },
                new WorkflowStep { Key = "ok", Name = "Ok", Type = "APPROVAL", Assignees = [new WorkflowAssignee { Type = "role", Value = " Manager " }] },
                new WorkflowStep { Key = "end", Name = "End", Type = "end" }
            ],
            Transitions = [Arrow("start", "ok"), Arrow("ok", "end", "approved"), Arrow("ok", "end", "REJECTED")]
        };

        WorkflowDefinitionEndpoints.Normalize(graph);

        Assert.Empty(WorkflowGraphValidator.Validate(graph));
        Assert.Equal(WorkflowApprovalModes.Any, graph.Steps[1].ApprovalMode);
        Assert.Equal("Manager", graph.Steps[1].Assignees[0].Value);
        Assert.Equal(WorkflowOutcomes.Approved, graph.Transitions[1].Outcome);
        Assert.Equal(WorkflowInstanceStatus.Completed, graph.Steps[2].EndResult);
    }

    [Theory]
    [InlineData("15000", "gt", "10000", true)]   // numbers, not text ("15000" < "9000" as text)
    [InlineData("9000", "gt", "10000", false)]
    [InlineData("10000", "gte", "10000.00", true)]
    [InlineData("Site-B", "eq", "site-b", true)]
    [InlineData("Critical", "in", "High, Critical", true)]
    [InlineData("2026-12-01", "lt", "2026-12-15", true)]
    [InlineData(null, "ne", "x", true)]
    [InlineData(null, "eq", "x", false)]
    [InlineData("", "exists", null, false)]
    [InlineData("Pump room 3", "contains", "ROOM", true)]
    public void Conditions_compare_numbers_dates_and_text(string? actual, string op, string? expected, bool matches)
    {
        var data = new Dictionary<string, string?>();
        if (actual is not null)
        {
            data["Field"] = actual;
        }

        Assert.Equal(matches, WorkflowConditionEvaluator.Matches(new WorkflowCondition { Field = "field", Operator = op, Value = expected }, data));
    }
}
