using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;

namespace Rendivo.Application.Catalog;

/// <summary>Adds a service to the current tenant (F-021). New services are active.</summary>
/// <param name="Deposit">Paid by guests and customers when they book; none when it's missing (DEP-001).</param>
public sealed record CreateServiceCommand(string Name, int? DurationMinutes, int? BufferMinutes, decimal? Price, decimal? Deposit = null)
    : ICommand<ServiceResponse>;

/// <summary>Changes a service; appointments already booked keep what they were booked with (SVC-003).</summary>
public sealed record UpdateServiceCommand(Guid ServiceId, string Name, int? DurationMinutes, int? BufferMinutes, decimal? Price, decimal? Deposit = null)
    : ICommand<ServiceResponse>;

/// <summary>Deactivates or reactivates a service. Services are never deleted (SVC-004).</summary>
public sealed record SetServiceActiveCommand(Guid ServiceId, bool IsActive) : ICommand<ServiceResponse>;

internal sealed class CreateServiceCommandValidator : AbstractValidator<CreateServiceCommand>
{
    public CreateServiceCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;
        RuleFor(command => command.Name).ValidServiceName();
        RuleFor(command => command.DurationMinutes).ValidDurationMinutes();
        RuleFor(command => command.BufferMinutes).ValidBufferMinutes();
        RuleFor(command => command.Price).ValidPrice();
        RuleFor(command => command.Deposit).ValidDeposit(command => command.Price);
    }
}

internal sealed class UpdateServiceCommandValidator : AbstractValidator<UpdateServiceCommand>
{
    public UpdateServiceCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;
        RuleFor(command => command.Name).ValidServiceName();
        RuleFor(command => command.DurationMinutes).ValidDurationMinutes();
        RuleFor(command => command.BufferMinutes).ValidBufferMinutes();
        RuleFor(command => command.Price).ValidPrice();
        RuleFor(command => command.Deposit).ValidDeposit(command => command.Price);
    }
}

internal sealed class CreateServiceCommandHandler(
    ITenantContext tenantContext,
    IServiceRepository services,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CreateServiceCommand, ServiceResponse>
{
    public async Task<Result<ServiceResponse>> Handle(CreateServiceCommand command, CancellationToken cancellationToken)
    {
        // The validator has ensured every value is present and in range.
        var service = Service.Create(
            tenantContext.RequiredTenantId(),
            command.Name,
            TimeSpan.FromMinutes(command.DurationMinutes!.Value),
            TimeSpan.FromMinutes(command.BufferMinutes!.Value),
            command.Price!.Value,
            timeProvider.GetUtcNow().UtcDateTime,
            command.Deposit ?? 0m);
        services.Add(service);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResponse.From(service);
    }
}

internal sealed class UpdateServiceCommandHandler(IServiceRepository services, IUnitOfWork unitOfWork)
    : ICommandHandler<UpdateServiceCommand, ServiceResponse>
{
    public async Task<Result<ServiceResponse>> Handle(UpdateServiceCommand command, CancellationToken cancellationToken)
    {
        var service = await services.GetByIdAsync(command.ServiceId, cancellationToken);
        if (service is null)
        {
            return ServiceErrors.NotFound;
        }

        service.Update(
            command.Name,
            TimeSpan.FromMinutes(command.DurationMinutes!.Value),
            TimeSpan.FromMinutes(command.BufferMinutes!.Value),
            command.Price!.Value,
            command.Deposit ?? 0m);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResponse.From(service);
    }
}

internal sealed class SetServiceActiveCommandHandler(
    IServiceRepository services,
    IAppointmentRepository appointments,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<SetServiceActiveCommand, ServiceResponse>
{
    public async Task<Result<ServiceResponse>> Handle(SetServiceActiveCommand command, CancellationToken cancellationToken)
    {
        var service = await services.GetByIdAsync(command.ServiceId, cancellationToken);
        if (service is null)
        {
            return ServiceErrors.NotFound;
        }

        if (command.IsActive)
        {
            service.Activate();
        }
        else if (await appointments.AnyActiveUpcomingAsync(null, service.Id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            return ServiceErrors.HasUpcomingAppointments;
        }
        else
        {
            service.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResponse.From(service);
    }
}
