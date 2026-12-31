using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Api.Middlewares;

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

builder.Services.AddAuditComplianceApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseAuditComplianceApiMiddlewares();

await app.RunAsync();
