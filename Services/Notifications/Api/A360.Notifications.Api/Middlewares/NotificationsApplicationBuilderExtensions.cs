using A360.Notifications.Api.Endpoints;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Notifications.Api.Middlewares;

public static class NotificationsApplicationBuilderExtensions
{
    public static WebApplication UseNotificationsApiMiddlewares(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Notifications" }))
            .WithName("NotificationsHealth")
            .WithTags("Health");

        app.MapNotificationEndpoints();
        app.MapNotificationRuleEndpoints();

        return app;
    }
}
