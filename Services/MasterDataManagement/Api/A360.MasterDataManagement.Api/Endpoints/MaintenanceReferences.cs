using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Lookups and cross-record upkeep for the Maintenance masters: they point at each other (default priority,
/// default task template, default checklist, default work type) and at skills and asset types.
/// </summary>
internal static class MaintenanceReferences
{
    // Where each master is pointed at, as (collection, path, is a list of references).
    public static readonly (string Collection, string Path, bool IsList)[] PriorityUses =
    [
        (MaintenanceTypeRepository.CollectionName, "settings.default_priority", false),
        (WorkTypeRepository.CollectionName, "details.default_priority", false),
        (FailureCodeRepository.CollectionName, "classification.default_priority", false)
    ];

    public static readonly (string Collection, string Path, bool IsList)[] TaskTemplateUses =
    [
        (WorkTypeRepository.CollectionName, "details.default_task_template", false)
    ];

    public static readonly (string Collection, string Path, bool IsList)[] ChecklistUses =
    [
        (WorkTypeRepository.CollectionName, "details.default_checklist", false),
        (TaskTemplateRepository.CollectionName, "tasks.checklist", true),
        (PermitTypeRepository.CollectionName, "workflow.checklist", false)
    ];

    public static readonly (string Collection, string Path, bool IsList)[] WorkTypeUses =
    [
        (FailureCodeRepository.CollectionName, "classification.default_work_type", false)
    ];

    public static readonly (string Collection, string Path, bool IsList)[] SkillUses =
    [
        (WorkTypeRepository.CollectionName, "details.required_skills", true),
        (TaskTemplateRepository.CollectionName, "tasks.required_skill", true)
    ];

    /// <summary>A default priority must be an existing level of type Priority; its name is copied on.</summary>
    public static async Task<IResult?> ResolvePriorityAsync(
        MasterDataReference? reference,
        string label,
        IPrioritySeverityRepository priorities,
        CancellationToken cancellationToken)
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return null;
        }

        var level = MongoObjectId.IsValid(reference.Id)
            ? await priorities.GetByIdAsync(reference.Id, cancellationToken)
            : null;

        if (level is null)
        {
            return Results.BadRequest(new { message = $"{label} '{reference.Id}' was not found." });
        }

        if (level.Type != PrioritySeverityTypes.Priority)
        {
            return Results.BadRequest(new { message = $"{label} must be a Priority level; '{level.Name}' is a {level.Type} level." });
        }

        reference.Name = level.Name;
        return null;
    }

    /// <summary>Whether any record still points at this id through one of the uses.</summary>
    public static async Task<bool> InUseAsync(
        IMongoDatabase database,
        IEnumerable<(string Collection, string Path, bool IsList)> uses,
        string id,
        CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            if (await PeopleReferenceUsage.AnyAsync(database, use.Collection, use.Path, id, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies a new name onto every record that points at this id.</summary>
    public static async Task RenameAsync(
        IMongoDatabase database,
        IEnumerable<(string Collection, string Path, bool IsList)> uses,
        string id,
        string name,
        CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            if (!use.IsList)
            {
                await PeopleReferenceUsage.RenameAsync(database, use.Collection, use.Path, id, name, cancellationToken);
                continue;
            }

            // "tasks.checklist": list "tasks", reference "checklist" inside each element; "details.required_skills": a list of references.
            var (listPath, elementReference) = use.Collection == TaskTemplateRepository.CollectionName
                ? ("tasks", use.Path["tasks.".Length..])
                : (use.Path, (string?)null);

            await PeopleReferenceUsage.RenameInListAsync(database, use.Collection, listPath, elementReference, id, name, cancellationToken);
        }
    }

    /// <summary>Every code in a collection for the client (optionally only those of one priority/severity type).</summary>
    public static async Task<IReadOnlyCollection<string>> CodesAsync(
        IMongoDatabase database,
        string collection,
        string? clientId,
        string? type,
        CancellationToken cancellationToken)
    {
        var filter = Builders<BsonDocument>.Filter.Eq("client_id", clientId is null ? (BsonValue)BsonNull.Value : clientId);

        if (type is not null)
        {
            filter &= Builders<BsonDocument>.Filter.Eq("type", type);
        }

        return await (await database.GetCollection<BsonDocument>(collection)
                .DistinctAsync<string>("code", filter, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Distinct text values in use at a path for the client, for the list filters.</summary>
    public static async Task<IReadOnlyCollection<string>> InUseValuesAsync(
        IMongoDatabase database,
        string collection,
        string path,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var values = await (await database.GetCollection<BsonDocument>(collection)
                .DistinctAsync<string>(path, Builders<BsonDocument>.Filter.Eq("client_id", clientId is null ? (BsonValue)BsonNull.Value : clientId), cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);

        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Unsets the default flag on the client's other records, so only one stays default.</summary>
    public static async Task ClearOtherDefaultsAsync(
        IMongoDatabase database,
        string collection,
        string flagPath,
        string keepId,
        string? clientId,
        string? type,
        CancellationToken cancellationToken)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.Eq(flagPath, true)
            & builder.Ne("_id", ObjectId.Parse(keepId))
            & builder.Eq("client_id", clientId is null ? (BsonValue)BsonNull.Value : clientId);

        if (type is not null)
        {
            filter &= builder.Eq("type", type);
        }

        await database.GetCollection<BsonDocument>(collection).UpdateManyAsync(
            filter,
            Builders<BsonDocument>.Update.Set(flagPath, false),
            cancellationToken: cancellationToken);
    }
}

/// <summary>The masters the Maintenance forms pick from, plus the database for cross-record upkeep.</summary>
public sealed record MaintenanceLookups(
    IPrioritySeverityRepository Priorities,
    ISkillRepository Skills,
    ITaskTemplateRepository TaskTemplates,
    IChecklistRepository Checklists,
    IWorkTypeRepository WorkTypes,
    IAssetTypeRepository AssetTypes,
    IMongoDatabase Database)
{
    /// <summary>Work Type, Additional Details: skills, default priority, task template and checklist must exist.</summary>
    public static async Task<IResult?> ResolveWorkTypeDetailsAsync(
        Domain.Entities.WorkType workType,
        MaintenanceLookups lookups,
        CancellationToken cancellationToken)
    {
        if (workType.Details is not { } details)
        {
            return null;
        }

        await ScreenLinks.SkillsAsync(lookups.Database, workType.ClientId, details.RequiredSkills, cancellationToken);
        await ScreenLinks.PriorityAsync(lookups.Database, workType.ClientId, details.DefaultPriority, cancellationToken);

        return await PeopleReferences.ResolveAllAsync(details.RequiredSkills, "Skill", lookups.Skills.GetByIdAsync, skill => skill.SkillName, cancellationToken)
            ?? await MaintenanceReferences.ResolvePriorityAsync(details.DefaultPriority, "Default priority", lookups.Priorities, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(details.DefaultTaskTemplate, "Task template", lookups.TaskTemplates.GetByIdAsync, template => template.TemplateName, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(details.DefaultChecklist, "Checklist", lookups.Checklists.GetByIdAsync, checklist => checklist.ChecklistName, cancellationToken);
    }

    /// <summary>Failure Code, Classification: asset types, default priority and work type must exist.</summary>
    public static async Task<IResult?> ResolveClassificationAsync(
        Domain.Entities.FailureCode failureCode,
        MaintenanceLookups lookups,
        CancellationToken cancellationToken)
    {
        if (failureCode.Classification is not { } classification)
        {
            return null;
        }

        return await PeopleReferences.ResolveAllAsync(classification.AssetTypes, "Asset type", lookups.AssetTypes.GetByIdAsync, type => type.AssetTypeName, cancellationToken)
            ?? await MaintenanceReferences.ResolvePriorityAsync(classification.DefaultPriority, "Default priority", lookups.Priorities, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(classification.DefaultWorkType, "Work type", lookups.WorkTypes.GetByIdAsync, type => type.WorkTypeName, cancellationToken);
    }

    /// <summary>Task Template, Tasks: each task's skill and checklist must exist.</summary>
    public static async Task<IResult?> ResolveTasksAsync(
        Domain.Entities.TaskTemplate template,
        MaintenanceLookups lookups,
        CancellationToken cancellationToken)
    {
        return await PeopleReferences.ResolveAllAsync(template.Tasks.Select(task => task.RequiredSkill), "Skill", lookups.Skills.GetByIdAsync, skill => skill.SkillName, cancellationToken)
            ?? await PeopleReferences.ResolveAllAsync(template.Tasks.Select(task => task.Checklist), "Checklist", lookups.Checklists.GetByIdAsync, checklist => checklist.ChecklistName, cancellationToken);
    }

    /// <summary>A level used as someone's default priority cannot be turned into a Severity level.</summary>
    public static async Task<IResult?> CheckTypeChangeAsync(
        Domain.Entities.PrioritySeverity level,
        MaintenanceLookups lookups,
        CancellationToken cancellationToken)
    {
        if (level.Type == PrioritySeverityTypes.Priority || string.IsNullOrEmpty(level.Id))
        {
            return null;
        }

        return await MaintenanceReferences.InUseAsync(lookups.Database, MaintenanceReferences.PriorityUses, level.Id, cancellationToken)
            ? Results.Conflict(new { message = $"'{level.Name}' is a default priority elsewhere, so it cannot become a Severity level." })
            : null;
    }
}
