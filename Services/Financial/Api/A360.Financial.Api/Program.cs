
using A360.Financial.Api.IoC;
using A360.Financial.Api.Middlewares;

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

builder.Services.AddFinancialApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseFinancialApiMiddlewares();

await app.RunAsync();
