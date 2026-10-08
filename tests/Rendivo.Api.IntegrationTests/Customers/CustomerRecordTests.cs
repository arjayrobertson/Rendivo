using System.Net;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Customers;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Customers;

[Trait("Feature", "F-028")]
public class CustomerRecordTests(SqlServerFixture sqlServer)
{
    [Fact]
    [Trait("Rule", "CUS-001")]
    public async Task Owners_see_each_customers_completed_appointments_and_no_shows()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var email = TestApi.UniqueEmail("customer");
        var completed = await setup.BookOkAsync(client, At(9, 0), email);
        var missed = await setup.BookOkAsync(client, At(10, 30), email);
        await setup.BookOkAsync(client, At(9, 0, Day.AddDays(1)), email);
        await sqlServer.MoveAppointmentAsync(completed.Id, DateTime.UtcNow.AddHours(-3));
        await sqlServer.MoveAppointmentAsync(missed.Id, DateTime.UtcNow.AddHours(-1));
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{completed.Id}/complete", token: setup.OwnerToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.SendAsync(HttpMethod.Post, $"/appointments/{missed.Id}/no-show", token: setup.OwnerToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var byEmail = await client.SendAsync(HttpMethod.Get, $"/customers?search={Uri.EscapeDataString(email.ToUpperInvariant())}", token: setup.OwnerToken);
        var found = (await byEmail.ReadAsync<List<CustomerRecordResponse>>()).ShouldHaveSingleItem();
        var one = await (await client.SendAsync(HttpMethod.Get, $"/customers/{found.Id}", token: setup.OwnerToken)).ReadAsync<CustomerRecordResponse>();

        found.ShouldSatisfyAllConditions(
            customer => customer.Email.ShouldBe(email),
            customer => customer.CompletedCount.ShouldBe(1),
            customer => customer.NoShowCount.ShouldBe(1),
            customer => customer.HasAccount.ShouldBeFalse());
        one.ShouldBe(found);
    }

    [Fact]
    [Trait("Rule", "CUS-001")]
    public async Task Owners_find_customers_by_name()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        await setup.BookOkAsync(client, At(9, 0)); // Juan dela Cruz
        await setup.BookAsGuestOkAsync(client, At(10, 30)); // Maria Santos

        var all = await (await client.SendAsync(HttpMethod.Get, "/customers", token: setup.OwnerToken)).ReadAsync<List<CustomerRecordResponse>>();
        var marias = await (await client.SendAsync(HttpMethod.Get, "/customers?search=maria", token: setup.OwnerToken)).ReadAsync<List<CustomerRecordResponse>>();

        all.Select(customer => customer.Name).ShouldBe(["Juan dela Cruz", "Maria Santos"]);
        marias.ShouldHaveSingleItem().Name.ShouldBe("Maria Santos");
    }

    [Fact]
    [Trait("Rule", "CUS-001")]
    [Trait("Rule", "TEN-005")]
    public async Task Only_the_businesss_owners_see_its_customers()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var other = await CreateAsync(client);
        var booked = await setup.BookOkAsync(client, At(9, 0));
        var (_, staff) = await client.CreateSignedInStaffMemberAsync(setup.Owner);

        var otherOwner = await client.SendAsync(HttpMethod.Get, $"/customers/{booked.Customer.Id}", token: other.OwnerToken);
        var staffMember = await client.SendAsync(HttpMethod.Get, "/customers", token: staff.AccessToken);

        otherOwner.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await otherOwner.ProblemCodeAsync()).ShouldBe("Customer.NotFound");
        staffMember.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
