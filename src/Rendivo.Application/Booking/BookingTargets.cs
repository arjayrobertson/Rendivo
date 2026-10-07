using Rendivo.Application.Abstractions.Notifications;
using Rendivo.Application.Abstractions.Tenancy;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;
using Rendivo.Domain.Booking;
using Rendivo.Domain.Catalog;
using Rendivo.Domain.Common;
using Rendivo.Domain.Staff;
using Rendivo.Domain.Tenants;

namespace Rendivo.Application.Booking;

/// <summary>What a booking is for: the current business, a service, and a staff member who offers it.</summary>
internal sealed record BookingTarget(Tenant Tenant, Service Service, StaffMember StaffMember)
{
    public BusinessDetails Business => new(Tenant.Name, Tenant.Slug.Value, Tenant.TimeZoneId);

    public BookingDetails Details(Appointment appointment) => new(
        appointment.Id, Service.Name, StaffMember.DisplayName, appointment.StartUtc, appointment.EndUtc, appointment.PriceAtBooking);
}

internal sealed class BookingTargets(
    ITenantContext tenantContext,
    ITenantRepository tenants,
    IServiceRepository services,
    IStaffMemberRepository staff)
{
    /// <summary>
    /// The current business, if it takes bookings (TEN-004), with the service and a staff member who offers it, both
    /// active (BKG-004).
    /// </summary>
    public async Task<Result<BookingTarget>> FindAsync(Guid serviceId, Guid staffMemberId, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        if (tenant is null)
        {
            return TenantErrors.NotFound;
        }

        if (tenant.IsSuspended)
        {
            return TenantErrors.Suspended;
        }

        var service = await services.GetByIdAsync(serviceId, cancellationToken);
        if (service is null)
        {
            return ServiceErrors.NotFound;
        }

        var staffMember = await staff.GetByIdAsync(staffMemberId, cancellationToken);
        if (staffMember is null)
        {
            return StaffErrors.NotFound;
        }

        if (!Offers(staffMember, service))
        {
            return BookingErrors.ServiceNotOffered;
        }

        return new BookingTarget(tenant, service, staffMember);
    }

    /// <summary>The appointment's business, service, and staff member as they are now, for telling the customer about it.</summary>
    public async Task<BookingTarget?> OfAsync(Appointment appointment, CancellationToken cancellationToken)
    {
        var tenant = await tenants.GetByIdAsync(tenantContext.RequiredTenantId(), cancellationToken);
        var service = await services.GetByIdAsync(appointment.ServiceId, cancellationToken);
        var staffMember = await staff.GetByIdAsync(appointment.StaffMemberId, cancellationToken);

        return tenant is null || service is null || staffMember is null ? null : new BookingTarget(tenant, service, staffMember);
    }

    /// <summary>The staff member offers the service, and both are active (BKG-004).</summary>
    public static bool Offers(StaffMember staffMember, Service service) =>
        service.IsActive
        && staffMember.IsActive
        && staffMember.Services.Any(assignment => assignment.ServiceId == service.Id);
}
