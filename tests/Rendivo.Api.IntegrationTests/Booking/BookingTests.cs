using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Booking;
using Rendivo.Application.Scheduling;
using Rendivo.Domain.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Booking;

[Trait("Feature", "F-048")]
public class BookingTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "BKG-008")]
    public async Task An_owner_books_a_slot_for_a_customer()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var response = await setup.BookAsync(client, At(9, 0), " Juan@Example.com ");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var appointment = await response.ReadAsync<AppointmentResponse>();
        response.Headers.Location?.ToString().ShouldBe($"/appointments/{appointment.Id}");
        appointment.ShouldSatisfyAllConditions(
            a => a.Status.ShouldBe(AppointmentStatus.Confirmed),
            a => a.StartUtc.ShouldBe(At(9, 0)),
            a => a.EndUtc.ShouldBe(At(10, 0)),
            a => a.BlockedUntilUtc.ShouldBe(At(10, 15)),
            a => a.PriceAtBooking.ShouldBe(1_200m),
            a => a.Customer.Email.ShouldBe("juan@example.com"),
            a => a.Version.ShouldNotBeNullOrEmpty());
    }

    [Fact]
    [Trait("Rule", "SVC-003")]
    [Trait("Rule", "BKG-008")]
    public async Task Changing_the_service_later_doesnt_change_the_appointment()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));

        await client.SendAsync(HttpMethod.Put, $"/services/{setup.Service.Id}", new
        {
            name = "Pricier service",
            durationMinutes = 90,
            bufferMinutes = 30,
            price = 2_000m,
        }, setup.OwnerToken);
        var reread = await (await client.SendAsync(HttpMethod.Get, $"/appointments/{booked.Id}", token: setup.OwnerToken)).ReadAsync<AppointmentResponse>();

        reread.ShouldBe(booked);
    }

    [Fact]
    public async Task A_customer_is_found_by_email_and_reused()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");

        var first = await setup.BookOkAsync(client, At(9, 0), email);
        var second = await setup.BookOkAsync(client, At(10, 15), email.ToUpperInvariant());

        second.Customer.Id.ShouldBe(first.Customer.Id);
    }

    [Fact]
    [Trait("Rule", "BKG-002")]
    public async Task Appointments_dont_overlap_but_one_may_start_when_the_buffer_ends()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await setup.BookOkAsync(client, At(9, 0)); // Blocked until 10:15.

        var overlapping = await setup.BookAsync(client, At(10, 0));
        var afterBuffer = await setup.BookAsync(client, At(10, 15));

        overlapping.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await overlapping.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");
        afterBuffer.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [Trait("Rule", "BKG-001")]
    [Trait("Rule", "BKG-007")]
    [InlineData(13, 0, "Booking.OutsideWorkingHours")]
    [InlineData(11, 30, "Booking.OutsideWorkingHours")]
    [InlineData(9, 7, "Booking.InvalidSlot")]
    public async Task The_start_must_be_a_slot_in_working_hours(int hour, int minute, string code)
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var response = await setup.BookAsync(client, At(hour, minute));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.ProblemCodeAsync()).ShouldBe(code);
    }

    [Fact]
    [Trait("Rule", "BKG-003")]
    public async Task Time_off_refuses_bookings()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await client.SendAsync(
            HttpMethod.Post, $"/staff/{setup.StaffMember.Id}/time-off", new { startUtc = At(9, 30), endUtc = At(10, 0) }, setup.OwnerToken);

        var response = await setup.BookAsync(client, At(9, 0));

        (await response.ProblemCodeAsync()).ShouldBe("Booking.StaffUnavailable");
    }

    [Fact]
    [Trait("Rule", "BKG-004")]
    public async Task The_staff_member_must_offer_the_active_service()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await client.CreateServiceAsync(setup.OwnerToken);

        var notOffered = await setup.BookAsync(client, At(9, 0), serviceId: other.Id);
        await client.SendAsync(HttpMethod.Post, $"/services/{setup.Service.Id}/deactivate", token: setup.OwnerToken);
        var inactive = await setup.BookAsync(client, At(9, 0));

        (await notOffered.ProblemCodeAsync()).ShouldBe("Booking.ServiceNotOffered");
        (await inactive.ProblemCodeAsync()).ShouldBe("Booking.ServiceNotOffered");
    }

    [Fact]
    [Trait("Rule", "BKG-005")]
    [Trait("Rule", "BKG-006")]
    public async Task Bookings_respect_the_lead_time_and_booking_window()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        var tooSoon = await setup.BookAsync(client, DateTime.UtcNow.AddMinutes(30));
        var tooLate = await setup.BookAsync(client, At(9, 0, Day.AddDays(60)));

        tooSoon.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await tooSoon.ProblemCodeAsync()).ShouldBe("Booking.LeadTimeNotMet");
        (await tooSoon.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("at least 2 hours ahead");
        (await tooLate.ProblemCodeAsync()).ShouldBe("Booking.OutsideBookingWindow");
    }

    [Fact]
    [Trait("Rule", "TEN-004")]
    public async Task A_suspended_business_takes_no_bookings()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var operatorEmail = TestApi.UniqueEmail("operator");
        await client.RegisterAsync(email: operatorEmail);
        await sqlServer.MakePlatformAdminAsync(operatorEmail);
        var admin = await client.SignInAsync(operatorEmail);
        await client.SendAsync(HttpMethod.Post, $"/platform/tenants/{setup.Slug}/suspend", token: admin.AccessToken);

        var response = await setup.BookAsync(client, At(9, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Tenant.Suspended");
    }

    [Fact]
    [Trait("Rule", "AVL-003")]
    public async Task A_booked_slot_and_its_buffer_leave_availability()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await setup.BookOkAsync(client, At(10, 15)); // Blocked 10:15–11:30.

        var availability = await (await client.GetAsync(
            $"/t/{setup.Slug}/availability?serviceId={setup.Service.Id}&staffMemberId={setup.StaffMember.Id}&date={Day:yyyy-MM-dd}",
            TestContext.Current.CancellationToken)).ReadAsync<AvailabilityResponse>();

        // 09:00 is blocked until exactly 10:15; 09:15 to 10:00 would run into it; from 11:30 nothing fits before 12:00.
        availability.Slots.Select(slot => slot.StartUtc).ShouldBe([At(9, 0)]);
    }

    [Fact]
    public async Task Bookings_need_every_detail_and_only_owners_book()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var (_, staff) = await client.CreateSignedInStaffMemberAsync(setup.Owner);

        var empty = await client.SendAsync(HttpMethod.Post, "/appointments", new { customer = new { name = "", email = "nope" } }, setup.OwnerToken);
        var byStaff = await client.SendAsync(HttpMethod.Post, "/appointments", new { }, staff.AccessToken);

        (await empty.ReadAsync<ValidationProblem>()).Errors.Keys
            .ShouldBe(["serviceId", "staffMemberId", "startUtc", "customer.name", "customer.email"], ignoreOrder: true);
        byStaff.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
