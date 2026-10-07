using System.Net;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Application.Staff;
using Rendivo.Application.Tenants;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>Guests and customers booking for themselves at a <see cref="BookingSetup"/> business.</summary>
internal static class SelfBookingTestData
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> BookAsGuestAsync(
        this BookingSetup setup,
        HttpClient client,
        DateTime startUtc,
        string? email = null,
        Guid? staffMemberId = null,
        string? clientIp = null) =>
        client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments", new
        {
            serviceId = setup.Service.Id,
            staffMemberId = staffMemberId ?? setup.StaffMember.Id,
            startUtc,
            guest = new { name = "Maria Santos", email = email ?? TestApi.UniqueEmail("guest"), phone = "+63 917 555 0199" },
        }, clientIp: clientIp);

    public static async Task<AppointmentResponse> BookAsGuestOkAsync(this BookingSetup setup, HttpClient client, DateTime startUtc, string? email = null)
    {
        var response = await setup.BookAsGuestAsync(client, startUtc, email);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<AppointmentResponse>();
    }

    public static Task<HttpResponseMessage> VerifyAsync(this BookingSetup setup, HttpClient client, Guid appointmentId, string code) =>
        client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/appointments/{appointmentId}/verify", new { code });

    /// <summary>Books as a guest and confirms the booking with the emailed code.</summary>
    public static async Task<VerifiedAppointmentResponse> BookAndVerifyAsGuestAsync(
        this BookingSetup setup,
        HttpClient client,
        CapturedEmails emails,
        DateTime startUtc,
        string? email = null)
    {
        email ??= TestApi.UniqueEmail("guest");
        var pending = await setup.BookAsGuestOkAsync(client, startUtc, email);
        var response = await setup.VerifyAsync(client, pending.Id, emails.LastCodeTo(email));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<VerifiedAppointmentResponse>();
    }

    public static Task<HttpResponseMessage> RegisterCustomerAsync(this HttpClient client, string slug, string email, string password = TestApi.Password) =>
        client.SendAsync(HttpMethod.Post, $"/t/{slug}/customers", new { name = "Paolo Reyes", email, phone = "+63 917 555 0123", password });

    public static async Task<SessionResponse> RegisterCustomerOkAsync(this HttpClient client, string slug, string? email = null)
    {
        var response = await client.RegisterCustomerAsync(slug, email ?? TestApi.UniqueEmail("customer"));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
        return await response.ReadAsync<SessionResponse>();
    }

    public static Task<HttpResponseMessage> BookAsCustomerAsync(this BookingSetup setup, HttpClient client, string token, DateTime startUtc) =>
        client.SendAsync(HttpMethod.Post, $"/t/{setup.Slug}/my/appointments", new
        {
            serviceId = setup.Service.Id,
            staffMemberId = setup.StaffMember.Id,
            startUtc,
        }, token);

    /// <summary>Another staff member who offers the service and works the same hours.</summary>
    public static async Task<StaffMemberResponse> AddStaffMemberAsync(this BookingSetup setup, HttpClient client)
    {
        var staffMember = await client.CreateStaffMemberAsync(setup.OwnerToken);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { setup.Service.Id } }, setup.OwnerToken);
        var hours = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = Enum.GetValues<DayOfWeek>().Select(day => new { dayOfWeek = day.ToString(), start = "09:00", end = "12:00" }),
        }, setup.OwnerToken);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK);

        return staffMember;
    }

    /// <summary>Changes the business's guest limit through the settings endpoint.</summary>
    public static async Task SetGuestLimitAsync(this BookingSetup setup, HttpClient client, int maxGuestBookingsPerDay)
    {
        var settings = await (await client.SendAsync(HttpMethod.Get, "/tenant/settings", token: setup.OwnerToken)).ReadAsync<TenantSettingsResponse>();
        var response = await client.SendAsync(HttpMethod.Put, "/tenant/settings", settings with { MaxGuestBookingsPerDay = maxGuestBookingsPerDay }, setup.OwnerToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(CancellationToken));
    }

    /// <summary>Makes a pending booking expire, as if its 15 minutes had passed (GST-009).</summary>
    public static async Task ExpirePendingAsync(this SqlServerFixture sqlServer, Guid appointmentId)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE Appointments SET PendingExpiresAtUtc = DATEADD(second, -1, SYSUTCDATETIME()) WHERE Id = {appointmentId}",
            CancellationToken);
    }

    /// <summary>Makes a booking's codes expire, as if their 10 minutes had passed, while the booking itself hasn't.</summary>
    public static async Task ExpireCodesAsync(this SqlServerFixture sqlServer, Guid appointmentId)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE VerificationCodes SET ExpiresAtUtc = DATEADD(second, -1, SYSUTCDATETIME()) WHERE AppointmentId = {appointmentId}",
            CancellationToken);
    }
}
