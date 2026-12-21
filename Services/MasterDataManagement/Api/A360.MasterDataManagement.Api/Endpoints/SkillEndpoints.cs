using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;
using SkillEntity = A360.MasterDataManagement.Domain.Entities.Skill;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class SkillEndpoints
{
    public static RouteGroupBuilder MapSkillEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/skills")
            .WithTags("Skills");

        group.MapGet("", GetSkillsAsync)
            .WithName("GetSkills");

        // Registered before "/{id}" so the word is not read as a record id.
        group.MapGet("/options", GetSkillOptions)
            .WithName("GetSkillOptions");

        group.MapGet("/{id}", GetSkillByIdAsync)
            .WithName("GetSkillById");

        group.MapPost("", CreateSkillAsync)
            .WithName("CreateSkill");

        group.MapPut("/{id}", UpdateSkillAsync)
            .WithName("UpdateSkill");

        group.MapPatch("/{id}/status", UpdateSkillStatusAsync)
            .WithName("UpdateSkillStatus");

        group.MapDelete("/{id}", DeleteSkillAsync)
            .WithName("DeleteSkill");

        return group;
    }

    private static async Task<IResult> GetSkillsAsync(
        string? search,
        string? status,
        string? category,
        string? type,
        string? clientId,
        ISkillRepository repository,
        CancellationToken cancellationToken)
    {
        var skills = await repository.SearchAsync(
            new SkillFilter(search, status, category, type, clientId),
            cancellationToken);

        return Results.Ok(
            skills.Select(SkillResponse.FromEntity));
    }

    // Choices for the dropdowns of the skill form.
    private static IResult GetSkillOptions()
    {
        return Results.Ok(new SkillOptionsResponse(
            SkillOptions.Categories,
            SkillOptions.Types,
            [MasterDataStatuses.Active, MasterDataStatuses.Inactive],
            PeopleOptions.ProficiencyLevels));
    }

    private static async Task<IResult> GetSkillByIdAsync(
        string id,
        ISkillRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid skill id." });
        }

        var skill = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (skill is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Skill",
            skill.Id,
            skill.SkillName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(SkillResponse.FromEntity(skill));
    }

    private static async Task<IResult> CreateSkillAsync(
        CreateSkillRequest request,
        ISkillRepository repository,
        IRoleRepository roles,
        ICertificationTypeRepository certificationTypes,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var skill = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            skill.Code,
            skill.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A skill with code '{skill.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(skill, roles, certificationTypes, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        skill = await repository.CreateAsync(
            skill,
            cancellationToken);

        await eventLogger.LogAsync(
            "Skill",
            skill.Id,
            skill.SkillName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/skills/{skill.Id}",
            SkillResponse.FromEntity(skill));
    }

    private static async Task<IResult> UpdateSkillAsync(
        string id,
        UpdateSkillRequest request,
        ISkillRepository repository,
        IRoleRepository roles,
        ICertificationTypeRepository certificationTypes,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid skill id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var skill = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (skill is null)
        {
            return Results.NotFound();
        }

        var previousName = skill.SkillName;

        request.ApplyTo(skill);

        var existing = await repository.GetByCodeAsync(
            skill.Code,
            skill.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A skill with code '{skill.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(skill, roles, certificationTypes, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            skill,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != skill.SkillName)
        {
            await RenameSkillAsync(database, id, skill.SkillName, cancellationToken);
            await MaintenanceReferences.RenameAsync(database, MaintenanceReferences.SkillUses, id, skill.SkillName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Skill",
            skill.Id,
            skill.SkillName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(SkillResponse.FromEntity(skill));
    }

    private static async Task<IResult> UpdateSkillStatusAsync(
        string id,
        UpdateSkillStatusRequest request,
        ISkillRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid skill id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var skill = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (skill is null)
        {
            return Results.NotFound();
        }

        skill.Status = PeopleContractText.ActiveInactive(request.Status!);
        skill.UpdatedBy = request.UpdatedBy;
        skill.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            skill,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Skill",
            skill.Id,
            skill.SkillName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(SkillResponse.FromEntity(skill));
    }

    private static async Task<IResult> DeleteSkillAsync(
        string id,
        ISkillRepository repository,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid skill id." });
        }

        var skill = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (skill is null)
        {
            return Results.NotFound();
        }

        if (await PeopleReferenceUsage.AnyAsync(database, TechnicianRepository.CollectionName, "skills.skill", id, cancellationToken)
            || await AnyTechnicianWithPrimarySkillAsync(database, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Technicians still have this skill. Remove it from them first, or set the skill to Inactive." });
        }

        if (await PeopleReferenceUsage.AnyAsync(database, EmployeeRepository.CollectionName, "skills.skill", id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Employees still have this skill. Remove it from them first, or set the skill to Inactive." });
        }

        if (await MaintenanceReferences.InUseAsync(database, MaintenanceReferences.SkillUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Work types or task templates still need this skill. Remove it from them first, or set the skill to Inactive." });
        }

        // Service providers only list it as a capability, so it is taken off them.
        await PeopleReferenceUsage.RemoveFromListAsync(database, ServiceProviderRepository.CollectionName, "capabilities.skills", null, id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Skill",
            skill.Id,
            skill.SkillName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Related roles with an id must be existing roles; a picked certification type must exist.</summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        SkillEntity skill,
        IRoleRepository roles,
        ICertificationTypeRepository certificationTypes,
        CancellationToken cancellationToken)
    {
        return await PeopleReferences.ResolveAllAsync(skill.RelatedRoles, "Role", roles.GetByIdAsync, role => role.RoleName, cancellationToken)
            ?? await PeopleReferences.ResolveAsync(skill.Settings?.CertificationType, "Certification type", certificationTypes.GetByIdAsync, type => type.CertificationTypeName, cancellationToken);
    }

    /// <summary>Copies a skill's new name onto everyone who holds it.</summary>
    private static async Task RenameSkillAsync(
        IMongoDatabase database,
        string skillId,
        string skillName,
        CancellationToken cancellationToken)
    {
        await PeopleReferenceUsage.RenameInListAsync(database, EmployeeRepository.CollectionName, "skills", "skill", skillId, skillName, cancellationToken);
        await PeopleReferenceUsage.RenameInListAsync(database, TechnicianRepository.CollectionName, "skills", "skill", skillId, skillName, cancellationToken);
        await PeopleReferenceUsage.RenameInListAsync(database, ServiceProviderRepository.CollectionName, "capabilities.skills", null, skillId, skillName, cancellationToken);

        await database.GetCollection<MongoDB.Bson.BsonDocument>(TechnicianRepository.CollectionName).UpdateManyAsync(
            Builders<MongoDB.Bson.BsonDocument>.Filter.Eq("primary_skill_id", skillId),
            Builders<MongoDB.Bson.BsonDocument>.Update.Set("primary_skill", skillName),
            cancellationToken: cancellationToken);
    }

    private static async Task<bool> AnyTechnicianWithPrimarySkillAsync(
        IMongoDatabase database,
        string skillId,
        CancellationToken cancellationToken)
    {
        return await database.GetCollection<MongoDB.Bson.BsonDocument>(TechnicianRepository.CollectionName)
            .Find(Builders<MongoDB.Bson.BsonDocument>.Filter.Eq("primary_skill_id", skillId))
            .Limit(1)
            .AnyAsync(cancellationToken);
    }
}
