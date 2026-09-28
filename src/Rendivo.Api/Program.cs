using Rendivo.Api.Health;
using Rendivo.Application;
using Rendivo.Infrastructure;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Instance ??= $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}");

builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Rendivo API";
    document.Info.Description = "Rendivo — booked for you. A multi-tenant booking platform for small service businesses.";
    return Task.CompletedTask;
}));

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevelopmentDatabaseCreation(builder.Configuration);
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();

app.MapStaticAssets();
app.MapOpenApi();
app.MapScalarApiReference(options => options
    .WithTitle("Rendivo API")
    .WithFavicon("/favicon.svg"));

app.MapHealthEndpoints();

app.Run();
