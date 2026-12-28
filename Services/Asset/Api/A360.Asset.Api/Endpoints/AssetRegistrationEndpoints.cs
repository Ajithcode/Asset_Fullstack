using Microsoft.AspNetCore.Mvc;
using A360.Asset.Api.Contracts;
using A360.Asset.Api.Validation;
using A360.Asset.Domain.Entities;
using A360.Asset.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using A360.Security;

namespace A360.Asset.Api.Endpoints;

public static class AssetRegistrationEndpoints
{
    private const string SequenceName = "asset-registration";
    private const string AssetRegistrationIdPrefix = "AR";
    private const string DraftEntityType = "AssetRegistrationDraft";
    private const string AssetRegistrationEntityType = "AssetRegistration";

    private const int BasicInformationStep = 1;
    private const int ClassificationStep = 2;
    private const int LocationAssignmentStep = 3;
    private const int PurchaseWarrantyStep = 4;
    private const int AdditionalInformationStep = 5;

    public static RouteGroupBuilder MapAssetRegistrationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-registrations").WithTags("Asset Registration");

        // Fixed dropdown choices for all five steps; master data dropdowns use their own Master Management lists.
        group.MapGet("/options", () => Results.Ok(AssetRegistrationOptionsResponse.Instance)).WithName("GetAssetRegistrationOptions");

        // Drafts: every step is saved here; submitting after step 5 moves the whole draft into AssetRegistration.
        group.MapPost("/drafts", CreateDraftAsync).WithName("CreateAssetRegistrationDraft");
        group.MapGet("/drafts", GetDraftsAsync).WithName("GetAssetRegistrationDrafts");
        group.MapGet("/drafts/{assetRegistrationId}", GetDraftAsync).WithName("GetAssetRegistrationDraft");
        group.MapDelete("/drafts/{assetRegistrationId}", DeleteDraftAsync).WithName("DeleteAssetRegistrationDraft");

        // Step 1 of 5: Basic Information.
        group.MapPut("/drafts/{assetRegistrationId}/basic-information", UpdateBasicInformationAsync).WithName("UpdateAssetRegistrationDraftBasicInformation");

        // Step 2 of 5: Classification.
        group.MapPut("/drafts/{assetRegistrationId}/classification", UpdateClassificationAsync).WithName("UpdateAssetRegistrationDraftClassification");

        // Step 3 of 5: Location & Assignment.
        group.MapPut("/drafts/{assetRegistrationId}/location-assignment", UpdateLocationAssignmentAsync).WithName("UpdateAssetRegistrationDraftLocationAssignment");

        // Step 4 of 5: Purchase & Warranty.
        group.MapPut("/drafts/{assetRegistrationId}/purchase-warranty", UpdatePurchaseWarrantyAsync).WithName("UpdateAssetRegistrationDraftPurchaseWarranty");

        // Step 5 of 5: Additional Information.
        group.MapPut("/drafts/{assetRegistrationId}/additional-information", UpdateAdditionalInformationAsync).WithName("UpdateAssetRegistrationDraftAdditionalInformation");

        // Submit: checks every step, then moves the draft into AssetRegistration under the same id.
        group.MapPost("/drafts/{assetRegistrationId}/submit", SubmitDraftAsync).WithName("SubmitAssetRegistrationDraft");

        // Registered assets.
        group.MapGet("/", GetAssetRegistrationsAsync).WithName("GetAssetRegistrations");
        group.MapGet("/filters", GetAssetListFiltersAsync).WithName("GetAssetRegistrationListFilters");

        // Scanning: resolve a scanned asset tag / barcode / QR / RFID / NFC value to one asset.
        group.MapGet("/lookup", LookupAssetRegistrationAsync).WithName("LookupAssetRegistration");
        group.MapGet("/{assetRegistrationId}", GetAssetRegistrationAsync).WithName("GetAssetRegistration");
        group.MapGet("/{assetRegistrationId}/health-summary", GetHealthSummaryAsync).WithName("GetAssetHealthSummary");
        group.MapGet("/{assetRegistrationId}/activity", GetActivityAsync).WithName("GetAssetActivity");
        group.MapPut("/{assetRegistrationId}", UpdateAssetRegistrationAsync).WithName("UpdateAssetRegistration");
        group.MapDelete("/{assetRegistrationId}", DeleteAssetRegistrationAsync).WithName("DeleteAssetRegistration");

        return group;
    }

    private static async Task<IResult> CreateDraftAsync(
        CreateAssetRegistrationDraftRequest request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        IAssetRegistrationRepository assetRegistrationRepository,
        ISequenceGenerator sequenceGenerator,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.BasicInformation.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var basicInformation = (request.BasicInformation ?? EmptyBasicInformation).ToSection();

        var assetTagConflict = await CheckAssetTagAsync(basicInformation.AssetTag, null, draftRepository, assetRegistrationRepository, cancellationToken);
        if (assetTagConflict is not null)
        {
            return assetTagConflict;
        }

        var nextSequence = await sequenceGenerator.GetNextValueAsync(SequenceName, cancellationToken);
        var currentUser = currentUserAccessor.GetCurrentUser();

        var draft = await draftRepository.CreateAsync(
            new AssetRegistrationDraft
            {
                AssetRegistrationId = $"{AssetRegistrationIdPrefix}{nextSequence:D6}",
                CurrentStep = BasicInformationStep,
                BasicInformation = basicInformation,
                CreatedBy = ContractText.FirstNonEmpty(request.CreatedBy, currentUser?.UserName),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                ClientId = ContractText.FirstNonEmpty(request.ClientId, currentUser?.ClientId),
                TenantId = ContractText.FirstNonEmpty(request.TenantId, currentUser?.TenantId),
                IsDeleted = false
            },
            cancellationToken);

        await eventLogger.LogAsync(DraftEntityType, draft.AssetRegistrationId, basicInformation.AssetName ?? draft.AssetRegistrationId, EventAction.Created, cancellationToken);

        return Results.Created(
            $"/api/asset-registrations/drafts/{draft.AssetRegistrationId}",
            AssetRegistrationDraftResponse.FromEntity(draft));
    }

    private static async Task<IResult> GetDraftsAsync(
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        CancellationToken cancellationToken)
    {
        // Signed-in users see their own drafts, newest first.
        var drafts = await draftRepository.GetRecentAsync(currentUserAccessor.GetCurrentUser()?.UserName, cancellationToken);
        return Results.Ok(drafts.Select(AssetRegistrationDraftResponse.FromEntity));
    }

    private static async Task<IResult> GetDraftAsync(
        string assetRegistrationId,
        IAssetRegistrationDraftRepository draftRepository,
        CancellationToken cancellationToken)
    {
        var draft = await draftRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        return draft is null
            ? DraftNotFound(assetRegistrationId)
            : Results.Ok(AssetRegistrationDraftResponse.FromEntity(draft));
    }

    private static async Task<IResult> DeleteDraftAsync(
        string assetRegistrationId,
        IAssetRegistrationDraftRepository draftRepository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!await draftRepository.DeleteByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken))
        {
            return DraftNotFound(assetRegistrationId);
        }

        await eventLogger.LogAsync(DraftEntityType, assetRegistrationId, assetRegistrationId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateBasicInformationAsync(
        string assetRegistrationId,
        AssetBasicInformationDto request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        IAssetRegistrationRepository assetRegistrationRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var basicInformation = request.ToSection();

        var assetTagConflict = await CheckAssetTagAsync(basicInformation.AssetTag, assetRegistrationId, draftRepository, assetRegistrationRepository, cancellationToken);
        if (assetTagConflict is not null)
        {
            return assetTagConflict;
        }

        return await SaveSectionAsync(
            assetRegistrationId,
            draft => draft.BasicInformation,
            basicInformation,
            BasicInformationStep,
            draftRepository,
            currentUserAccessor,
            eventLogger,
            cancellationToken);
    }

    private static async Task<IResult> UpdateClassificationAsync(
        string assetRegistrationId,
        AssetClassificationDto request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        return await SaveSectionAsync(
            assetRegistrationId,
            draft => draft.Classification,
            request.ToSection(),
            ClassificationStep,
            draftRepository,
            currentUserAccessor,
            eventLogger,
            cancellationToken);
    }

    private static async Task<IResult> UpdateLocationAssignmentAsync(
        string assetRegistrationId,
        AssetLocationAssignmentDto request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        return await SaveSectionAsync(
            assetRegistrationId,
            draft => draft.LocationAssignment,
            request.ToSection(),
            LocationAssignmentStep,
            draftRepository,
            currentUserAccessor,
            eventLogger,
            cancellationToken);
    }

    private static async Task<IResult> UpdatePurchaseWarrantyAsync(
        string assetRegistrationId,
        AssetPurchaseWarrantyDto request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        return await SaveSectionAsync(
            assetRegistrationId,
            draft => draft.PurchaseWarranty,
            request.ToSection(),
            PurchaseWarrantyStep,
            draftRepository,
            currentUserAccessor,
            eventLogger,
            cancellationToken);
    }

    private static async Task<IResult> UpdateAdditionalInformationAsync(
        string assetRegistrationId,
        AssetAdditionalInformationDto request,
        [FromQuery] bool? saveAsDraft,
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate(saveAsDraft ?? false);
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        return await SaveSectionAsync(
            assetRegistrationId,
            draft => draft.AdditionalInformation,
            request.ToSection(),
            AdditionalInformationStep,
            draftRepository,
            currentUserAccessor,
            eventLogger,
            cancellationToken);
    }

    private static async Task<IResult> SubmitDraftAsync(
        string assetRegistrationId,
        [FromQuery] bool? allowDuplicates,
        IAssetRegistrationDraftRepository draftRepository,
        IAssetRegistrationRepository assetRegistrationRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var draft = await draftRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        if (draft is null)
        {
            // A retried submit whose draft was already moved returns the registered asset.
            var registered = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
            return registered is null
                ? DraftNotFound(assetRegistrationId)
                : Results.Ok(AssetRegistrationResponse.FromEntity(registered));
        }

        var validationErrors = draft.ValidateForSubmit();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        // Insert before deleting the draft: if the delete fails, a retry finds the asset already registered and finishes the move.
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        if (asset is null)
        {
            var assetTagConflict = await CheckAssetTagAsync(draft.BasicInformation!.AssetTag, assetRegistrationId, draftRepository, assetRegistrationRepository, cancellationToken);
            if (assetTagConflict is not null)
            {
                return assetTagConflict;
            }

            // A shared serial number or barcode / QR / RFID / NFC value is only a possible duplicate:
            // the user can review it and register anyway with allowDuplicates=true.
            if (allowDuplicates != true)
            {
                var duplicateConflict = await CheckPossibleDuplicatesAsync(draft, assetRegistrationRepository, cancellationToken);
                if (duplicateConflict is not null)
                {
                    return duplicateConflict;
                }
            }

            var currentUser = currentUserAccessor.GetCurrentUser();

            asset = await assetRegistrationRepository.CreateAsync(
                new AssetRegistration
                {
                    AssetRegistrationId = draft.AssetRegistrationId,
                    BasicInformation = draft.BasicInformation,
                    Classification = draft.Classification!,
                    LocationAssignment = draft.LocationAssignment!,
                    PurchaseWarranty = draft.PurchaseWarranty!,
                    AdditionalInformation = draft.AdditionalInformation ?? new AssetAdditionalInformation(),
                    CreatedBy = currentUser?.UserName ?? draft.CreatedBy,
                    CreatedAt = DateTime.UtcNow,
                    ClientId = draft.ClientId,
                    TenantId = draft.TenantId,
                    IsDeleted = false
                },
                cancellationToken);

            await eventLogger.LogAsync(AssetRegistrationEntityType, asset.AssetRegistrationId, asset.BasicInformation.AssetName ?? asset.AssetRegistrationId, EventAction.Created, cancellationToken);
        }

        await draftRepository.DeleteByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);

        return Results.Created(
            $"/api/asset-registrations/{asset.AssetRegistrationId}",
            AssetRegistrationResponse.FromEntity(asset));
    }

    private static async Task<IResult> GetAssetListFiltersAsync(
        IAssetRegistrationRepository assetRegistrationRepository,
        CancellationToken cancellationToken)
    {
        var assets = await assetRegistrationRepository.GetFilterFieldsAsync(cancellationToken);
        return Results.Ok(AssetListFilterOptionsResponse.FromAssets(assets));
    }

    private static async Task<IResult> GetAssetRegistrationsAsync(
        IAssetRegistrationRepository assetRegistrationRepository,
        MongoDB.Driver.IMongoDatabase database,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? assetType = null,
        string? status = null,
        string? locationId = null,
        string? department = null,
        string? custodianUserId = null,
        string? criticality = null,
        string? manufacturer = null,
        string? condition = null,
        string? lifecycle = null,
        string? maintenanceDue = null,
        string? sortBy = null,
        string? sortDirection = null,
        int page = 1,
        int pageSize = AssetRegistrationRepository.DefaultPageSize)
    {
        if (!AssetListMaintenanceDue.IsValid(maintenanceDue))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["maintenanceDue"] = [$"maintenanceDue must be one of: {string.Join(", ", AssetListMaintenanceDue.All)}"]
            });
        }

        var sortDescending = string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase);

        var result = await assetRegistrationRepository.QueryAsync(
            new AssetRegistrationQuery(search, category, assetType, status, locationId, department, custodianUserId, criticality, manufacturer, sortBy, sortDescending, page, pageSize, condition, lifecycle, maintenanceDue),
            cancellationToken);

        return Results.Ok(AssetRegistrationListResponse.FromResult(
            result,
            page < 1 ? 1 : page,
            pageSize is < 1 or > AssetRegistrationRepository.MaxPageSize ? AssetRegistrationRepository.DefaultPageSize : pageSize,
            await A360.Repository.Repositories.ZoneNames.GetAsync(database, cancellationToken)));
    }

    private static async Task<IResult> LookupAssetRegistrationAsync(
        IAssetRegistrationRepository assetRegistrationRepository,
        CancellationToken cancellationToken,
        string? code = null,
        string? type = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["code"] = ["A scanned code is required."] });
        }

        IReadOnlyList<AssetScanCodeType> codeTypes = AssetLookupCodeTypes.All;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!AssetLookupCodeTypes.TryParse(type, out var codeType))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["type"] = ["Type must be one of: assetTag, barcode, qr, rfid, nfc, assetRegistrationId."]
                });
            }

            codeTypes = [codeType];
        }

        var trimmedCode = code.Trim();
        var matches = await assetRegistrationRepository.FindByScanCodeAsync(trimmedCode, codeTypes, cancellationToken);

        if (matches.Count == 0)
        {
            return Results.NotFound(new { message = $"No asset matches the scanned code '{trimmedCode}'." });
        }

        if (matches.Count > 1)
        {
            return Results.Conflict(new
            {
                message = $"The scanned code '{trimmedCode}' matches more than one asset.",
                assetRegistrationIds = matches.Select(asset => asset.AssetRegistrationId)
            });
        }

        var asset = matches[0];
        var matchedBy = codeTypes.FirstOrDefault(codeType =>
            string.Equals(AssetLookupCodeTypes.ValueOf(asset, codeType), trimmedCode, StringComparison.OrdinalIgnoreCase));

        return Results.Ok(new AssetLookupResponse(
            trimmedCode,
            AssetLookupCodeTypes.ToName(matchedBy),
            AssetRegistrationResponse.FromEntity(asset)));
    }

    private static async Task<IResult> GetAssetRegistrationAsync(
        string assetRegistrationId,
        IAssetRegistrationRepository assetRegistrationRepository,
        CancellationToken cancellationToken)
    {
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        return asset is null
            ? Results.NotFound(new { message = $"Asset registration '{assetRegistrationId}' was not found." })
            : Results.Ok(AssetRegistrationResponse.FromEntity(asset));
    }

    private static async Task<IResult> GetHealthSummaryAsync(
        string assetRegistrationId,
        IAssetRegistrationRepository assetRegistrationRepository,
        IAssetConditionAssessmentRepository conditionAssessmentRepository,
        IAssetCriticalityAssessmentRepository criticalityAssessmentRepository,
        CancellationToken cancellationToken)
    {
        var id = assetRegistrationId.Trim();
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(id, cancellationToken);
        if (asset is null)
        {
            return AssetRegistrationNotFound(id);
        }

        var conditionAssessment = await conditionAssessmentRepository.GetLatestAsync(asset.AssetRegistrationId, cancellationToken);
        var criticalityAssessment = await criticalityAssessmentRepository.GetCurrentAsync(asset.AssetRegistrationId, cancellationToken);

        return Results.Ok(AssetHealthSummaryResponse.From(asset, conditionAssessment, criticalityAssessment));
    }

    /// <summary>
    /// Recent Activity on the asset detail page: everything done to the asset, newest first. Use a small pageSize
    /// for the card and page through for "View full history"; type narrows to one kind (e.g. "Maintenance").
    /// </summary>
    private static async Task<IResult> GetActivityAsync(
        string assetRegistrationId,
        IAssetRegistrationRepository assetRegistrationRepository,
        A360.Asset.Repository.Activity.IAssetActivityRepository activityRepository,
        CancellationToken cancellationToken,
        string? type = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = AssetActivityResponse.DefaultPageSize)
    {
        var id = assetRegistrationId.Trim();
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(id, cancellationToken);
        if (asset is null)
        {
            return AssetRegistrationNotFound(id);
        }

        var activity = await activityRepository.GetActivityAsync(asset.AssetRegistrationId, cancellationToken);
        return Results.Ok(AssetActivityResponse.From(asset.AssetRegistrationId, activity, type, from, to, page, pageSize));
    }

    private static async Task<IResult> UpdateAssetRegistrationAsync(
        string assetRegistrationId,
        UpdateAssetRegistrationRequest request,
        IAssetRegistrationDraftRepository draftRepository,
        IAssetRegistrationRepository assetRegistrationRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        if (asset is null)
        {
            return AssetRegistrationNotFound(assetRegistrationId);
        }

        // Sections left out keep their stored values.
        if (request.BasicInformation is not null)
        {
            asset.BasicInformation = request.BasicInformation.ToSection();
        }

        if (request.Classification is not null)
        {
            asset.Classification = request.Classification.ToSection();
        }

        if (request.LocationAssignment is not null)
        {
            asset.LocationAssignment = request.LocationAssignment.ToSection();
        }

        if (request.PurchaseWarranty is not null)
        {
            asset.PurchaseWarranty = request.PurchaseWarranty.ToSection();
        }

        if (request.AdditionalInformation is not null)
        {
            asset.AdditionalInformation = request.AdditionalInformation.ToSection();
        }

        var validationErrors = asset.ValidateForUpdate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var assetTag = asset.BasicInformation.AssetTag;
        if (assetTag is not null)
        {
            if (await assetRegistrationRepository.AssetTagExistsAsync(assetTag, cancellationToken, excludeAssetRegistrationId: assetRegistrationId))
            {
                return Results.Conflict(new { message = $"An asset with tag '{assetTag}' is already registered." });
            }

            if (await draftRepository.AssetTagExistsAsync(assetTag, assetRegistrationId, cancellationToken))
            {
                return Results.Conflict(new { message = $"Asset tag '{assetTag}' is already used by another draft registration." });
            }
        }

        asset.UpdatedBy = currentUserAccessor.GetCurrentUser()?.UserName;
        asset.UpdatedAt = DateTime.UtcNow;

        if (!await assetRegistrationRepository.UpdateAsync(asset.Id, asset, cancellationToken))
        {
            return AssetRegistrationNotFound(assetRegistrationId);
        }

        await eventLogger.LogAsync(AssetRegistrationEntityType, asset.AssetRegistrationId, asset.BasicInformation.AssetName ?? asset.AssetRegistrationId, EventAction.Updated, cancellationToken);
        return Results.Ok(AssetRegistrationResponse.FromEntity(asset));
    }

    // Soft delete: the record stays in AssetRegistration with is_deleted = true and drops out of every list and lookup.
    private static async Task<IResult> DeleteAssetRegistrationAsync(
        string assetRegistrationId,
        IAssetRegistrationRepository assetRegistrationRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var asset = await assetRegistrationRepository.GetByAssetRegistrationIdAsync(assetRegistrationId, cancellationToken);
        if (asset is null
            || !await assetRegistrationRepository.SoftDeleteByAssetRegistrationIdAsync(assetRegistrationId, currentUserAccessor.GetCurrentUser()?.UserName, cancellationToken))
        {
            return AssetRegistrationNotFound(assetRegistrationId);
        }

        await eventLogger.LogAsync(AssetRegistrationEntityType, assetRegistrationId, asset.BasicInformation.AssetName ?? assetRegistrationId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    private static IResult AssetRegistrationNotFound(string assetRegistrationId)
    {
        return Results.NotFound(new { message = $"Asset registration '{assetRegistrationId}' was not found." });
    }

    private static async Task<IResult> SaveSectionAsync<TSection>(
        string assetRegistrationId,
        System.Linq.Expressions.Expression<Func<AssetRegistrationDraft, TSection?>> section,
        TSection value,
        int step,
        IAssetRegistrationDraftRepository draftRepository,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var draft = await draftRepository.UpdateSectionAsync(
            assetRegistrationId,
            section,
            value,
            step,
            currentUserAccessor.GetCurrentUser()?.UserName,
            cancellationToken);

        if (draft is null)
        {
            return DraftNotFound(assetRegistrationId);
        }

        await eventLogger.LogAsync(DraftEntityType, draft.AssetRegistrationId, draft.BasicInformation?.AssetName ?? draft.AssetRegistrationId, EventAction.Updated, cancellationToken);
        return Results.Ok(AssetRegistrationDraftResponse.FromEntity(draft));
    }

    // An asset tag must be unique across registered assets and every other draft.
    private static async Task<IResult?> CheckAssetTagAsync(
        string? assetTag,
        string? assetRegistrationId,
        IAssetRegistrationDraftRepository draftRepository,
        IAssetRegistrationRepository assetRegistrationRepository,
        CancellationToken cancellationToken)
    {
        if (assetTag is null)
        {
            return null;
        }

        if (await assetRegistrationRepository.AssetTagExistsAsync(assetTag, cancellationToken))
        {
            return Results.Conflict(new { message = $"An asset with tag '{assetTag}' is already registered." });
        }

        if (await draftRepository.AssetTagExistsAsync(assetTag, assetRegistrationId, cancellationToken))
        {
            return Results.Conflict(new { message = $"Asset tag '{assetTag}' is already used by another draft registration." });
        }

        return null;
    }

    private static async Task<IResult?> CheckPossibleDuplicatesAsync(
        AssetRegistrationDraft draft,
        IAssetRegistrationRepository assetRegistrationRepository,
        CancellationToken cancellationToken)
    {
        var basic = draft.BasicInformation ?? new AssetBasicInformation();
        var identifiers = new[] { basic.Barcode, basic.QrCode, basic.RfidTagId, basic.NfcUid }
            .Concat((draft.AdditionalInformation?.Identifiers ?? []).Select(identifier => identifier.Value))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var matches = await assetRegistrationRepository.FindPossibleDuplicatesAsync(basic.SerialNumber, identifiers, draft.AssetRegistrationId, cancellationToken);
        if (matches.Count == 0)
        {
            return null;
        }

        bool Same(string? value, string? other) => !string.IsNullOrWhiteSpace(value) && string.Equals(value.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase);

        var duplicates = matches.Select(match =>
        {
            var fields = new List<string>();
            if (Same(basic.SerialNumber, match.BasicInformation.SerialNumber))
            {
                fields.Add("Serial Number");
            }

            var matchCodes = new[] { match.BasicInformation.Barcode, match.BasicInformation.QrCode, match.BasicInformation.RfidTagId, match.BasicInformation.NfcUid };
            if (identifiers.Any(code => matchCodes.Any(matchCode => Same(code, matchCode))))
            {
                fields.Add("Barcode / QR / RFID / NFC");
            }

            return new { assetRegistrationId = match.AssetRegistrationId, assetTag = match.BasicInformation.AssetTag, assetName = match.BasicInformation.AssetName, fields };
        }).ToList();

        return Results.Conflict(new
        {
            message = "Possible duplicate: another registered asset has the same serial number or barcode / QR / RFID / NFC value. Use a new value, or submit again with allowDuplicates=true to register anyway.",
            duplicates
        });
    }

    private static IResult DraftNotFound(string assetRegistrationId)
    {
        return Results.NotFound(new { message = $"Asset registration draft '{assetRegistrationId}' was not found." });
    }

    private static readonly AssetBasicInformationDto EmptyBasicInformation =
        new(null, null, null, null, null, null, null, null, null, null, null, null);
}
