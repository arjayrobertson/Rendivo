<p align="center">
  <img src="assets/brand/wwwroot/img/brand/rendivo-lockup.svg" alt="Rendivo — booked for you." width="360">
</p>

# Rendivo

**Rendivo — booked for you.** A multi-tenant booking platform for small service businesses such as clinics,
dental offices, and salons.

> **Status:** Phase 1 in progress. Milestones 1A (tenancy and identity), 1B (services, staff, and schedules), and
> 1C (availability) are built; booking follows in milestones 1D and 1E. See the
> [plan](docs/planning/rendivo-planning-thread.md) and the [specification](docs/specification.md).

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

Tenant isolation is enforced in layers: tokens name one tenant, EF Core query filters limit every query on
tenant-owned data, saving refuses another tenant's records, foreign keys that include `TenantId` make SQL Server
refuse cross-tenant references, and tests cover each layer.

## Tech stack

- .NET 10, ASP.NET Core Minimal APIs, Clean Architecture with a custom command/query dispatcher
- SQL Server, EF Core 10 (migrations, named query filters for tenant isolation)
- JWT bearer authentication, FluentValidation
- Serilog, RFC 7807 Problem Details with a stable error `code`, health checks, OpenAPI with Scalar
- xUnit v3, Shouldly, Testcontainers, NetArchTest
- Docker Compose (SQL Server, Mailpit), GitHub Actions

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

The SQL Server `sa` password defaults to a development value; set `MSSQL_SA_PASSWORD` to override it.

### With the .NET SDK

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Start the dependencies, then the API:

```bash
docker compose up -d sqlserver mailpit
dotnet run --project src/Rendivo.Api
```

The API reference opens at http://localhost:5005/scalar.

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
