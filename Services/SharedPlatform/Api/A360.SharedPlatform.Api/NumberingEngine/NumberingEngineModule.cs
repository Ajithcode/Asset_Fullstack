using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.NumberingEngine;

/// <summary>
/// Shared Platform Services › Numbering Engine. One module with three sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>AutoNumbering — issue the next number for any module's record type (with an issue register, look-up and
/// voiding), and preview the next number: /api/numbering-engine/numbers; the Numbering Rules screen: /api/numbering-engine/rules</item>
/// <item>ConfigurableFormat — number formats as token patterns ("WO-{YYYY}-{CTX:site}-{SEQ:5}") with start, step,
/// reset (never / yearly / monthly / daily), time zone and per-site counters: /api/numbering-engine/formats</item>
/// <item>AllModules — the catalogue of every module's numbered record types, with the rule in effect, the next number
/// and how many were issued: /api/numbering-engine/modules; Module Numbering Configuration: /api/numbering-engine/modules/configuration</item>
/// </list>
/// The numbering itself is the shared A360.Repository.Sequences.NumberingService every service already uses, so an
/// active format here changes the numbers of that module straight away: format → Administration sequence → built-in default.
/// </summary>
public static class NumberingEngineModule
{
    public const string Name = "Numbering Engine";

    public static IServiceCollection AddNumberingEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<NumberFormatRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NumberFormatRepository>());
        services.AddScoped<IssuedNumberRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IssuedNumberRepository>());
        services.AddScoped<NumberedRecordTypeRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NumberedRecordTypeRepository>());

        services.AddScoped<NumberPrefixRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NumberPrefixRepository>());
        services.AddScoped<NumberingSettingsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NumberingSettingsRepository>());
        services.AddScoped<NumberingAuditRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NumberingAuditRepository>());

        services.AddSingleton<NumberingNumbers>();
        services.AddScoped<NumberingAudit>();
        services.AddScoped<AutoNumberingService>();
        services.AddScoped<NumberFormatCommands>();
        services.AddScoped<NumberingCatalog>();
        if (configuration.GetValue("NumberingEngine:SeedCatalog", true))
        {
            services.AddHostedService<NumberingCatalogSeeder>();
        }

        return services;
    }

    public static WebApplication MapNumberingEngineModule(this WebApplication app)
    {
        app.MapAutoNumberingEndpoints();          // Auto Numbering › issue / preview / void numbers
        app.MapNumberingRuleEndpoints();          // Auto Numbering › Numbering Rules
        app.MapNumberingSetupEndpoints();         // Number Series, Sequence Control, Prefixes & Suffixes, Reset & Audit, Settings
        app.MapConfigurableFormatEndpoints();     // Configurable Format
        app.MapAllModulesEndpoints();             // All Modules › catalogue
        app.MapModuleConfigurationEndpoints();    // All Modules › Module Numbering Configuration
        return app;
    }
}
