using System.Text.Json.Serialization;
using Rendivo.Api.Auth;
using Rendivo.Api.Booking;
using Rendivo.Api.Catalog;
using Rendivo.Api.Customers;
using Rendivo.Api.Dashboard;
using Rendivo.Api.Errors;
using Rendivo.Api.Health;
using Rendivo.Api.Hosting;
using Rendivo.Api.Observability;
using Rendivo.Api.OpenApi;
using Rendivo.Api.Payments;
using Rendivo.Api.Platform;
using Rendivo.Api.RateLimiting;
using Rendivo.Api.Scheduling;
using Rendivo.Api.Staff;
using Rendivo.Api.Tenancy;
using Rendivo.Api.Tenants;
using Rendivo.Application;
using Rendivo.Infrastructure;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog also hands each event to OpenTelemetry, which exports it with the trace it belongs to (OBS-001).
builder.Services.AddSerilog(
    (services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services),
    writeToProviders: true);
builder.AddRendivoTelemetry();

builder.Services.AddRendivoForwardedHeaders(builder.Configuration);
builder.Services.AddRendivoProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddRendivoOpenApi();

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddRendivoAuthentication(builder.Configuration)
    .AddRendivoTenancy()
    .AddRendivoRateLimiting(builder.Configuration);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevelopmentDatabaseMigration();
}

var app = builder.Build();

app.UseRendivoForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

// The host's own logger, which hands events to its OpenTelemetry provider, rather than the static one, which belongs
// to whichever host started last (tests start several).
app.UseSerilogRequestLogging(options => options.Logger = app.Services.GetRequiredService<Serilog.ILogger>());
app.UseTenantOnRequestSpan();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Every endpoint states who may call it; EndpointAccessTests fails for one that doesn't.
app.MapStaticAssets().AllowAnonymous();
app.MapOpenApi().AllowAnonymous();
app.MapScalarApiReference(options => options
        .WithTitle("Rendivo API")
        .WithFavicon("/favicon.svg")
        .AddPreferredSecuritySchemes([OpenApiSetup.BearerScheme])
        .EnablePersistentAuthentication())
    .AllowAnonymous();

app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapTenantEndpoints();
app.MapServiceEndpoints();
app.MapStaffEndpoints();
app.MapBookingPageEndpoints();
app.MapAppointmentEndpoints();
app.MapCustomerEndpoints();
app.MapDashboardEndpoints();
app.MapPaymentEndpoints();
app.MapCustomerAccountEndpoints();
app.MapCustomerBookingEndpoints();
app.MapPlatformEndpoints();

app.Run();
