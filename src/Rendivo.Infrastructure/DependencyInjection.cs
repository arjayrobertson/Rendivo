using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rendivo.Application.Abstractions.Authentication;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Payments;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Catalog;
using Rendivo.Application.Customers;
using Rendivo.Application.Payments;
using Rendivo.Application.Scheduling;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Application.Users;
using Rendivo.Application.Verification;
using Rendivo.Infrastructure.Authentication;
using Rendivo.Infrastructure.Caching;
using Rendivo.Infrastructure.Database;
using Rendivo.Infrastructure.Health;
using Rendivo.Infrastructure.Notifications;
using Rendivo.Infrastructure.Outbox;
using Rendivo.Infrastructure.Payments;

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

        // Registered before AddDbContext, which keeps it: the context moves domain events into the outbox (HIS-002).
        services.AddScoped(provider => new RendivoDbContext(
            provider.GetRequiredService<DbContextOptions<RendivoDbContext>>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<DomainEventOutbox>(),
            provider.GetRequiredService<CacheInvalidation>()));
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
        services.AddScoped<IAppointmentHistoryRepository, AppointmentHistoryRepository>();
        services.AddScoped<IAppointmentReminderRepository, AppointmentReminderRepository>();
        services.AddScoped<ICustomerDirectory, CustomerDirectory>();
        services.AddOptions<CustomerOptions>()
            .Bind(configuration.GetSection(CustomerOptions.SectionName))
            .Validate(customers => Enum.IsDefined(customers.AccountLinking), "Customers:AccountLinking must be PerBusiness or AllBusinesses.")
            .ValidateOnStart();
        services.AddScoped<IBookingLocks, SqlServerBookingLocks>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddOptions<PaymentOptions>()
            .Bind(configuration.GetSection(PaymentOptions.SectionName))
            .Validate(payments => payments.Provider == PaymentOptions.FakeProvider, "Payments:Provider must be Fake, the only provider so far.")
            .Validate(
                payments => payments.WebhookSecret.Length >= 32,
                "Payments:WebhookSecret must be at least 32 characters. Outside Development, set it with the Payments__WebhookSecret environment variable.")
            .ValidateOnStart();
        services.AddSingleton<FakePaymentProvider>();
        services.AddSingleton<IPaymentProvider>(provider => provider.GetRequiredService<FakePaymentProvider>());

        services.AddHybridCache();
        services.AddOptions<AvailabilityCacheOptions>()
            .Bind(configuration.GetSection(AvailabilityCacheOptions.SectionName))
            .Validate(availability => availability.CacheDuration >= TimeSpan.Zero, "Availability:CacheDuration can't be negative.")
            .ValidateOnStart();
        services.AddSingleton<IAvailabilityCache, HybridAvailabilityCache>();
        services.AddScoped<CacheInvalidation>();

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
        services.AddSingleton<DomainEventDispatcher>();
        services.AddScoped<OutboxWriter>();
        services.AddScoped<OutboxSender>();
        services.AddScoped<IOutbox, OutboxDelivery>();
        services.AddScoped<INotificationOutbox, NotificationOutbox>();
        services.AddScoped<DomainEventOutbox>();
        services.AddScoped<IEventScheduler, EventScheduler>();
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
