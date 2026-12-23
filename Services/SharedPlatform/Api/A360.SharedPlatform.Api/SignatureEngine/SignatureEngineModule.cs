using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.SignatureEngine;

/// <summary>
/// Shared Platform Services › Signature Engine. One module with three sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>DigitalSignature — people sign Document Engine documents (a version) and module records with a meaning and a
/// reason; sealed (HMAC-SHA256), verifiable, revocable; signature profiles: /api/signature-engine/signatures, /profile, /subjects</item>
/// <item>Stamp — stamp designs (approved, QC passed, company seal …) drawn as SVG, applied and sealed like signatures:
/// /api/signature-engine/stamps, /stamp-impressions</item>
/// <item>Approval — signature requests in order (sign-off), sign / decline / cancel / remind, completion stamp, in-app
/// notices: /api/signature-engine/approvals</item>
/// </list>
/// The screens: /signing-requests (Digital Signature, DSR-), /approval-requests (Approval, APR-), /workflows, /templates,
/// /signers, /settings, /providers, /people, and /stamps/summary|export|bulk. Default stamps and workflows are seeded (SignatureEngine:SeedDefaults).
/// These are electronic signatures sealed by this service, not certificate (PKI / PAdES) signatures inside PDF files.
/// </summary>
public static class SignatureEngineModule
{
    public const string Name = "Signature Engine";

    public static IServiceCollection AddSignatureEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection(SignatureEngineSettings.SectionName).Get<SignatureEngineSettings>() ?? new SignatureEngineSettings());

        services.AddScoped<ElectronicSignatureRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ElectronicSignatureRepository>());
        services.AddScoped<SignatureProfileRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SignatureProfileRepository>());
        services.AddScoped<StampDesignRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<StampDesignRepository>());
        services.AddScoped<StampImpressionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<StampImpressionRepository>());
        services.AddScoped<SignatureRequestRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SignatureRequestRepository>());
        services.AddSingleton<SignatureKeyStore>();
        services.AddScoped<SigningWorkflowRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SigningWorkflowRepository>());
        services.AddScoped<SignatureTemplateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SignatureTemplateRepository>());
        services.AddScoped<StampImageRepository>();
        services.AddScoped<SignerContactRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SignerContactRepository>());
        services.AddScoped<SignatureOptionsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SignatureOptionsRepository>());

        services.AddSingleton<SignatureNumbers>();
        services.AddSingleton<SignatureSeal>();
        services.AddScoped<SignatureNotifier>();
        services.AddScoped<SignatureSubjects>();
        services.AddScoped<SignatureService>();
        services.AddScoped<StampService>();
        services.AddScoped<SignatureRequestService>();
        services.AddScoped<ScreenRequestService>();
        services.AddScoped<SignedCopyService>();
        services.AddScoped<SignatureCareService>();
        services.AddHostedService<SignatureCareWorker>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;  // signed copies
        if (configuration.GetValue(SignatureEngineSettings.SectionName + ":SeedDefaults", true))
        {
            services.AddHostedService<SignatureSeeder>();
        }

        return services;
    }

    public static WebApplication MapSignatureEngineModule(this WebApplication app)
    {
        app.MapDigitalSignatureEndpoints();  // Digital Signature
        app.MapStampEndpoints();             // Stamp
        app.MapApprovalEndpoints();          // Approval
        app.MapSigningRequestEndpoints();    // Digital Signature signing requests, Approval requests (the screens)
        app.MapSigningWorkflowEndpoints();   // Signing Workflows, Signature Templates, Signer Management
        app.MapSignatureComplianceEndpoints();  // Compliance & Settings, Certificates & Providers, signer directory, stamped copies
        return app;
    }
}
