
using A360.MovementCustody.Api.IoC;
using A360.MovementCustody.Api.Middlewares;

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

builder.Services.AddMovementCustodyApiServices(
    builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");

app.UseMovementCustodyApiMiddlewares();

await app.RunAsync();
