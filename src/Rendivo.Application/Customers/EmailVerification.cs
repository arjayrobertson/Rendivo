using FluentValidation;
using Rendivo.Application.Abstractions.Data;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Booking;
using Rendivo.Application.Tenants;
using Rendivo.Application.Verification;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Verification;

namespace Rendivo.Application.Customers;

/// <summary>
/// Emails the signed-in customer a code that verifies their account's email (AUTH-013), within the send limits
/// (GST-010). A new code replaces earlier ones.
/// </summary>
public sealed record SendEmailVerificationCodeCommand : ICommand<VerificationCodeSentResponse>;

/// <summary>Verifies the signed-in customer's account email with the code emailed to them (AUTH-013).</summary>
public sealed record VerifyEmailCommand(string Code) : ICommand<EmailVerifiedResponse>;

public sealed record EmailVerifiedResponse(string Email, DateTime VerifiedAtUtc);

internal sealed class VerifyEmailCommandValidator : AbstractValidator<VerifyEmailCommand>
{
    public VerifyEmailCommandValidator() =>
        RuleFor(command => command.Code).NotEmpty().WithMessage("Enter the code we emailed you.");
}

internal sealed class SendEmailVerificationCodeCommandHandler(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    SelfServiceAccess access,
    VerificationCodeIssuer codes,
    INotificationSender notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<SendEmailVerificationCodeCommand, VerificationCodeSentResponse>
{
    public async Task<Result<VerificationCodeSentResponse>> Handle(SendEmailVerificationCodeCommand command, CancellationToken cancellationToken)
    {
        var current = await access.CurrentCustomerAsync(requireVerifiedEmail: false, cancellationToken);
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (current.IsFailure || tenant is null)
        {
            return current.Error ?? CustomerErrors.EmailNotVerified;
        }

        var (customer, account) = current.Value;
        if (account.IsEmailVerified)
        {
            return CustomerErrors.EmailAlreadyVerified;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var issued = await unitOfWork.InTransactionAsync<(VerificationCode Code, string PlainCode)>(
            async transactionToken =>
            {
                var code = await codes.IssueAsync(
                    account.Email,
                    ipAddress => VerificationCode.ForAccount(tenant.Id, account.Email, account.Id, ipAddress, nowUtc),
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
                account.Email.Value,
                customer.Name,
                new BusinessDetails(tenant.Name, tenant.Slug.Value, tenant.TimeZoneId),
                issued.Value.PlainCode,
                issued.Value.Code.ExpiresAtUtc,
                Booking: null),
            CancellationToken.None);

        return new VerificationCodeSentResponse(issued.Value.Code.ExpiresAtUtc);
    }
}

internal sealed class VerifyEmailCommandHandler(
    SelfServiceAccess access,
    IVerificationCodeRepository codes,
    IBookingLocks locks,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<VerifyEmailCommand, EmailVerifiedResponse>
{
    public async Task<Result<EmailVerifiedResponse>> Handle(VerifyEmailCommand command, CancellationToken cancellationToken)
    {
        var current = await access.CurrentCustomerAsync(requireVerifiedEmail: false, cancellationToken);
        if (current.IsFailure)
        {
            return current.Error;
        }

        var (customer, account) = current.Value;
        if (account.IsEmailVerified)
        {
            return CustomerErrors.EmailAlreadyVerified;
        }

        // As with booking codes, wrong attempts are saved and counted one at a time (GST-008).
        var attempted = await unitOfWork.InTransactionAsync<Result>(
            async transactionToken =>
            {
                await locks.LockCodeAttemptsAsync(account.Id, transactionToken);

                var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                var code = await codes.GetLatestForAccountAsync(account.Id, transactionToken);
                var used = code?.Use(command.Code, nowUtc) ?? Result.Failure(VerificationErrors.CodeInvalid);
                if (used.IsSuccess)
                {
                    account.MarkEmailVerified(nowUtc);
                    customer.MarkEmailVerified(nowUtc);
                }

                await unitOfWork.SaveChangesAsync(transactionToken);
                return Result<Result>.Success(used);
            },
            cancellationToken);

        return attempted.Value.IsFailure
            ? attempted.Value.Error
            : new EmailVerifiedResponse(account.Email.Value, account.EmailVerifiedAtUtc!.Value);
    }
}
