using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Common;
using Rendivo.Application.Users;
using Rendivo.Application.Verification;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Verification;

namespace Rendivo.Application.Booking;

/// <summary>
/// Confirms a pending booking with the code emailed for it (GST-007). It also verifies the customer's email, and their
/// account's when they have one (AUTH-013). The confirmation email carries the booking's manage link (GST-012).
/// </summary>
public sealed record VerifyAppointmentCommand(Guid AppointmentId, string Code) : ICommand<VerifiedAppointmentResponse>;

/// <param name="ManageToken">
/// The secret in the booking's manage link, for viewing, cancelling, or rescheduling it without signing in (GST-012).
/// It's also emailed; keep it private.
/// </param>
public sealed record VerifiedAppointmentResponse(AppointmentResponse Appointment, string ManageToken);

/// <summary>Emails a new code for a pending booking; it replaces earlier ones (GST-008), within the send limits (GST-010).</summary>
public sealed record ResendAppointmentCodeCommand(Guid AppointmentId) : ICommand<VerificationCodeSentResponse>;

/// <param name="ExpiresAtUtc">When the new code stops working.</param>
public sealed record VerificationCodeSentResponse(DateTime ExpiresAtUtc);

internal sealed class VerifyAppointmentCommandValidator : AbstractValidator<VerifyAppointmentCommand>
{
    public VerifyAppointmentCommandValidator() =>
        RuleFor(command => command.Code).NotEmpty().WithMessage("Enter the code we emailed you.");
}

internal sealed class VerifyAppointmentCommandHandler(
    IAppointmentRepository appointments,
    ICustomerRepository customers,
    IUserRepository users,
    IVerificationCodeRepository codes,
    IBookingLocks locks,
    BookingTargets targets,
    INotificationSender notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<VerifyAppointmentCommand, VerifiedAppointmentResponse>
{
    public async Task<Result<VerifiedAppointmentResponse>> Handle(VerifyAppointmentCommand command, CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        if (appointment is null)
        {
            return AppointmentErrors.NotFound;
        }

        string? manageToken = null;
        Result<Result> attempted;
        try
        {
            // The attempt is saved even when the code is wrong, so every wrong attempt counts (GST-008): the outer
            // result commits the transaction, and the inner one says how the attempt went.
            attempted = await unitOfWork.InTransactionAsync<Result>(
                async transactionToken =>
                {
                    await locks.LockCodeAttemptsAsync(appointment.Id, transactionToken);

                    var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                    if (appointment.HasExpiredAt(nowUtc))
                    {
                        return Result<Result>.Success(Result.Failure(BookingErrors.PendingExpired));
                    }

                    if (appointment.Status != AppointmentStatus.Pending)
                    {
                        return Result<Result>.Success(Result.Failure(AppointmentErrors.InvalidStatusTransition));
                    }

                    var code = await codes.GetLatestForAppointmentAsync(appointment.Id, transactionToken);
                    var used = code?.Use(command.Code, nowUtc) ?? Result.Failure(VerificationErrors.CodeInvalid);
                    if (used.IsSuccess)
                    {
                        var confirmed = appointment.Confirm(nowUtc);
                        if (confirmed.IsFailure)
                        {
                            return Result<Result>.Success(confirmed);
                        }

                        var customer = (await customers.GetByIdAsync(appointment.CustomerId, transactionToken))!;
                        customer.MarkEmailVerified(nowUtc);
                        if (customer.UserId is { } userId && await users.GetByIdAsync(userId, transactionToken) is { } account)
                        {
                            account.MarkEmailVerified(nowUtc);
                        }

                        (manageToken, var manageTokenHash) = SecretTokens.Create();
                        appointment.SetManageTokenHash(manageTokenHash);
                    }

                    await unitOfWork.SaveChangesAsync(transactionToken);
                    return Result<Result>.Success(used);
                },
                cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // The appointment changed meanwhile, for example it was cancelled.
            return AppointmentErrors.ConcurrencyConflict;
        }

        if (attempted.Value.IsFailure)
        {
            return attempted.Value.Error;
        }

        var verifiedCustomer = (await customers.GetByIdAsync(appointment.CustomerId, cancellationToken))!;
        if (await targets.OfAsync(appointment, cancellationToken) is { } target)
        {
            await notifications.SendBookingConfirmedAsync(
                new BookingConfirmedNotification(verifiedCustomer.Email.Value, verifiedCustomer.Name, target.Business, target.Details(appointment), manageToken!),
                CancellationToken.None);
        }

        return new VerifiedAppointmentResponse(AppointmentResponse.From(appointment, verifiedCustomer), manageToken!);
    }
}

internal sealed class ResendAppointmentCodeCommandHandler(
    IAppointmentRepository appointments,
    ICustomerRepository customers,
    BookingTargets targets,
    VerificationCodeIssuer codes,
    INotificationSender notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<ResendAppointmentCodeCommand, VerificationCodeSentResponse>
{
    public async Task<Result<VerificationCodeSentResponse>> Handle(ResendAppointmentCodeCommand command, CancellationToken cancellationToken)
    {
        var appointment = await appointments.GetByIdAsync(command.AppointmentId, cancellationToken);
        var customer = appointment is null ? null : await customers.GetByIdAsync(appointment.CustomerId, cancellationToken);
        var target = appointment is null ? null : await targets.OfAsync(appointment, cancellationToken);
        if (appointment is null || customer is null || target is null)
        {
            return AppointmentErrors.NotFound;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (appointment.HasExpiredAt(nowUtc))
        {
            return BookingErrors.PendingExpired;
        }

        if (appointment.Status != AppointmentStatus.Pending)
        {
            return AppointmentErrors.InvalidStatusTransition;
        }

        var issued = await unitOfWork.InTransactionAsync<(VerificationCode Code, string PlainCode)>(
            async transactionToken =>
            {
                var code = await codes.IssueAsync(
                    customer.Email,
                    ipAddress => VerificationCode.ForAppointment(appointment.TenantId, customer.Email, appointment.Id, ipAddress, nowUtc),
                    nowUtc,
                    transactionToken);
                if (code.IsSuccess)
                {
                    await unitOfWork.SaveChangesAsync(transactionToken);
                }

                return code;
            },
            cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        await notifications.SendVerificationCodeAsync(
            new VerificationCodeNotification(
                customer.Email.Value, customer.Name, target.Business, issued.Value.PlainCode, issued.Value.Code.ExpiresAtUtc, target.Details(appointment)),
            CancellationToken.None);

        return new VerificationCodeSentResponse(issued.Value.Code.ExpiresAtUtc);
    }
}
