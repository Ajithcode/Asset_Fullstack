using A360.AuditCompliance.Domain.ComplianceManagement;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.CapaManagement;

public static class CapaStatus
{
    public const string Open = "Open";
    public const string Planned = "Planned";
    public const string InProgress = "In Progress";
    public const string Overdue = "Overdue";
    public const string Closed = "Closed";
}

/// <summary>
/// What a corrective and a preventive action have in common. The status kept is never "Overdue": that follows from the due date,
/// or from <see cref="MarkedOverdue"/> when somebody says so earlier. The evidence is the record's documents.
/// </summary>
public abstract class CapaRecord : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("description")] public string Description { get; set; } = string.Empty;
    [BsonElement("source")] public string Source { get; set; } = string.Empty;
    [BsonElement("category")] public string Category { get; set; } = string.Empty;
    [BsonElement("priority")] public string Priority { get; set; } = string.Empty;
    [BsonElement("due")] public DateTime Due { get; set; }
    [BsonElement("owner")] public string Owner { get; set; } = string.Empty;
    [BsonElement("asset")] public string? Asset { get; set; }
    [BsonElement("location")] public string? Location { get; set; }

    /// <summary>What the list draws, e.g. "shield".</summary>
    [BsonElement("kind")] public string Kind { get; set; } = "shield";
    [BsonElement("actions")] public List<CapaTask> Actions { get; set; } = [];
    [BsonElement("effectiveness")] public string Effectiveness { get; set; } = "Pending";
    [BsonElement("closed_on")] public DateTime? ClosedOn { get; set; }
    [BsonElement("marked_overdue")] public bool MarkedOverdue { get; set; }

    [BsonIgnore] public override string Title => Name;

    /// <summary>The day it was raised: what the date range in the header goes by.</summary>
    [BsonIgnore] public abstract DateTime StartedOn { get; }

    [BsonIgnore] public abstract IReadOnlyList<string> StepNames { get; }

    /// <summary>How many steps are done (0 to 4).</summary>
    [BsonIgnore] public abstract int StepsDone { get; }

    protected abstract void FinishStep(int step, DateTime today);

    /// <summary>Takes back the last step, so that a reopened action can be closed again.</summary>
    protected abstract void ReopenLastStep();

    public string StatusOn(DateTime today) => Status != CapaStatus.Closed && (MarkedOverdue || Due < today) ? CapaStatus.Overdue : Status ?? CapaStatus.Open;

    /// <summary>Closing finishes every step and task; any other status opens a closed one again.</summary>
    public void SetStatus(string status, DateTime today)
    {
        var wasClosed = Status == CapaStatus.Closed;
        MarkedOverdue = status == CapaStatus.Overdue;
        if (status == CapaStatus.Closed)
        {
            ClosedOn = today;
            while (StepsDone < StepNames.Count) FinishStep(StepsDone, today);
            foreach (var task in Actions) task.Done = true;
            Status = status;
            return;
        }

        ClosedOn = null;
        if (StepsDone == StepNames.Count) ReopenLastStep();
        if (!MarkedOverdue) Status = status;
        else if (wasClosed) Status = CapaStatus.InProgress;
    }

    /// <summary>Finishes the next step; the last one closes the action.</summary>
    public void CompleteStep(DateTime today)
    {
        if (StepsDone == StepNames.Count - 1)
        {
            SetStatus(CapaStatus.Closed, today);
            return;
        }

        FinishStep(StepsDone, today);
        if (Status is CapaStatus.Open or CapaStatus.Planned) Status = CapaStatus.InProgress;
    }
}

[BsonIgnoreExtraElements]
public sealed class CapaTask
{
    [BsonElement("label")] public string Label { get; set; } = string.Empty;
    [BsonElement("done")] public bool Done { get; set; }
}

/// <summary>Puts right something that went wrong.</summary>
[BsonIgnoreExtraElements]
public sealed class CorrectiveAction : CapaRecord
{
    public static readonly string[] Steps = ["Identify", "Implement", "Verify", "Close"];

    [BsonElement("raised")] public DateTime Raised { get; set; }

    /// <summary>The number of the non-conformance, finding, inspection or incident behind it.</summary>
    [BsonElement("related_nc")] public string? RelatedNc { get; set; }
    [BsonElement("root_cause")] public string? RootCause { get; set; }

    /// <summary>The days the steps done so far were finished.</summary>
    [BsonElement("step_dates")] public List<DateTime> StepDates { get; set; } = [];

    [BsonIgnore] public override DateTime StartedOn => Raised;
    [BsonIgnore] public override IReadOnlyList<string> StepNames => Steps;
    [BsonIgnore] public override int StepsDone => StepDates.Count;

    protected override void FinishStep(int step, DateTime today) => StepDates.Add(today);

    protected override void ReopenLastStep() => StepDates.RemoveAt(StepDates.Count - 1);
}

/// <summary>Keeps a risk from becoming a problem.</summary>
[BsonIgnoreExtraElements]
public sealed class PreventiveAction : CapaRecord
{
    public static readonly string[] Steps = ["Identify", "Plan", "Implement", "Close"];

    /// <summary>The risk it addresses.</summary>
    [BsonElement("risk")] public string? Risk { get; set; }

    /// <summary>What the picture of the related asset shows.</summary>
    [BsonElement("asset_kind")] public string AssetKind { get; set; } = "extinguisher";

    /// <summary>The planned day of each of the four steps; the last is the due date.</summary>
    [BsonElement("step_dates")] public List<DateTime> StepDates { get; set; } = [];
    [BsonElement("stage")] public int Stage { get; set; }

    [BsonIgnore] public override DateTime StartedOn => StepDates.Count > 0 ? StepDates[0] : Due;
    [BsonIgnore] public override IReadOnlyList<string> StepNames => Steps;
    [BsonIgnore] public override int StepsDone => Stage;

    /// <summary>Done tasks in percent.</summary>
    [BsonIgnore] public int Progress => Status == CapaStatus.Closed ? 100 : Actions.Count == 0 ? 0 : (int)Math.Round(100.0 * Actions.Count(a => a.Done) / Actions.Count, MidpointRounding.AwayFromZero);

    protected override void FinishStep(int step, DateTime today) => Stage = step + 1;

    protected override void ReopenLastStep() => Stage--;
}
