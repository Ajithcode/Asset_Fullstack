using MongoDB.Driver;
using A360.Asset.Api.Endpoints;
using A360.Asset.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;

namespace A360.Asset.Api.IoC;

public static class AssetServiceCollectionExtensions
{
    public static IServiceCollection AddAssetApiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var mongoDbSettings = new MongoDbSettings
        {
            ConnectionString = configuration[$"{MongoDbSettings.SectionName}:ConnectionString"] ?? string.Empty,
            DatabaseName = configuration[$"{MongoDbSettings.SectionName}:DatabaseName"] ?? string.Empty
        };

        mongoDbSettings.Validate();

        services.AddSingleton(mongoDbSettings);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoDbSettings.ConnectionString));
        services.AddSingleton(serviceProvider =>
        {
            var client = serviceProvider.GetRequiredService<IMongoClient>();
            return client.GetDatabase(mongoDbSettings.DatabaseName);
        });

        services.AddSingleton<ISequenceGenerator, MongoSequenceGenerator>();

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddA360JwtAuthentication(configuration);
        // Sign-in + role permissions also when the frontend calls this service directly on its own port
        services.AddA360AccessGuard(configuration, "Assets");

        // Upload Images / Upload Document store their files through the Media service.
        services.AddHttpClient(A360.Asset.Api.Services.MediaUploadClient.ClientName, client =>
        {
            client.BaseAddress = new Uri((configuration["Services:MediaUrl"] ?? "http://localhost:5300").TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromMinutes(2);
        });
        services.AddScoped<A360.Asset.Api.Services.IMediaUploadClient, A360.Asset.Api.Services.MediaUploadClient>();
        // Asset Criticality reads its levels from the MDM Criticality master (cached).
        services.AddHttpClient(A360.Asset.Api.Services.CriticalityLevelClient.ClientName, client =>
        {
            client.BaseAddress = new Uri((configuration["Services:MasterDataUrl"] ?? "http://masterdatamanagement:5500").TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddScoped<A360.Asset.Api.Services.ICriticalityLevelClient, A360.Asset.Api.Services.CriticalityLevelClient>();
        services.AddScoped<A360.Security.ICriticalityPermissionService, A360.Security.CriticalityPermissionService>();
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            "Asset",
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<AssetRegistrationDraftRepository>();
        services.AddScoped<IAssetRegistrationDraftRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetRegistrationDraftRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetRegistrationDraftRepository>());

        services.AddScoped<AssetRegistrationRepository>();
        services.AddScoped<IAssetRegistrationRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetRegistrationRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetRegistrationRepository>());

        services.AddScoped<AssetCategoryRepository>();
        services.AddScoped<IAssetCategoryRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCategoryRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCategoryRepository>());

        services.AddScoped<AssetCategoryTypeRepository>();
        services.AddScoped<IAssetCategoryTypeRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCategoryTypeRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCategoryTypeRepository>());

        services.AddScoped<AssetModelRepository>();
        services.AddScoped<IAssetModelRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetModelRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetModelRepository>());

        services.AddScoped<AssetHierarchyItemRepository>();
        services.AddScoped<IAssetHierarchyItemRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetHierarchyItemRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetHierarchyItemRepository>());

        services.AddScoped<AssetComponentRepository>();
        services.AddScoped<IAssetComponentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetComponentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetComponentRepository>());
        services.AddScoped<AssetComponentStructureRepository>();
        services.AddScoped<IAssetComponentStructureRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetComponentStructureRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetComponentStructureRepository>());

        services.AddScoped<AssetCustomFieldRepository>();
        services.AddScoped<IAssetCustomFieldRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCustomFieldRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCustomFieldRepository>());

        services.AddScoped<AssetFieldGroupRepository>();
        services.AddScoped<IAssetFieldGroupRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetFieldGroupRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetFieldGroupRepository>());

        services.AddScoped<AssetLifecycleRepository>();
        services.AddScoped<IAssetLifecycleRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetLifecycleRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetLifecycleRepository>());

        services.AddScoped<AssetFieldLayoutRepository>();
        services.AddScoped<IAssetFieldLayoutRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetFieldLayoutRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetFieldLayoutRepository>());
        services.AddScoped<AssetFieldLayoutEndpoints.LayoutContextLoader>();

        services.AddScoped<AssetDocumentRepository>();
        services.AddScoped<IAssetDocumentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetDocumentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetDocumentRepository>());

        services.AddScoped<AssetImageRepository>();
        services.AddScoped<IAssetImageRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetImageRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetImageRepository>());

        services.AddScoped<AssetRelationshipRepository>();
        services.AddScoped<IAssetRelationshipRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetRelationshipRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetRelationshipRepository>());

        services.AddScoped<AssetConditionAssessmentRepository>();
        services.AddScoped<IAssetConditionAssessmentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetConditionAssessmentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetConditionAssessmentRepository>());

        services.AddScoped<AssetStatusConditionChangeRepository>();
        services.AddScoped<IAssetStatusConditionChangeRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetStatusConditionChangeRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetStatusConditionChangeRepository>());

        services.AddScoped<AssetCriticalityAssessmentRepository>();
        services.AddScoped<IAssetCriticalityAssessmentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityAssessmentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityAssessmentRepository>());
        services.AddScoped<IAssetCriticalityLandingRepository, AssetCriticalityLandingRepository>();

        // Asset Criticality configuration masters (criteria, templates, approval matrix, review intervals)
        services.AddScoped<AssetCriticalityCriteriaRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityCriteriaRepository>());
        services.AddScoped<AssetCriticalityTemplateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityTemplateRepository>());
        services.AddScoped<AssetCriticalityApprovalRuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityApprovalRuleRepository>());
        services.AddScoped<AssetCriticalityReassessmentRuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityReassessmentRuleRepository>());
        services.AddScoped<A360.Asset.Api.Endpoints.AssessmentServices>();
        services.AddScoped<AssetCriticalityHistoryRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetCriticalityHistoryRepository>());
        services.AddScoped<A360.Asset.Api.Services.AssetCriticalityConfigSeeder>();

        services.AddScoped<AssetRiskMitigationActionRepository>();
        services.AddScoped<IAssetRiskMitigationActionRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetRiskMitigationActionRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetRiskMitigationActionRepository>());

        services.AddScoped<AssetAssignmentRepository>();
        services.AddScoped<IAssetAssignmentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetAssignmentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetAssignmentRepository>());

        services.AddScoped<AssetBulkAssignmentRepository>();
        services.AddScoped<IAssetBulkAssignmentRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetBulkAssignmentRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetBulkAssignmentRepository>());

        services.AddScoped<AssetImportExportJobRepository>();
        services.AddScoped<IAssetImportExportJobRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetImportExportJobRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetImportExportJobRepository>());
        services.AddScoped<IAssignmentMasterDataRepository, AssignmentMasterDataRepository>();
        services.AddScoped<IAssetImportMasterDataRepository, AssetImportMasterDataRepository>();

        services.AddScoped<AssetAuditRepository>();
        services.AddScoped<IAssetAuditRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetAuditRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetAuditRepository>());
        services.AddScoped<AssetAuditResultRepository>();
        services.AddScoped<IAssetAuditResultRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetAuditResultRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetAuditResultRepository>());
        services.AddScoped<AssetComplianceHoldRepository>();
        services.AddScoped<IAssetComplianceHoldRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetComplianceHoldRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetComplianceHoldRepository>());

        services.AddScoped<AssetDisposalRequestRepository>();
        services.AddScoped<IAssetDisposalRequestRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetDisposalRequestRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetDisposalRequestRepository>());

        services.AddScoped<AssetServiceRequestRepository>();
        services.AddScoped<IAssetServiceRequestRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetServiceRequestRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetServiceRequestRepository>());
        services.AddScoped<IMaintenanceLookupRepository, MaintenanceLookupRepository>();
        services.AddScoped<IStatusConditionLookupRepository, StatusConditionLookupRepository>();

        // Read-only: the dashboard reads tracking records from the shared database, so it needs no indexes of its own.
        services.AddScoped<A360.Asset.Repository.Dashboard.IAssetDashboardRepository, A360.Asset.Repository.Dashboard.AssetDashboardRepository>();
        services.AddScoped<A360.Asset.Repository.Activity.IAssetActivityRepository, A360.Asset.Repository.Activity.AssetActivityRepository>();

        services.AddScoped<AssetDedupRulesRepository>();
        services.AddScoped<IAssetDedupRulesRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetDedupRulesRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetDedupRulesRepository>());

        services.AddScoped<AssetDedupDismissalRepository>();
        services.AddScoped<IAssetDedupDismissalRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetDedupDismissalRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetDedupDismissalRepository>());

        services.AddScoped<AssetMergeRepository>();
        services.AddScoped<IAssetMergeRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetMergeRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetMergeRepository>());

        services.AddHostedService<MongoIndexHostedService>();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();

        return services;
    }
}
