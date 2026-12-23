using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.ChecklistEngine;

/// <summary>
/// Shared Platform Services › Checklist Engine. One module with three sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>ChecklistItems — the library of reusable questions: /api/checklist-engine/items</item>
/// <item>Templates — sections of items, scoring rules, published versions: /api/checklist-engine/templates</item>
/// <item>ReusableAcrossModules — which template each module uses where (/api/checklist-engine/bindings), and the
/// checklists filled in for module records (/api/checklist-engine/checklists)</item>
/// </list>
/// Shared holds what they all use (settings, numbering, answer rules, notifications).
/// </summary>
public static class ChecklistEngineModule
{
    public const string Name = "Checklist Engine";

    public static IServiceCollection AddChecklistEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection(ChecklistEngineSettings.SectionName).Get<ChecklistEngineSettings>() ?? new ChecklistEngineSettings());

        services.AddScoped<ChecklistItemRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistItemRepository>());
        services.AddScoped<ChecklistTemplateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistTemplateRepository>());
        services.AddScoped<ChecklistTemplateVersionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistTemplateVersionRepository>());
        services.AddScoped<ChecklistTransferRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistTransferRepository>());
        services.AddScoped<ChecklistBindingRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistBindingRepository>());
        services.AddScoped<ChecklistCategoryRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistCategoryRepository>());
        services.AddScoped<ChecklistRunRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ChecklistRunRepository>());

        services.AddSingleton<ChecklistNumbers>();
        services.AddScoped<ChecklistNotifier>();
        services.AddScoped<ChecklistRunner>();
        if (configuration.GetValue("ChecklistEngine:SeedCategories", true))
        {
            services.AddHostedService<ChecklistCategorySeeder>();
        }

        return services;
    }

    public static WebApplication MapChecklistEngineModule(this WebApplication app)
    {
        app.MapChecklistItemEndpoints();       // Checklist Items
        app.MapChecklistTemplateEndpoints();   // Templates
        app.MapChecklistTemplateActivityEndpoints(); // Templates › versions, usage, history, import / export
        app.MapChecklistCategoryEndpoints();   // Categories
        app.MapChecklistModuleMappingEndpoints(); // Reusable across modules › module mapping
        app.MapChecklistReuseEndpoints();      // Reusable across modules
        return app;
    }
}
