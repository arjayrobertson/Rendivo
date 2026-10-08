using System.Text.Json.Serialization;
using Rendivo.Api.Auth;
using Rendivo.Api.Booking;
using Rendivo.Api.Catalog;
using Rendivo.Api.Customers;
using Rendivo.Api.Errors;
using Rendivo.Api.Health;
using Rendivo.Api.OpenApi;
using Rendivo.Api.Platform;
using Rendivo.Api.Scheduling;
using Rendivo.Api.Staff;
using Rendivo.Api.Tenancy;
using Rendivo.Api.Tenants;
using Rendivo.Application;
using Rendivo.Infrastructure;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services));

builder.Services.AddRendivoProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddRendivoOpenApi();

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddRendivoAuthentication(builder.Configuration)
    .AddRendivoTenancy();

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevelopmentDatabaseMigration();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();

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
app.MapCustomerAccountEndpoints();
app.MapCustomerBookingEndpoints();
app.MapPlatformEndpoints();

app.Run();
