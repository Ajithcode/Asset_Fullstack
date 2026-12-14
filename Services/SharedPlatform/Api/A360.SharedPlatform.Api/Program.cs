
using A360.SharedPlatform.Api.IoC;
using A360.SharedPlatform.Api.Middlewares;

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

builder.Services.AddSharedPlatformApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseSharedPlatformApiMiddlewares();

await app.RunAsync();
