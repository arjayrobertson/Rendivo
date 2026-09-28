<p align="center">
  <img src="assets/brand/wwwroot/img/brand/rendivo-lockup.svg" alt="Rendivo — booked for you." width="360">
</p>

# Rendivo

**Rendivo — booked for you.** A multi-tenant booking platform for small service businesses such as clinics,
dental offices, and salons.

> **Status:** Phase 0 (foundation). The solution builds, tests, and runs; booking features arrive in Phase 1.
> See the [plan](docs/planning/rendivo-planning-thread.md) and the [specification](docs/specification.md).

## Tech stack

- .NET 10, ASP.NET Core Minimal APIs, Clean Architecture
- SQL Server, EF Core (from Phase 1)
- Serilog, RFC 7807 Problem Details, health checks, OpenAPI with Scalar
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

Integration tests start SQL Server with Testcontainers. Without Docker they are skipped locally; in CI they must pass.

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
