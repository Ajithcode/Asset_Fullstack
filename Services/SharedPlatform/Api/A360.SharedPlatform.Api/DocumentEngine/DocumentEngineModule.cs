using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.DocumentEngine;

/// <summary>
/// Shared Platform Services › Document Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>DocumentStorage — files with their details (category, tags, expiry) in MongoDB GridFS, search, download through
/// access checks, archive and delete: /api/document-engine/documents</item>
/// <item>VersionControl — numbered versions, restore, check-out / check-in: /api/document-engine/documents/{id}/versions, /check-out</item>
/// <item>AccessControl — Everyone / Restricted, grants to users and roles (View / Edit / Manage), owner, activity:
/// /api/document-engine/documents/{id}/access, /owner, /activity</item>
/// <item>LinkToRecords — documents on records of any module: /api/document-engine/links</item>
/// <item>Governance — metadata fields and the search index (/metadata), retention with legal hold (/retention), the audit
/// trail (/audit) and the client's settings (/settings)</item>
/// <item>Folders (/folders), approvals of versions, user groups with a permission matrix (/groups) and access policies (/policies).</item>
/// </list>
/// Shared holds settings ("DocumentEngine"), numbering (DOC-), file rules, the access policy and <see cref="DocumentRecords"/>.
/// </summary>
public static class DocumentEngineModule
{
    public const string Name = "Document Engine";

    public static IServiceCollection AddDocumentEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(DocumentEngineSettings.SectionName).Get<DocumentEngineSettings>() ?? new DocumentEngineSettings();
        services.AddSingleton(settings);
        // Multipart forms are capped at 128 MB by default: allow the largest upload (files × size). Each endpoint still has its own request limit.
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
            options.MultipartBodyLengthLimit = Math.Max(options.MultipartBodyLengthLimit, settings.UploadRequestBytes));

        services.AddScoped<PlatformDocumentRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<PlatformDocumentRepository>());
        services.AddScoped<DocumentVersionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentVersionRepository>());
        services.AddScoped<DocumentLinkRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentLinkRepository>());
        services.AddScoped<DocumentActivityRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentActivityRepository>());
        services.AddScoped<DocumentFolderRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentFolderRepository>());
        services.AddScoped<DocumentGroupRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentGroupRepository>());
        services.AddScoped<DocumentPolicyRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentPolicyRepository>());
        services.AddScoped<DocumentMetadataFieldRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentMetadataFieldRepository>());
        services.AddScoped<DocumentRetentionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentRetentionRepository>());
        services.AddScoped<DocumentOptionsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentOptionsRepository>());
        services.AddScoped<DocumentGovernanceService>();
        services.AddScoped<DocumentRecordSources>();
        services.AddSingleton<DocumentFileStore>();
        services.AddScoped<DocumentGroupAccess>();
        if (configuration.GetValue(DocumentEngineSettings.SectionName + ":SeedFolders", true))
        {
            services.AddHostedService<DocumentFolderSeeder>();
        }

        services.AddSingleton<DocumentNumbers>();
        services.AddScoped<DocumentRecords>();
        services.AddScoped<DocumentStorageService>();
        services.AddScoped<DocumentVersionService>();
        services.AddScoped<DocumentAccessService>();
        services.AddScoped<DocumentLinkService>();
        return services;
    }

    public static WebApplication MapDocumentEngineModule(this WebApplication app)
    {
        // Multipart overhead on top of the largest file.
        var maxRequestBytes = app.Services.GetRequiredService<DocumentEngineSettings>().MaxBytes + 1024 * 1024;
        app.MapDocumentStorageEndpoints(maxRequestBytes);  // Document Storage
        app.MapVersionControlEndpoints(maxRequestBytes);   // Version Control
        app.MapAccessControlEndpoints();                   // Access Control
        app.MapLinkToRecordsEndpoints();                   // Link to Records
        app.MapDocumentFolderEndpoints();                  // Document Storage › folders
        app.MapVersionControlSummaryEndpoints();           // Version Control cards, approval queue
        app.MapDocumentGroupEndpoints();                   // Access Control › user groups, permissions, policies
        app.MapDocumentGovernanceEndpoints();              // Metadata & Indexing, Retention & Archival, Audit Trail, Settings
        return app;
    }
}
