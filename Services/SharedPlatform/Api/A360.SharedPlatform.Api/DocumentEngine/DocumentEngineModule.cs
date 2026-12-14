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
/// </list>
/// Shared holds settings ("DocumentEngine"), numbering (DOC-), file rules, the access policy and <see cref="DocumentRecords"/>.
/// </summary>
public static class DocumentEngineModule
{
    public const string Name = "Document Engine";

    public static IServiceCollection AddDocumentEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection(DocumentEngineSettings.SectionName).Get<DocumentEngineSettings>() ?? new DocumentEngineSettings());

        services.AddScoped<PlatformDocumentRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<PlatformDocumentRepository>());
        services.AddScoped<DocumentVersionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentVersionRepository>());
        services.AddScoped<DocumentLinkRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentLinkRepository>());
        services.AddScoped<DocumentActivityRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DocumentActivityRepository>());
        services.AddSingleton<DocumentFileStore>();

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
        return app;
    }
}
