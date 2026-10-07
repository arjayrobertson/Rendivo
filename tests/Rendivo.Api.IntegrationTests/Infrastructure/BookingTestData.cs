using System.Net;
using Microsoft.EntityFrameworkCore;
using Rendivo.Application.Auth;
using Rendivo.Application.Booking;
using Rendivo.Application.Catalog;
using Rendivo.Application.Staff;

namespace Rendivo.Api.IntegrationTests.Infrastructure;

/// <summary>
/// A business ready to take bookings: a 60-minute service with a 15-minute buffer, offered by one staff member who
/// works 09:00–12:00 every day in Manila (UTC+8). Slots start every 15 minutes.
/// </summary>
internal sealed record BookingSetup(SessionResponse Owner, ServiceResponse Service, StaffMemberResponse StaffMember)
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    /// <summary>Ten days from today in Manila: inside the booking window and well past the lead time.</summary>
    public static DateOnly Day { get; } = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Manila)).AddDays(10);

    public string Slug => Owner.Tenant!.Slug;

    public string OwnerToken => Owner.AccessToken;

    /// <summary>A Manila time on <see cref="Day"/> (or <paramref name="day"/>) in UTC: 09:00 there is 01:00 UTC.</summary>
    public static DateTime At(int hour, int minute, DateOnly? day = null) =>
        (day ?? Day).ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Utc).AddHours(-8);

    public static async Task<BookingSetup> CreateAsync(HttpClient client)
    {
        var owner = await client.RegisterAsync();
        var service = await client.CreateServiceAsync(owner.AccessToken, durationMinutes: 60, bufferMinutes: 15, price: 1_200m);
        var staffMember = await client.CreateStaffMemberAsync(owner.AccessToken);
        await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/services", new { serviceIds = new[] { service.Id } }, owner.AccessToken);
        var hours = await client.SendAsync(HttpMethod.Put, $"/staff/{staffMember.Id}/working-hours", new
        {
            ranges = Enum.GetValues<DayOfWeek>().Select(day => new { dayOfWeek = day.ToString(), start = "09:00", end = "12:00" }),
        }, owner.AccessToken);
        hours.StatusCode.ShouldBe(HttpStatusCode.OK);

        return new BookingSetup(owner, service, staffMember);
    }

    public Task<HttpResponseMessage> BookAsync(HttpClient client, DateTime startUtc, string? email = null, Guid? staffMemberId = null, Guid? serviceId = null) =>
        client.SendAsync(HttpMethod.Post, "/appointments", new
        {
            serviceId = serviceId ?? Service.Id,
            staffMemberId = staffMemberId ?? StaffMember.Id,
            startUtc,
            customer = new { name = "Juan dela Cruz", email = email ?? TestApi.UniqueEmail("customer"), phone = "+63 917 555 0100" },
        }, OwnerToken);

    public async Task<AppointmentResponse> BookOkAsync(HttpClient client, DateTime startUtc, string? email = null)
    {
        var response = await BookAsync(client, startUtc, email);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await response.ReadAsync<AppointmentResponse>();
    }
}

internal static class BookingTestDatabase
{
    /// <summary>Moves an appointment directly in the database, keeping its length, to arrange a time the API wouldn't book.</summary>
    public static async Task MoveAppointmentAsync(this SqlServerFixture sqlServer, Guid appointmentId, DateTime startUtc)
    {
        await using var db = sqlServer.CreateDbContext(tenantId: null);
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE Appointments
            SET EndUtc = DATEADD(second, DATEDIFF(second, StartUtc, EndUtc), {startUtc}),
                BlockedUntilUtc = DATEADD(second, DATEDIFF(second, StartUtc, BlockedUntilUtc), {startUtc}),
                StartUtc = {startUtc}
            WHERE Id = {appointmentId}
            """,
            TestContext.Current.CancellationToken);
    }
}
