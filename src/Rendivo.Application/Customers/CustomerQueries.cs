using FluentValidation;
using Rendivo.Application.Abstractions.Messaging;
using Rendivo.Application.Booking;
using Rendivo.Domain.Common;
using Rendivo.Domain.Customers;
using Rendivo.Domain.Users;

namespace Rendivo.Application.Customers;

/// <summary>
/// The business's customers, by name, with their completed appointments and no-shows (F-028, CUS-001). An email finds
/// the customer with exactly that email; other text finds names containing it. At most <see cref="MaxResults"/>.
/// </summary>
public sealed record ListCustomersQuery(string? Search) : IQuery<IReadOnlyList<CustomerRecordResponse>>
{
    public const int MaxResults = 100;
}

/// <summary>One of the business's customers, with their completed appointments and no-shows (F-028, CUS-001).</summary>
public sealed record GetCustomerQuery(Guid CustomerId) : IQuery<CustomerRecordResponse>;

/// <param name="HasAccount">Registered, rather than a guest (AUTH-012).</param>
/// <param name="CompletedCount">Appointments marked completed.</param>
/// <param name="NoShowCount">Appointments marked a no-show.</param>
public sealed record CustomerRecordResponse(
    Guid Id,
    string Name,
    string Email,
    string? Phone,
    bool HasAccount,
    bool IsEmailVerified,
    int CompletedCount,
    int NoShowCount,
    DateTime CreatedAtUtc)
{
    internal static CustomerRecordResponse From(Customer customer, CustomerOutcomes outcomes) => new(
        customer.Id,
        customer.Name,
        customer.Email.Value,
        customer.Phone,
        !customer.IsGuest,
        customer.EmailVerifiedAtUtc is not null,
        outcomes.Completed,
        outcomes.NoShows,
        customer.CreatedAtUtc);
}

/// <summary>How a customer's appointments ended.</summary>
public sealed record CustomerOutcomes(int Completed, int NoShows)
{
    public static readonly CustomerOutcomes None = new(0, 0);
}

internal sealed class ListCustomersQueryValidator : AbstractValidator<ListCustomersQuery>
{
    public ListCustomersQueryValidator() =>
        RuleFor(query => query.Search).MaximumLength(EmailAddress.MaxLength).WithMessage($"Use at most {EmailAddress.MaxLength} characters.");
}

internal sealed class ListCustomersQueryHandler(ICustomerRepository customers, IAppointmentRepository appointments)
    : IQueryHandler<ListCustomersQuery, IReadOnlyList<CustomerRecordResponse>>
{
    public async Task<Result<IReadOnlyList<CustomerRecordResponse>>> Handle(ListCustomersQuery query, CancellationToken cancellationToken)
    {
        var search = query.Search?.Trim();
        IReadOnlyList<Customer> found;
        if (EmailAddress.TryCreate(search, out var email))
        {
            found = await customers.GetByEmailAsync(email, cancellationToken) is { } customer ? [customer] : [];
        }
        else
        {
            found = await customers.SearchByNameAsync(search, ListCustomersQuery.MaxResults, cancellationToken);
        }

        var outcomes = await appointments.CountOutcomesAsync([.. found.Select(customer => customer.Id)], cancellationToken);
        return Result<IReadOnlyList<CustomerRecordResponse>>.Success(
            [.. found.Select(customer => CustomerRecordResponse.From(customer, outcomes.GetValueOrDefault(customer.Id, CustomerOutcomes.None)))]);
    }
}

internal sealed class GetCustomerQueryHandler(ICustomerRepository customers, IAppointmentRepository appointments)
    : IQueryHandler<GetCustomerQuery, CustomerRecordResponse>
{
    public async Task<Result<CustomerRecordResponse>> Handle(GetCustomerQuery query, CancellationToken cancellationToken)
    {
        var customer = await customers.GetByIdAsync(query.CustomerId, cancellationToken);
        if (customer is null)
        {
            return CustomerErrors.NotFound;
        }

        var outcomes = await appointments.CountOutcomesAsync([customer.Id], cancellationToken);
        return CustomerRecordResponse.From(customer, outcomes.GetValueOrDefault(customer.Id, CustomerOutcomes.None));
    }
}
