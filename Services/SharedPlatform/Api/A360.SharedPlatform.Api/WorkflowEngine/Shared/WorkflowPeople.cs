using System.Text.RegularExpressions;
using A360.SharedPlatform.Repository.DocumentEngine.AccessControl;
using A360.SharedPlatform.Domain.DocumentEngine.AccessControl;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.Shared;

/// <summary>Finds the people behind a user group and a person's reporting manager (Master Data › Employee). Read-only.</summary>
public sealed class WorkflowPeople(IMongoDatabase database, PlatformUsers users, DocumentGroupRepository groups)
{
    public const string EmployeeCollection = "master_employees";

    /// <summary>The users and roles in an active group, by its id or name; empty when there is no such group.</summary>
    public async Task<(List<string> Users, List<string> Roles)> MembersAsync(string group, string? clientId, CancellationToken cancellationToken)
    {
        var found = (await groups.SearchAsync(clientId, null, DocumentGroupStatus.Active, cancellationToken))
            .FirstOrDefault(g => g.Id == group || g.Name.Equals(group.Trim(), StringComparison.OrdinalIgnoreCase));
        var members = found?.Members ?? [];
        bool IsRole(DocumentGroupMember m) => m.Type.Equals(WorkflowAssigneeTypes.Role, StringComparison.OrdinalIgnoreCase);
        return (members.Where(m => !IsRole(m)).Select(m => m.Principal).ToList(), members.Where(IsRole).Select(m => m.Principal).ToList());
    }

    /// <summary>
    /// The user who is the reporting manager of the person known by one of these keys: their employee record (same email)
    /// names the manager's, whose email finds the manager's user. Null when any of these is missing.
    /// </summary>
    public async Task<string?> ManagerOfAsync(IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        PlatformUser? person = null;
        foreach (var key in keys)
        {
            if ((person = await users.FindAsync(key, cancellationToken)) is not null) break;
        }

        if (person?.Email is not { } email)
        {
            return null;
        }

        var employees = database.GetCollection<BsonDocument>(EmployeeCollection);
        var f = Builders<BsonDocument>.Filter;
        var active = f.Ne("is_deleted", true);
        var employee = await employees.Find(active & f.Regex("email", new BsonRegularExpression($"^{Regex.Escape(email)}$", "i"))).FirstOrDefaultAsync(cancellationToken);
        if (employee is null || !employee.TryGetValue("employment", out var employment) || !employment.IsBsonDocument
            || !employment.AsBsonDocument.TryGetValue("reporting_manager", out var reference) || !reference.IsBsonDocument
            || !reference.AsBsonDocument.TryGetValue("id", out var id) || !ObjectId.TryParse(id.ToString(), out var managerId))
        {
            return null;
        }

        var manager = await employees.Find(active & f.Eq("_id", managerId)).FirstOrDefaultAsync(cancellationToken);
        return manager is not null && manager.TryGetValue("email", out var address) && address.IsString
            ? (await users.FindAsync(address.AsString, cancellationToken))?.Key
            : null;
    }
}
