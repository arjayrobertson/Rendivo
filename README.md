<p align="center">
  <img src="assets/brand/wwwroot/img/brand/rendivo-lockup.svg" alt="Rendivo — booked for you." width="360">
</p>

# Rendivo

**Rendivo — booked for you.** A multi-tenant booking platform for small service businesses such as clinics,
dental offices, and salons.

> **Status:** Phases 1 and 2 are built. Phase 1, the core booking MVP: tenancy and identity, services and schedules,
> availability, booking by owners and staff, and self-booking by customers and guests. Phase 2, reliability and
> events: an outbox, domain events, appointment history, reminders, account linking, and OpenTelemetry. Phase 3,
> product polish, has added rate limits, availability caching, an owner dashboard, deposits, and deployment to Azure,
> ready for an Azure account. See the [plan](docs/planning/rendivo-planning-thread.md) and the
> [specification](docs/specification.md).

## What works today

- **Register a business** and become its owner; one account can own or join several businesses.
- **Sign in** for a token that acts in one business, and **switch** to another you belong to.
- **Public pages** at `/t/{slug}`, which return `Tenant.NotFound` or `Tenant.Suspended` when they should.
- **Business settings** for owners: time zone, lead time, booking window, cancellation deadline, guest limit, and
  slot interval.
- **Suspend and reactivate businesses**, for Rendivo operators.
- **Services** with a duration, buffer time, and price, and **staff members** with the services they offer.
- **Weekly working hours** with breaks, and **time off** that staff manage for themselves.
- **Staff invitations**: a one-time code lets a staff member create or link their account.
- **Available slots** for a service with a staff member on a date, correct across daylight saving changes, and
  public lists of a business's services and staff for its booking pages.
- **Booking** for walk-in and phone customers, **rescheduling**, **cancelling** (late ones flagged), and marking
  appointments **completed** or **no-show**. Staff see their own appointments.
- **Guest booking** with email verification: the booking holds its time for 15 minutes while the guest enters a
  six-digit code from a branded email. Guests may hold one booking a day per business by default, then are asked to
  create an account.
- **Customer accounts** at a business: customers book for themselves, confirmed straight away once their email is verified,
  and see, cancel, and reschedule their bookings.
- **Manage links**: the confirmation email links to the booking, so guests can cancel or reschedule without an account.
- **Availability caching**: what slots are worked out from is cached for a minute, so a busy booking page costs the
  database little, and every change it depends on clears it once committed.
- **Rate limits** per IP address on every endpoint that doesn't need sign-in, and tighter ones on signing in and
  creating accounts, with `Retry-After` on a refusal.
- **Code limits**: codes are hashed, used once, expire in 10 minutes, and stop after 5 wrong tries; at most 3 are sent
  to an email address and 10 requested from an IP address every 15 minutes.
- **Appointment history**: every change to an appointment, with when and who made it, for owners and the appointment's
  staff member. It's built from domain events delivered through the outbox, and recorded once even if an event
  arrives twice.
- **Reminders** a day before each confirmed appointment, sent once even if it's moved or the reminder is retried, and
  never for a cancelled one. Pending bookings that aren't confirmed in time become `Expired`.
- **Deposits**: a service can take a deposit, paid through a checkout before the booking is confirmed; refunded when
  cancelled on time, kept when late or a no-show. Payments go through a fake provider for now, with signed, de-duplicated
  notifications, so a real one plugs in behind the same interface.
- **Dashboard** for owners: appointments per day, the no-show rate, completed revenue, and the busiest staff, for any
  period of up to a year.
- **Customer records** for owners, with each customer's completed appointments and no-shows. Guest bookings join a
  customer's account when they register: at that business by default, or at every business by configuration.
- **Reliable email**: emails are saved in an outbox with the change they report, sent straight away, and retried in
  the background when the mail server fails, until they're sent or no longer useful. Waiting emails are encrypted.
- **Observability** with OpenTelemetry: each request is one trace through its commands, SQL, and emails, and an email
  retried later links back to the request that saved it. Metrics cover commands by outcome, outbox lag, and booking
  lock waits; logs carry their trace; error responses carry a `traceId`. Telemetry holds no personal data, and a test
  checks a guest's whole journey for it.

### Concurrency, tested

- Of 20 simultaneous bookings for one slot, exactly one succeeds; the rest get `Booking.SlotUnavailable`.
- Bookings lock the staff member's local day with SQL Server's `sp_getapplock` inside the booking transaction, and
  every day an appointment touches, so buffers that run past midnight can't slip through.
- Locks are taken in a fixed order, so reschedules moving appointments in opposite directions never deadlock.
- A guest's day has its own lock, taken before the staff locks: six simultaneous bookings by one guest with six
  different staff members stay within the guest limit.
- Code attempts are taken one at a time and every wrong one is saved, so 20 simultaneous guesses check only five.
- Changes carry a `rowversion`: a change based on an outdated copy fails instead of overwriting another.
- Outbox senders take due emails with `READPAST` and a lease: with four senders at once, each of 30 emails is sent once.
- A stress run of 300 simultaneous bookings and 40 opposing reschedules found no double booking, deadlock, or error.

### Tenant isolation

Tenant isolation is enforced in layers: tokens name one tenant, EF Core query filters limit every query on
tenant-owned data, saving refuses another tenant's records, foreign keys that include `TenantId` make SQL Server
refuse cross-tenant references, and tests cover each layer.

## Tech stack

- .NET 10, ASP.NET Core Minimal APIs, Clean Architecture with a custom command/query dispatcher
- SQL Server, EF Core 10 (migrations, named query filters for tenant isolation)
- JWT bearer authentication, FluentValidation
- OpenTelemetry (traces, metrics, logs over OTLP), Serilog, RFC 7807 Problem Details with a stable error `code`,
  health checks, OpenAPI with Scalar
- xUnit v3, Shouldly, Testcontainers, NetArchTest
- Docker Compose (SQL Server, Mailpit, Aspire dashboard), GitHub Actions, Azure Container Apps and Azure SQL (Bicep)

## Deployment

The API deploys to Azure Container Apps with the Azure SQL Database free offer, from GitHub Actions after CI passes on
`main`: the infrastructure is in Bicep, GitHub signs in to Azure with OpenID Connect, and migrations run as a deployment
step. See [docs/deployment.md](docs/deployment.md).

## Run locally

### With Docker (everything)

```bash
docker compose up --build
```

| What | URL |
|---|---|
| API reference (Scalar) | http://localhost:8080/scalar |
| Readiness | http://localhost:8080/health/ready |
| Mailpit (test inbox) | http://localhost:8025 |
| Aspire dashboard (traces, metrics, logs) | http://localhost:18888 |

The SQL Server `sa` password defaults to a development value; set `MSSQL_SA_PASSWORD` to override it.

### With the .NET SDK

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Start the dependencies, then the API:

```bash
docker compose up -d sqlserver mailpit aspire-dashboard
dotnet run --project src/Rendivo.Api
```

The API reference opens at http://localhost:5005/scalar, and the API sends its telemetry to the dashboard.

### Tests

```bash
dotnet test --solution Rendivo.slnx
```

Integration tests start SQL Server with Testcontainers. Without Docker they are skipped locally, or run against
another SQL Server such as LocalDB when `RENDIVO_TEST_SQL_SERVER` is set; in CI they must pass.

See [CONTRIBUTING.md](CONTRIBUTING.md) for the full guide to running, checking, and testing before you commit.

## Project structure

```
src/
  Rendivo.Domain           entities and business rules (no dependencies)
  Rendivo.Application      use cases, validation, interfaces
  Rendivo.Infrastructure   SQL Server, email, background jobs
  Rendivo.Api              endpoints, auth, OpenAPI
tests/
  Rendivo.Domain.UnitTests
  Rendivo.Application.UnitTests
  Rendivo.Api.IntegrationTests
  Rendivo.ArchitectureTests  enforces the layer dependency rules
docs/
  specification.md         rules, permissions, settings, and error codes
  planning/                decisions and phases
assets/brand/              logos, colors, and UI brand kit
```

## License

[MIT](LICENSE)
