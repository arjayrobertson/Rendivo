using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Application.Payments;
using Rendivo.Application.Verification;

namespace Rendivo.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddScoped<IDispatcher, Dispatcher>();

        // The host provides the IMeterFactory (OBS-003).
        services.AddSingleton<RendivoMetrics>();
        services.AddScoped<SessionIssuer>();
        services.AddScoped<BookingSchedule>();
        services.AddScoped<BookingTargets>();
        services.AddScoped<AppointmentMover>();
        services.AddScoped<SelfBookingDesk>();
        services.AddScoped<SelfServiceAccess>();
        services.AddScoped<VerificationCodeIssuer>();
        services.AddScoped<BookingConfirmation>();
        services.AddValidatorsFromAssembly(assembly, includeInternalTypes: true);
        AddHandlers(services, assembly, typeof(ICommandHandler<,>));
        AddHandlers(services, assembly, typeof(IQueryHandler<,>));
        AddHandlers(services, assembly, typeof(IDomainEventHandler<>));

        return services;
    }

    private static void AddHandlers(IServiceCollection services, Assembly assembly, Type openHandlerInterface)
    {
        var handlers = assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == openHandlerInterface)
                .Select(contract => (Contract: contract, Implementation: type)));

        foreach (var (contract, implementation) in handlers)
        {
            services.AddScoped(contract, implementation);
        }
    }
}
