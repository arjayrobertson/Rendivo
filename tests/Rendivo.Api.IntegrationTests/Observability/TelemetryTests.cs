using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Rendivo.Api.IntegrationTests.Infrastructure;
using Rendivo.Application.Abstractions.Telemetry;
using Rendivo.Application.Booking;
using static Rendivo.Api.IntegrationTests.Infrastructure.BookingSetup;

namespace Rendivo.Api.IntegrationTests.Observability;

/// <summary>Traces, metrics, and logs through OpenTelemetry (F-060).</summary>
public class TelemetryTests(SqlServerFixture sqlServer)
{
    private const string VerificationEmail = "outbox Notification.VerificationCode";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    private CapturedTelemetry Telemetry => sqlServer.Api.Telemetry;

    [Fact]
    [Trait("Rule", "OBS-001")]
    [Trait("Rule", "OBS-002")]
    [Trait("Feature", "F-060")]
    public async Task A_request_is_traced_through_its_use_case_database_commands_and_emails()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);

        var response = await setup.BookAsGuestAsync(traced, At(9, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var request = await Telemetry.WaitForRequestSpanAsync(traceId, "POST", $"/t/{setup.Slug}/appointments");
        request.GetTagItem(RendivoTelemetry.Attributes.TenantId).ShouldBe(setup.Owner.Tenant!.TenantId);

        var spans = Telemetry.Spans(traceId);
        var useCase = spans.Where(span => span.DisplayName == "BookAsGuest").ShouldHaveSingleItem();
        useCase.ShouldSatisfyAllConditions(
            span => span.Source.Name.ShouldBe(RendivoTelemetry.Name),
            span => span.GetTagItem(RendivoTelemetry.Attributes.UseCaseKind).ShouldBe("command"),
            span => span.GetTagItem(RendivoTelemetry.Attributes.ErrorType).ShouldBeNull(),
            span => IsWithin(span, request, spans).ShouldBeTrue());
        spans.ShouldContain(span => span.Kind == ActivityKind.Client && span.ParentSpanId == useCase.SpanId, "Its database commands");

        // Sent by the request that saved it, the email is part of the request's trace (OBS-002).
        var email = spans.Where(span => span.DisplayName == VerificationEmail).ShouldHaveSingleItem();
        email.ShouldSatisfyAllConditions(
            span => span.ParentSpanId.ShouldBe(useCase.SpanId),
            span => span.Kind.ShouldBe(ActivityKind.Consumer),
            span => span.GetTagItem(RendivoTelemetry.Attributes.OutboxOutcome).ShouldBe("sent"),
            span => span.GetTagItem(RendivoTelemetry.Attributes.OutboxAttempt).ShouldBe(1));
    }

    [Fact]
    [Trait("Rule", "OBS-001")]
    public async Task Logs_carry_the_trace_of_their_request_and_health_checks_and_polling_are_not_traced()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var owner = await client.RegisterAsync();
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);

        (await traced.GetAsync(new Uri("/health/live", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await traced.GetAsync(new Uri($"/t/{owner.Tenant!.Slug}", UriKind.Relative), CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await Telemetry.WaitForRequestSpanAsync(traceId, "GET", $"/t/{owner.Tenant.Slug}");
        Telemetry.Spans(traceId).ShouldNotContain(span => Equals(span.GetTagItem("url.path"), "/health/live"));
        Telemetry.Logs(traceId).ShouldContain(log => log.Message.Contains(owner.Tenant.Slug) && log.Message.Contains("responded 200"));

        // Nor is the outbox's polling, several times a second in the test host: a database command needs another span.
        Telemetry.AllSpans.ShouldNotContain(span => span.Kind == ActivityKind.Client && span.ParentSpanId == default);
    }

    [Fact]
    [Trait("Rule", "OBS-002")]
    public async Task An_email_sent_in_the_background_starts_a_trace_linked_to_the_request_that_saved_it()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);
        var guest = TestApi.UniqueEmail("guest");
        sqlServer.Api.Emails.FailFor(guest);

        (await setup.BookAsGuestAsync(traced, At(9, 0), guest)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await Telemetry.WaitForRequestSpanAsync(traceId, "POST", $"/t/{setup.Slug}/appointments");
        var failed = Telemetry.Spans(traceId).Where(span => span.DisplayName == VerificationEmail).ShouldHaveSingleItem();
        failed.ShouldSatisfyAllConditions(
            span => span.GetTagItem(RendivoTelemetry.Attributes.OutboxOutcome).ShouldBe("failed"),
            span => span.GetTagItem(RendivoTelemetry.Attributes.ErrorType).ShouldBe(typeof(IOException).FullName),
            span => span.Status.ShouldBe(ActivityStatusCode.Error));
        var messageId = failed.GetTagItem(RendivoTelemetry.Attributes.OutboxMessageId);

        sqlServer.Api.Emails.RecoverFor(guest);
        await sqlServer.Api.Emails.WaitForAsync(guest);

        var sent = await Telemetry.WaitForSpanAsync(
            span => Equals(span.GetTagItem(RendivoTelemetry.Attributes.OutboxMessageId), messageId)
                && Equals(span.GetTagItem(RendivoTelemetry.Attributes.OutboxOutcome), "sent"),
            "the email sent in the background");
        sent.ShouldSatisfyAllConditions(
            span => span.TraceId.ShouldNotBe(traceId),
            span => span.ParentSpanId.ShouldBe(default),
            span => span.Links.ShouldContain(link => link.Context.TraceId == traceId),
            span => ((int)span.GetTagItem(RendivoTelemetry.Attributes.OutboxAttempt)!).ShouldBeGreaterThan(1));
        Telemetry.Spans(sent.TraceId).ShouldContain(span => span.Kind == ActivityKind.Client && span.ParentSpanId == sent.SpanId, "Its database commands");
    }

    [Fact]
    [Trait("Rule", "OBS-002")]
    public async Task A_domain_event_is_handled_in_its_business_and_in_the_trace_of_its_change()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);

        await setup.BookOkAsync(traced, At(9, 0));

        // The booking's event, recorded in its history (HIS-002), is handled by the request that saved it.
        await Telemetry.WaitForRequestSpanAsync(traceId, "POST", "/appointments");
        var handled = Telemetry.Spans(traceId).Where(span => span.DisplayName == "outbox DomainEvent.AppointmentBooked").ShouldHaveSingleItem();
        handled.GetTagItem(RendivoTelemetry.Attributes.TenantId).ShouldBe(setup.Owner.Tenant!.TenantId);
        handled.GetTagItem(RendivoTelemetry.Attributes.OutboxOutcome).ShouldBe("sent");
    }

    [Fact]
    [Trait("Rule", "OBS-003")]
    public async Task Use_cases_outbox_messages_and_booking_locks_are_measured()
    {
        sqlServer.SkipIfUnavailable();
        var meterFactory = sqlServer.Api.Services.GetRequiredService<IMeterFactory>();
        using var useCases = new MetricCollector<double>(meterFactory, RendivoTelemetry.Name, RendivoMetrics.UseCaseDuration);
        using var outbox = new MetricCollector<long>(meterFactory, RendivoTelemetry.Name, RendivoMetrics.OutboxMessages);
        using var lag = new MetricCollector<double>(meterFactory, RendivoTelemetry.Name, RendivoMetrics.OutboxLag);
        using var locks = new MetricCollector<double>(meterFactory, RendivoTelemetry.Name, RendivoMetrics.LockWait);
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);

        (await setup.BookAsGuestAsync(client, At(9, 0))).StatusCode.ShouldBe(HttpStatusCode.Created);
        var taken = await setup.BookAsGuestAsync(client, At(9, 0));
        (await taken.ProblemCodeAsync()).ShouldBe("Booking.SlotUnavailable");

        useCases.GetMeasurementSnapshot().ShouldSatisfyAllConditions(
            measurements => measurements.ShouldContain(m =>
                Tag(m, RendivoTelemetry.Attributes.UseCase) == "BookAsGuest"
                && Tag(m, RendivoTelemetry.Attributes.UseCaseKind) == "command"
                && !m.Tags.ContainsKey(RendivoTelemetry.Attributes.ErrorType)
                && m.Value > 0),
            measurements => measurements.ShouldContain(m =>
                Tag(m, RendivoTelemetry.Attributes.UseCase) == "BookAsGuest"
                && Tag(m, RendivoTelemetry.Attributes.ErrorType) == "Booking.SlotUnavailable"));
        outbox.GetMeasurementSnapshot().ShouldContain(m =>
            Tag(m, RendivoTelemetry.Attributes.OutboxMessageType) == "Notification.VerificationCode"
            && Tag(m, RendivoTelemetry.Attributes.OutboxOutcome) == "sent"
            && m.Value == 1);
        lag.GetMeasurementSnapshot().ShouldContain(m =>
            Tag(m, RendivoTelemetry.Attributes.OutboxMessageType) == "Notification.VerificationCode" && m.Value >= 0);
        locks.GetMeasurementSnapshot().ShouldSatisfyAllConditions(
            measurements => measurements.ShouldContain(m =>
                Tag(m, RendivoTelemetry.Attributes.LockKind) == "guest-day" && Tag(m, RendivoTelemetry.Attributes.LockOutcome) == "acquired"),
            measurements => measurements.ShouldContain(m =>
                Tag(m, RendivoTelemetry.Attributes.LockKind) == "staff-day" && Tag(m, RendivoTelemetry.Attributes.LockOutcome) == "acquired"));
    }

    [Fact]
    [Trait("Rule", "OBS-004")]
    public async Task Telemetry_carries_no_personal_data_or_secrets()
    {
        sqlServer.SkipIfUnavailable();
        using var client = sqlServer.Api.CreateClient();
        var setup = await CreateAsync(client);
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);
        var guest = TestApi.UniqueEmail("guest");
        var customer = TestApi.UniqueEmail("customer");

        // A guest books, confirms with the emailed code, and opens the manage link; a customer registers; someone
        // signs in with a wrong password.
        var pending = await setup.BookAsGuestOkAsync(traced, At(9, 0), guest);
        var code = sqlServer.Api.Emails.LastCodeTo(guest);
        var verified = await (await setup.VerifyAsync(traced, pending.Id, code)).ReadAsync<VerifiedAppointmentResponse>();
        var manageToken = verified.ManageToken.ShouldNotBeNull();
        var managePath = $"/t/{setup.Slug}/appointments/{pending.Id}";
        (await traced.GetAsync(new Uri($"{managePath}?token={Uri.EscapeDataString(manageToken)}", UriKind.Relative), CancellationToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await traced.RegisterCustomerOkAsync(setup.Slug, customer);
        var wrongPassword = "not the password " + Guid.NewGuid().ToString("N")[..8];
        (await traced.SendAsync(HttpMethod.Post, "/auth/sign-in", new { email = customer, password = wrongPassword }))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var manage = await Telemetry.WaitForRequestSpanAsync(traceId, "GET", managePath);
        await Telemetry.WaitForRequestSpanAsync(traceId, "POST", "/auth/sign-in");
        manage.GetTagItem("url.query").ShouldNotBeNull().ToString()!.ShouldNotContain(manageToken);

        var spans = Telemetry.Spans(traceId);
        var logs = Telemetry.Logs(traceId);
        spans.Count.ShouldBeGreaterThan(20);
        logs.ShouldNotBeEmpty();
        var exported = spans
            .SelectMany(span => new[] { span.DisplayName }
                .Concat(span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
                .Concat(span.Events.SelectMany(e => e.Tags.Select(tag => $"{e.Name} {tag.Key}={tag.Value}"))))
            .Concat(logs.SelectMany(log => log.Attributes.Append(log.Message).Append(log.Exception ?? string.Empty)))
            .ToList();
        string[] secrets =
        [
            guest, customer, code, manageToken, Uri.EscapeDataString(manageToken), wrongPassword,
            TestApi.Password, "Maria Santos", "Paolo Reyes", "555 0199", "555 0123",
        ];
        foreach (var secret in secrets)
        {
            exported.ShouldNotContain(value => value.Contains(secret, StringComparison.OrdinalIgnoreCase), $"Telemetry contains {secret}.");
        }
    }

    [Fact]
    [Trait("Rule", "OBS-005")]
    public async Task An_error_response_names_the_trace_of_its_request()
    {
        sqlServer.SkipIfUnavailable();
        var traceId = ActivityTraceId.CreateRandom();
        using var traced = CapturedTelemetry.CreateTracedClient(sqlServer.Api, traceId);

        var response = await traced.GetAsync(new Uri($"/t/{TestApi.UniqueSlug("missing")}", UriKind.Relative), CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("Tenant.NotFound");
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken));
        problem.RootElement.GetProperty("traceId").GetString().ShouldNotBeNull().ShouldContain(traceId.ToHexString());
    }

    private static string? Tag<T>(CollectedMeasurement<T> measurement, string key)
        where T : struct =>
        measurement.Tags.TryGetValue(key, out var value) ? value?.ToString() : null;

    /// <summary>Whether <paramref name="span"/> is <paramref name="ancestor"/> or below it.</summary>
    private static bool IsWithin(Activity span, Activity ancestor, IReadOnlyList<Activity> trace)
    {
        for (Activity? current = span; current is not null; current = trace.FirstOrDefault(s => s.SpanId == current.ParentSpanId))
        {
            if (current.SpanId == ancestor.SpanId)
            {
                return true;
            }
        }

        return false;
    }
}
