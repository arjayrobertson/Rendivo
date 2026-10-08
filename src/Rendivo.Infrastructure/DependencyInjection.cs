using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Booking;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Application.Verification;
using Rendivo.Infrastructure.Authentication;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Health;
using Rendivo.Infrastructure.Notifications;
using Rendivo.Infrastructure.Outbox;

namespace Rendivo.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Rendivo";

    /// <summary>Tag for checks that must pass before the API receives traffic.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// Adds the database, repositories, password hashing, and email through the outbox. The host registers the
    /// <see cref="Application.Abstractions.Tenancy.ITenantContext"/> the database filters by.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddDbContext<RendivoDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<RendivoDbContext>());
        services.AddScoped<ITenantRepository, TenantRepository>();
        services.AddScoped<ITenantMembershipRepository, TenantMembershipRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IServiceRepository, ServiceRepository>();
        services.AddScoped<IStaffMemberRepository, StaffMemberRepository>();
        services.AddScoped<IScheduleExceptionRepository, ScheduleExceptionRepository>();
        services.AddScoped<IStaffInvitationRepository, StaffInvitationRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<IVerificationCodeRepository, VerificationCodeRepository>();
        services.AddScoped<IBookingLocks, SqlServerBookingLocks>();

        var email = configuration.GetSection(EmailOptions.SectionName);
        services.Configure<EmailOptions>(email);
        services.AddSingleton<EmailNotificationSender>();
        if (string.IsNullOrWhiteSpace(email[nameof(EmailOptions.SmtpHost)]))
        {
            services.AddSingleton<IEmailTransport, LogEmailTransport>();
        }
        else
        {
            services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        }

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .Validate(
                outbox => outbox.HasValidPayloadKey(),
                $"Outbox:PayloadKey must be {OutboxOptions.PayloadKeyBytes} bytes in base64. "
                + "Outside Development, set it with the Outbox__PayloadKey environment variable.")
            .Validate(outbox => outbox.PollInterval > TimeSpan.Zero, "Outbox:PollInterval must be positive.")
            .Validate(outbox => outbox.RetryDelay > TimeSpan.Zero, "Outbox:RetryDelay must be positive.")
            .ValidateOnStart();
        services.AddSingleton<OutboxPayloadProtector>();
        services.AddScoped<OutboxSender>();
        services.AddScoped<INotificationOutbox, NotificationOutbox>();
        services.AddHostedService<OutboxProcessor>();

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag], timeout: TimeSpan.FromSeconds(5));

        return services;
    }

    /// <summary>
    /// Applies EF Core migrations at startup, creating the database if it's missing. For Development only; other
    /// environments apply migrations as a deployment step.
    /// </summary>
    public static IServiceCollection AddDevelopmentDatabaseMigration(this IServiceCollection services)
    {
        services.AddHostedService<DevelopmentDatabaseMigrator>();

        return services;
    }
}
