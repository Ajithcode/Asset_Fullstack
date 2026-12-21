using A360.Inventory.Api.IoC;
using A360.Inventory.Api.Middlewares;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

builder.Services.AddInventoryApiServices(builder.Configuration);

var app = builder.Build();

app.UseCors("AllowAll");
app.UseInventoryApiMiddlewares();

await app.RunAsync();
