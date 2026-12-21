using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Master Data → Asset → Asset Criticality Configuration. The page loads and saves the whole configuration at once
/// (Save Configuration / Discard); a client without one gets the defaults on first read.
/// </summary>
public static class AssetCriticalityConfigurationEndpoints
{
    private const string EntityType = "AssetCriticalityConfiguration";
    private const string EntityName = "Asset Criticality Configuration";

    public static RouteGroupBuilder MapAssetCriticalityConfigurationEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/asset-criticality-configuration")
            .WithTags("AssetCriticalityConfiguration");

        group.MapGet("", GetAsync)
            .WithName("GetAssetCriticalityConfiguration");

        group.MapGet("/summary", GetSummaryAsync)
            .WithName("GetAssetCriticalityConfigurationSummary");

        group.MapGet("/template-for-category", GetTemplateForCategoryAsync)
            .WithName("GetAssetCriticalityTemplateForCategory");

        group.MapGet("/templates/{code}/versions/{version:int}", GetTemplateVersionAsync)
            .WithName("GetAssetCriticalityTemplateVersion");

        group.MapPut("", SaveAsync)
            .WithName("SaveAssetCriticalityConfiguration");

        group.MapPost("/reset", ResetAsync)
            .WithName("ResetAssetCriticalityConfiguration");

        return group;
    }

    private static async Task<IResult> GetAsync(
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        CancellationToken cancellationToken)
    {
        var configuration = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        return Results.Ok(AssetCriticalityConfigurationResponse.FromEntity(configuration));
    }

    // The cards: Active Criteria, Active Templates, Scoring Rules Version and Mandatory Overrides.
    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        CancellationToken cancellationToken)
    {
        var configuration = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        return Results.Ok(AssetCriticalityConfigurationSummaryResponse.FromEntity(configuration));
    }

    // For Assets → Asset Criticality: the active template that is the default for the asset's category, else the default template.
    private static async Task<IResult> GetTemplateForCategoryAsync(
        string? categoryId,
        string? categoryName,
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        CancellationToken cancellationToken)
    {
        var configuration = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        var active = configuration.Templates.Where(template => CriticalityConfigText.IsActive(template.Status)).ToList();

        var specific = active.FirstOrDefault(template => template.Categories.Any(category =>
            (!string.IsNullOrWhiteSpace(categoryId) && category.Id == categoryId.Trim())
            || (!string.IsNullOrWhiteSpace(categoryName) && string.Equals(category.Name, categoryName.Trim(), StringComparison.OrdinalIgnoreCase))));

        var template = specific ?? active.FirstOrDefault(candidate => candidate.IsDefault);
        if (template is null)
        {
            return Results.NotFound(new { message = "No active assessment template is set up." });
        }

        return Results.Ok(new CriticalityTemplateForCategoryResponse(
            CriticalityTemplateResponse.FromEntity(template, configuration.Criteria),
            specific is not null));
    }

    // A template as it was at a version, so assessments made with an earlier version can be shown as they were scored.
    private static async Task<IResult> GetTemplateVersionAsync(
        string code,
        int version,
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        CancellationToken cancellationToken)
    {
        var configuration = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        var template = configuration.Templates.FirstOrDefault(candidate => string.Equals(candidate.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

        if (template is null)
        {
            return Results.NotFound(new { message = $"Template '{code}' was not found." });
        }

        var names = configuration.Criteria.ToDictionary(criterion => criterion.Code, criterion => criterion.Name, StringComparer.OrdinalIgnoreCase);
        var rows = version == template.Version
            ? template.Criteria
            : template.Versions.FirstOrDefault(candidate => candidate.Version == version)?.Criteria;

        if (rows is null)
        {
            return Results.NotFound(new { message = $"Template '{template.Code}' has no version {version}." });
        }

        return Results.Ok(new CriticalityTemplateVersionResponse(
            template.Code,
            template.Name,
            version,
            version == template.Version,
            rows.Select(row => new CriticalityTemplateCriterionResponse(
                    row.CriterionCode,
                    names.GetValueOrDefault(row.CriterionCode) ?? row.CriterionCode,
                    row.Weight,
                    row.Mandatory))
                .ToList()));
    }

    private static async Task<IResult> SaveAsync(
        SaveAssetCriticalityConfigurationRequest request,
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        IAssetCategoryRepository mdmCategories,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var current = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        if (current.Version != request.Version)
        {
            return Results.Conflict(new
            {
                message = $"The configuration was changed by someone else (now version {current.Version}, you loaded {request.Version}). Reload and make your changes again.",
                currentVersion = current.Version
            });
        }

        var next = new AssetCriticalityConfiguration
        {
            Criteria = request.Criteria!.Select((criterion, index) => criterion.ToEntity(index)).ToList(),
            Templates = (request.Templates ?? []).Select(template => template.ToEntity()).ToList(),
            ScoringRules = new CriticalityScoringRules
            {
                Method = Methodname(request.ScoringRules!.Method),
                MinCriterionScore = request.ScoringRules.MinCriterionScore ?? 1,
                MaxCriterionScore = request.ScoringRules.MaxCriterionScore ?? 5,
                Decimals = request.ScoringRules.Decimals ?? 1,
                Bands = (request.ScoringRules.Bands ?? []).Select(band => band.ToEntity()).ToList(),
                Overrides = (request.ScoringRules.Overrides ?? []).Select(rule => rule.ToEntity()).ToList()
            },
            ApprovalMatrix = (request.ApprovalMatrix ?? []).Select(rule => rule.ToEntity()).ToList(),
            ReassessmentRules = (request.ReassessmentRules ?? []).Select(rule => rule.ToEntity()).ToList()
        };

        var levelProblems = await ResolveLevelsAsync(next, criticalities, current.ClientId, cancellationToken);
        if (levelProblems.Count > 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Levels"] = levelProblems.ToArray() });
        }

        foreach (var category in next.Templates.SelectMany(template => template.Categories))
        {
            var categoryError = await AssetMasterReferences.ResolveCategoryAsync(category, database, mdmCategories, cancellationToken);
            if (categoryError is not null)
            {
                return categoryError;
            }
        }

        return await StoreAsync(current, next, request.UpdatedBy, EventAction.Updated, repository, eventLogger, cancellationToken);
    }

    // Reset to defaults: the default criteria, templates and rules, saved as a new version (history is kept).
    private static async Task<IResult> ResetAsync(
        ResetAssetCriticalityConfigurationRequest? request,
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var current = await LoadOrCreateAsync(clientId, repository, criticalities, cancellationToken);
        if (request?.Version is { } version && version != current.Version)
        {
            return Results.Conflict(new
            {
                message = $"The configuration was changed by someone else (now version {current.Version}, you loaded {version}). Reload first.",
                currentVersion = current.Version
            });
        }

        var next = new AssetCriticalityConfiguration();
        AssetCriticalityConfigurationDefaults.Apply(next, await LevelsAsync(criticalities, current.ClientId, cancellationToken));

        return await StoreAsync(current, next, request?.UpdatedBy, EventAction.Updated, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Saves <paramref name="next"/> over <paramref name="current"/>: the configuration version goes up by one, and a
    /// template's or the scoring rules' version goes up only when their content changed (the old content is kept).
    /// </summary>
    private static async Task<IResult> StoreAsync(
        AssetCriticalityConfiguration current,
        AssetCriticalityConfiguration next,
        string? updatedBy,
        string action,
        IAssetCriticalityConfigurationRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        foreach (var template in next.Templates)
        {
            var previous = current.Templates.FirstOrDefault(candidate => string.Equals(candidate.Code, template.Code, StringComparison.OrdinalIgnoreCase));
            if (previous is null)
            {
                continue;
            }

            template.Version = previous.Version;
            template.Versions = previous.Versions;

            if (!SameCriteria(previous.Criteria, template.Criteria))
            {
                template.Versions = [.. previous.Versions, new CriticalityTemplateVersion
                {
                    Version = previous.Version,
                    Criteria = previous.Criteria,
                    ReplacedAt = now,
                    ReplacedBy = updatedBy
                }];
                template.Version = previous.Version + 1;
            }
        }

        var oldRules = current.ScoringRules;
        next.ScoringRules.Version = oldRules.Version;
        next.ScoringRules.Versions = oldRules.Versions;
        if (!SameRules(oldRules, next.ScoringRules))
        {
            next.ScoringRules.Versions = [.. oldRules.Versions, new CriticalityScoringRulesVersion
            {
                Version = oldRules.Version,
                Method = oldRules.Method,
                Bands = oldRules.Bands,
                Overrides = oldRules.Overrides,
                ReplacedAt = now,
                ReplacedBy = updatedBy
            }];
            next.ScoringRules.Version = oldRules.Version + 1;
        }

        next.Id = current.Id;
        next.ClientId = current.ClientId;
        next.TenantId = current.TenantId;
        next.CreatedAt = current.CreatedAt;
        next.CreatedBy = current.CreatedBy;
        next.Status = current.Status ?? MasterDataStatuses.Active;
        next.Version = current.Version + 1;
        next.UpdatedAt = now;
        next.UpdatedBy = updatedBy;

        if (!await repository.ReplaceIfVersionAsync(next, current.Version, cancellationToken))
        {
            return Results.Conflict(new { message = "The configuration was changed by someone else while saving. Reload and try again." });
        }

        await eventLogger.LogAsync(EntityType, next.Id, EntityName, action, cancellationToken);

        return Results.Ok(AssetCriticalityConfigurationResponse.FromEntity(next));
    }

    private static async Task<AssetCriticalityConfiguration> LoadOrCreateAsync(
        string? clientId,
        IAssetCriticalityConfigurationRepository repository,
        ICriticalityRepository criticalities,
        CancellationToken cancellationToken)
    {
        var clientKey = string.IsNullOrWhiteSpace(clientId) ? null : clientId.Trim();
        var configuration = await repository.GetForClientAsync(clientKey, cancellationToken);
        if (configuration is not null)
        {
            return configuration;
        }

        configuration = AssetCriticalityConfigurationDefaults.Create(clientKey, null, await LevelsAsync(criticalities, clientKey, cancellationToken));

        try
        {
            return await repository.CreateAsync(configuration, cancellationToken);
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another request created it first.
            return (await repository.GetForClientAsync(clientKey, cancellationToken))!;
        }
    }

    /// <summary>
    /// Points every level reference (bands, overrides, approval matrix, reassessment rules) at a Criticality master
    /// record, by id or else by name, and copies its current name. Returns the levels that match none.
    /// </summary>
    private static async Task<List<string>> ResolveLevelsAsync(
        AssetCriticalityConfiguration configuration,
        ICriticalityRepository criticalities,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var scoped = await LevelsAsync(criticalities, clientId, cancellationToken);

        var references = configuration.ScoringRules.Bands.Select(band => band.Level)
            .Concat(configuration.ScoringRules.Overrides.Select(rule => rule.MinimumLevel))
            .Concat(configuration.ApprovalMatrix.Select(rule => rule.Level))
            .Concat(configuration.ReassessmentRules.Select(rule => rule.Level));

        var missing = new List<string>();
        foreach (var reference in references)
        {
            var match = (!string.IsNullOrWhiteSpace(reference.Id) ? scoped.FirstOrDefault(level => level.Id == reference.Id) : null)
                ?? scoped.FirstOrDefault(level => string.Equals(level.CriticalityName, reference.Name?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                missing.Add($"Criticality level '{reference.Name ?? reference.Id}' is not in the Criticality master");
                continue;
            }

            reference.Id = match.Id;
            reference.Name = match.CriticalityName;
        }

        return missing.Distinct().ToList();
    }

    /// <summary>The Criticality master levels a client sees: its own and the shared ones (no client).</summary>
    private static async Task<List<Criticality>> LevelsAsync(
        ICriticalityRepository criticalities,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var levels = await criticalities.SearchAsync(new CriticalityFilter(null, null, null, null, null, null), cancellationToken);
        return levels.Where(level => level.ClientId == clientId || level.ClientId is null).ToList();
    }

    private static bool SameCriteria(List<CriticalityTemplateCriterion> a, List<CriticalityTemplateCriterion> b) =>
        a.Count == b.Count
        && a.Zip(b).All(pair =>
            string.Equals(pair.First.CriterionCode, pair.Second.CriterionCode, StringComparison.OrdinalIgnoreCase)
            && pair.First.Weight == pair.Second.Weight
            && pair.First.Mandatory == pair.Second.Mandatory);

    private static bool SameRules(CriticalityScoringRules a, CriticalityScoringRules b) =>
        a.Method == b.Method
        && a.MinCriterionScore == b.MinCriterionScore
        && a.MaxCriterionScore == b.MaxCriterionScore
        && a.Decimals == b.Decimals
        && a.Bands.Count == b.Bands.Count
        && a.Bands.Zip(b.Bands).All(pair =>
            SameLevel(pair.First.Level, pair.Second.Level)
            && pair.First.MinScore == pair.Second.MinScore
            && pair.First.MaxScore == pair.Second.MaxScore)
        && a.Overrides.Count == b.Overrides.Count
        && a.Overrides.Zip(b.Overrides).All(pair =>
            pair.First.Code == pair.Second.Code
            && pair.First.CriterionCode == pair.Second.CriterionCode
            && pair.First.MinCriterionScore == pair.Second.MinCriterionScore
            && SameLevel(pair.First.MinimumLevel, pair.Second.MinimumLevel)
            && pair.First.Mandatory == pair.Second.Mandatory
            && pair.First.Active == pair.Second.Active);

    private static bool SameLevel(MasterDataReference a, MasterDataReference b) =>
        a.Id is not null && b.Id is not null
            ? a.Id == b.Id
            : string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

    private static string Methodname(string? method) =>
        AssetCriticalityConfigurationValidationExtensions.Methods
            .FirstOrDefault(known => string.Equals(known, method?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? "WeightedSum";
}

public sealed record ResetAssetCriticalityConfigurationRequest(int? Version, string? UpdatedBy);
