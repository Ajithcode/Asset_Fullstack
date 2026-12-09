
using A360.Contracts.Api.IoC;
using A360.Contracts.Api.Middlewares;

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

builder.Services.AddContractsApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseContractsApiMiddlewares();

await app.RunAsync();
