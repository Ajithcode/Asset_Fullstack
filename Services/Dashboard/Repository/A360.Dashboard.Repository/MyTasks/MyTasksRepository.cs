using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.MyTasks;

public sealed class MyTasksRepository(IMongoDatabase database) : IMyTasksRepository
{
    public const string WorkOrderCollection = "work_orders";
    public const string WorkflowTaskCollection = "platform_workflow_tasks";
    public const string ApprovalTaskCollection = "workflow_approval_tasks";
    public const string DisposalCollection = "AssetDisposalRequest";
    public const string StatusChangeCollection = "AssetStatusConditionChange";
    public const string CriticalityCollection = "AssetCriticalityAssessment";

    private const string Assets = "Assets";
    private const string Pending = "Pending";
    private static readonly string[] Cancelled = ["Cancelled", "Canceled", "Rejected"];
    private static readonly string[] Completed = ["Completed", "Closed"];
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<PersonalWorkOrder>> GetWorkOrdersAsync(TaskPerson person, DateTime completedSinceUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, WorkOrderCollection,
            Visible(person.ClientId) & F.In("assigned_technician", person.Names) & F.Nin("status", Cancelled)
                & (F.Nin("status", Completed) | F.Gte("actual_end_date", completedSinceUtc) | F.Gte("updated_at", completedSinceUtc)),
            ["work_order_id", "title", "work_type", "asset_id", "asset_name", "site", "priority", "status", "due_date", "scheduled_date", "actual_end_date", "updated_at"],
            cancellationToken);
        return rows.Select(d => new PersonalWorkOrder(
            IdOf(d), Text(d, "work_order_id"), Text(d, "title"), Text(d, "work_type"), Text(d, "asset_id"), Text(d, "asset_name"), Text(d, "site"), Text(d, "priority"),
            Text(d, "status"), Date(d, "due_date") ?? Date(d, "scheduled_date"), Date(d, "actual_end_date") ?? Date(d, "updated_at"))).ToList();
    }

    public async Task<IReadOnlyList<PersonalWorkflowTask>> GetWorkflowTasksAsync(TaskPerson person, DateTime completedSinceUtc, CancellationToken cancellationToken = default)
    {
        // A task given to a role is done by one of its holders, so a finished one counts only for whoever completed it.
        var rows = await FindAsync(database, WorkflowTaskCollection,
            Visible(person.ClientId) & F.Eq("kind", "Task")
                & ((F.Eq("status", "Open") & F.In("assignee_keys", Keys(person)))
                    | (F.Eq("status", "Completed") & F.In("completed_by", person.Names) & F.Gte("completed_at", completedSinceUtc))),
            ["number", "title", "step_name", "source_module", "priority", "status", "due_at", "completed_at", "link"], cancellationToken);
        return rows.Select(d => new PersonalWorkflowTask(
            IdOf(d), Text(d, "number") ?? IdOf(d), Text(d, "title") ?? Text(d, "step_name") ?? "Task", Text(d, "source_module"), Text(d, "priority"), Text(d, "status"),
            Date(d, "due_at"), Date(d, "completed_at"), Text(d, "link"))).ToList();
    }

    public async Task<IReadOnlyList<PersonalApproval>> GetApprovalsAsync(TaskPerson person, CancellationToken cancellationToken = default) =>
        (await Task.WhenAll(
            DisposalsAsync(person, cancellationToken),
            StatusChangesAsync(person, cancellationToken),
            CriticalityAsync(person, cancellationToken),
            MovementsAsync(person, cancellationToken),
            WorkflowStepsAsync(person, cancellationToken))).SelectMany(a => a).ToList();

    private async Task<IEnumerable<PersonalApproval>> DisposalsAsync(TaskPerson person, CancellationToken ct)
    {
        var rows = await FindAsync(database, DisposalCollection, Visible(person.ClientId) & F.Eq("status", "Pending Approval"),
            ["request_number", "request_title", "assets.asset_registration_id", "requested_by.name", "submitted_by", "submitted_at", "created_at",
             "method.expected_disposal_date", "priority", "approvers.level", "approvers.status", "approvers.approver.user_id", "approvers.approver.name"], ct);
        return rows
            .Where(d => Level(d, "approvers") is { } level && person.Is(Text(level, "approver.user_id"), Text(level, "approver.name")))
            .Select(d => new PersonalApproval(
                ApprovalSources.Disposal, IdOf(d), Text(d, "request_number"), "Asset Disposal", Text(d, "request_title"), Assets,
                Items(d, "assets").Select(a => Text(a, "asset_registration_id")).OfType<string>().ToList(), Text(d, "requested_by.name") ?? Text(d, "submitted_by"),
                Date(d, "submitted_at") ?? Date(d, "created_at"), Date(d, "method.expected_disposal_date"), Text(d, "priority"), $"/api/asset-disposals/{IdOf(d)}"));
    }

    private async Task<IEnumerable<PersonalApproval>> StatusChangesAsync(TaskPerson person, CancellationToken ct)
    {
        var rows = await FindAsync(database, StatusChangeCollection, Visible(person.ClientId) & F.Eq("state", "Pending Approval"),
            ["change_number", "asset_registration_id", "new_status", "new_condition", "submitted_by", "submitted_at", "created_at",
             "approvals.level", "approvals.status", "approvals.role", "approvals.approver"], ct);
        return rows
            .Where(d => Level(d, "approvals") is { } level && (Text(level, "approver") is { } name ? person.IsNamed(name) : person.Holds(Text(level, "role"))))
            .Select(d => new PersonalApproval(
                ApprovalSources.StatusChange, IdOf(d), Text(d, "change_number"), "Status & Condition Change",
                string.Join(", ", new[] { Text(d, "new_status"), Text(d, "new_condition") }.OfType<string>()), Assets, One(Text(d, "asset_registration_id")),
                Text(d, "submitted_by"), Date(d, "submitted_at") ?? Date(d, "created_at"), null, null, $"/api/asset-status-condition/changes/{IdOf(d)}"));
    }

    /// <summary>Nobody decides an assessment they made or submitted themselves.</summary>
    private async Task<IEnumerable<PersonalApproval>> CriticalityAsync(TaskPerson person, CancellationToken ct)
    {
        var rows = await FindAsync(database, CriticalityCollection,
            Visible(person.ClientId) & F.In("approval_status", new[] { "PendingApproval", "Submitted" }) & F.In("approver_roles", person.Roles),
            ["assessment_number", "asset_registration_id", "criticality_level", "submitted_by", "submitted_by_user_id", "assessed_by", "assessed_by_user_id",
             "created_by", "created_by_user_id", "submitted_at", "created_at"], ct);
        return rows
            .Where(d => !new[] { "submitted_by", "assessed_by", "created_by" }.Any(field => person.Is(Text(d, field + "_user_id"), Text(d, field))))
            .Select(d => new PersonalApproval(
                ApprovalSources.Criticality, IdOf(d), Text(d, "assessment_number"), "Criticality Assessment", Text(d, "criticality_level"), Assets,
                One(Text(d, "asset_registration_id")), Text(d, "submitted_by") ?? Text(d, "assessed_by"), Date(d, "submitted_at") ?? Date(d, "created_at"), null, null,
                $"/api/asset-criticality/assessments/{IdOf(d)}"));
    }

    private async Task<IEnumerable<PersonalApproval>> MovementsAsync(TaskPerson person, CancellationToken ct)
    {
        var rows = await FindAsync(database, ApprovalTaskCollection,
            Visible(person.ClientId) & F.Eq("status", Pending)
                & (F.In("assigned_to", person.Names) | (F.In("assigned_to", new BsonValue[] { BsonNull.Value, "" }) & F.In("assigned_role", person.Roles))),
            ["workflow_name", "asset_request", "source_module", "source_type", "source_number", "source_link", "requested_by", "created_at", "due_date", "priority"], ct);
        return rows.Select(d => new PersonalApproval(
            ApprovalSources.Movement, IdOf(d), Text(d, "source_number"), Text(d, "source_type") ?? Text(d, "workflow_name") ?? "Approval", Text(d, "asset_request"),
            Text(d, "source_module"), [], Text(d, "requested_by"), Date(d, "created_at"), Date(d, "due_date"), Text(d, "priority"), Text(d, "source_link")));
    }

    private async Task<IEnumerable<PersonalApproval>> WorkflowStepsAsync(TaskPerson person, CancellationToken ct)
    {
        var rows = await FindAsync(database, WorkflowTaskCollection,
            Visible(person.ClientId) & F.Eq("kind", "Approval") & F.Eq("status", "Open") & F.In("assignee_keys", Keys(person))
                & (F.Eq("allow_requester_decision", true) | F.Nin("requested_by_keys", person.Ids.Concat(person.Names))),
            ["number", "workflow_name", "title", "source_module", "requested_by", "assigned_at", "due_at", "priority"], ct);
        return rows.Select(d => new PersonalApproval(
            ApprovalSources.Workflow, IdOf(d), Text(d, "number"), Text(d, "workflow_name") ?? "Approval", Text(d, "title"), Text(d, "source_module"), [],
            Text(d, "requested_by"), Date(d, "assigned_at"), Date(d, "due_at"), Text(d, "priority"), $"/api/workflow-engine/tasks/{IdOf(d)}"));
    }

    /// <summary>The first level still waiting; levels are decided in order.</summary>
    private static BsonDocument? Level(BsonDocument document, string levels) =>
        Items(document, levels).OrderBy(l => Number(l, "level") ?? 0).FirstOrDefault(l => string.Equals(Text(l, "status"), Pending, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Keys(TaskPerson person) =>
        person.Ids.Concat(person.Names).Select(k => "user:" + k.ToLowerInvariant()).Concat(person.Roles.Select(r => "role:" + r));

    private static string[] One(string? value) => value is null ? [] : [value];
}
