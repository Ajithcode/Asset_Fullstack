
using A360.Notifications.Api.IoC;
using A360.Notifications.Api.Middlewares;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy
            .AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader();
    });
});

builder.Services.AddNotificationsApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseNotificationsApiMiddlewares();

await app.RunAsync();
