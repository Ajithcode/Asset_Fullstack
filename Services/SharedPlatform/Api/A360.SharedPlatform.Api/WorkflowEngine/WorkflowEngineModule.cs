using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.WorkflowEngine;

/// <summary>
/// Shared Platform Services › Workflow Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>WorkflowBuilder — design workflows (steps and arrows), check and publish versions: /api/workflow-engine/definitions</item>
/// <item>Approvals — each person's approvals and tasks, decide and hand on: /api/workflow-engine/tasks</item>
/// <item>TasksInstances — start, follow and cancel workflow runs (the runner): /api/workflow-engine/instances; and tasks created
/// by hand with an assignee and SLA due time: /api/workflow-engine/task-instances</item>
/// <item>SlaEscalation — SLA states, escalation levels and the SLA overview: /api/workflow-engine/sla</item>
/// </list>
/// Shared holds what they all use (caller access, settings, numbering, notifications).
/// </summary>
public static class WorkflowEngineModule
{
    public const string Name = "Workflow Engine";

    public static IServiceCollection AddWorkflowEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection(WorkflowEngineSettings.SectionName).Get<WorkflowEngineSettings>() ?? new WorkflowEngineSettings());

        services.AddScoped<WorkflowDefinitionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowDefinitionRepository>());
        services.AddScoped<WorkflowVersionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowVersionRepository>());
        services.AddScoped<WorkflowInstanceRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowInstanceRepository>());
        services.AddScoped<WorkflowTaskInstanceRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowTaskInstanceRepository>());
        services.AddScoped<WorkflowTaskRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowTaskRepository>());

        services.AddScoped<WorkflowSetupRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowSetupRepository>());
        services.AddScoped<WorkflowDelegationRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowDelegationRepository>());
        services.AddScoped<WorkflowDelegations>();
        services.AddScoped<WorkflowPeople>();
        services.AddSingleton<A360.Repository.Outbox.IOutboxHandler, WorkflowAlertHandler>(); // overdue messages by email / SMS

        services.AddSingleton<WorkflowNumbers>();
        services.AddScoped<WorkflowNotifier>();
        services.AddScoped<WorkflowSlaCalendar>(); // business-hours SLAs through the Calendar Engine
        services.AddScoped<WorkflowTaskSla>();
        services.AddScoped<WorkflowSlaRuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowSlaRuleRepository>());
        services.AddScoped<WorkflowEscalationTemplateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WorkflowEscalationTemplateRepository>());
        services.AddScoped<WorkflowRunner>();
        services.AddScoped<WorkflowTaskInstanceService>();
        services.AddScoped<WorkflowSlaMonitor>();
        services.AddHostedService<WorkflowSlaWorker>();

        return services;
    }

    public static WebApplication MapWorkflowEngineModule(this WebApplication app)
    {
        app.MapWorkflowDefinitionEndpoints();   // Workflow Builder
        app.MapWorkflowSetupEndpoints();        // Workflow Builder: settings, and what forms pick from
        app.MapWorkflowTaskEndpoints();         // Approvals
        app.MapWorkflowDelegationEndpoints();   // Approvals: delegation
        app.MapWorkflowRunRowEndpoints();       // Approvals and Tasks / Instances: the lists, and the approval history
        app.MapWorkflowInstanceEndpoints();     // Tasks / Instances: workflow runs
        app.MapWorkflowTaskInstanceEndpoints(); // Tasks / Instances: tasks created by hand (Create Task)
        app.MapApprovalRequestEndpoints();      // Approvals screen: new request, tabs, cards, bulk decide
        app.MapWorkflowSlaEndpoints();          // SLA & Escalation
        app.MapWorkflowSlaRuleEndpoints();      // SLA & Escalation: SLA rules (policies)
        app.MapEscalationTemplateEndpoints();   // SLA & Escalation: escalation templates
        app.MapWorkflowNoteEndpoints(app.Services.GetRequiredService<A360.SharedPlatform.Api.DocumentEngine.Shared.DocumentEngineSettings>().UploadRequestBytes);
        return app;
    }
}
