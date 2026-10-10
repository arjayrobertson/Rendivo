# Testing without Docker

How to build, run, and test Rendivo on a machine without Docker, what that covers, and what only CI can verify.
Commands are for Windows PowerShell unless marked *bash*. Run them from the repository root.

For the general guide, including running with Docker, see [CONTRIBUTING.md](../CONTRIBUTING.md).

---

## 1. What you can and can't verify

| Check | Without Docker | How |
|---|---|---|
| Release build, warnings as errors | ✅ | [Step 1](#step-1-build) |
| Code style | ✅ | [Step 1](#step-1-build) |
| Architecture tests | ✅ | [Step 2](#step-2-run-the-automated-tests) |
| Unit tests | ✅ | [Step 2](#step-2-run-the-automated-tests) |
| Integration tests that don't need a database | ✅ | [Step 2](#step-2-run-the-automated-tests) |
| Integration tests that need SQL Server | ✅ with LocalDB, otherwise ⏭️ skipped | [Step 2](#step-2-run-the-automated-tests) |
| API running, without a database | ✅ | [Step 3](#step-3-run-the-api-without-a-database) |
| API running against a real SQL Server | ✅ with LocalDB | [Step 4](#step-4-run-the-api-against-sql-server-localdb) |
| Docker image and `docker compose` stack | ❌ | Only in CI |
| Email (Mailpit) | ❌ | Needs Docker; in Development the API console logs each email's text while it retries |
| Telemetry (Aspire dashboard) | ❌ | Needs Docker; the API runs normally and drops its telemetry. The tests check it in memory |

**Automated tests that need SQL Server start a Docker container by default** (Testcontainers). Without Docker they
are *skipped*, so a plain local run doesn't prove the database-backed behavior. Setting `RENDIVO_TEST_SQL_SERVER`
runs them against LocalDB instead ([Step 2](#step-2-run-the-automated-tests)). CI always runs them with Docker,
against SQL Server 2022.

## 2. Prerequisites

| Tool | Required | Check |
|---|---|---|
| .NET 10 SDK | Yes | `dotnet --version` shows `10.0.x` |
| SQL Server Express LocalDB | Only for [Step 4](#step-4-run-the-api-against-sql-server-localdb) | `sqllocaldb info` lists `MSSQLLocalDB` |
| `sqlcmd` | Only for Step 4 | `sqlcmd -?` |

LocalDB and `sqlcmd` come with Visual Studio (the *Data storage and processing* workload) or the
[SQL Server Express installer](https://www.microsoft.com/sql-server/sql-server-downloads) (choose *LocalDB*).
LocalDB runs as your Windows user and is Windows only.

Use LocalDB, or a SQL Server instance set aside for Rendivo. Don't point Rendivo at a server that holds other
databases you care about. Later phases will create and migrate tables in the database you configure.

---

## Step 1: Build

```powershell
dotnet build Rendivo.slnx --configuration Release
dotnet format Rendivo.slnx --verify-no-changes
```

**Expected:** `Build succeeded.` with no warnings (warnings fail the build). `dotnet format` prints nothing and
exits with code 0. Check with `$LASTEXITCODE`, which should be `0`.

If `dotnet format` fails, run it without `--verify-no-changes` to fix the formatting, then review the diff.

## Step 2: Run the automated tests

```powershell
dotnet test --solution Rendivo.slnx
```

**Expected summary** (as of milestone 1E):

```
Test run summary: Passed!
  ...Rendivo.Domain.UnitTests.dll ...          passed
  ...Rendivo.Application.UnitTests.dll ...     passed
  ...Rendivo.ArchitectureTests.dll ...         passed
  ...Rendivo.Api.IntegrationTests.dll ...      passed

  total: 365
  failed: 0
  succeeded: 229
  skipped: 136
```

The skipped tests are the ones that need SQL Server. The output names each one and gives the reason:

```
skipped Rendivo.Api.IntegrationTests.Tenants.RegisterTenantTests.A_slug_belongs_to_one_business_only
  SQL Server container could not start (is Docker running?): Docker is either not running or misconfigured. ...
```

`failed` must be `0`, and every skipped test must give that reason.

**Run the skipped tests against LocalDB.** Set `RENDIVO_TEST_SQL_SERVER` to a connection string for the LocalDB
server, with no database name, and run the tests again:

```powershell
$env:RENDIVO_TEST_SQL_SERVER = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
dotnet test --solution Rendivo.slnx
```

*bash* (Git Bash on Windows):

```bash
export RENDIVO_TEST_SQL_SERVER='Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
dotnet test --solution Rendivo.slnx
```

**Expected:** `total: 365`, `succeeded: 365`, `skipped: 0`. The tests create databases named `Rendivo_Tests_…` and drop
them when the run ends; your own `Rendivo` database isn't touched. Remove the variable (`Remove-Item Env:RENDIVO_TEST_SQL_SERVER`)
to go back to skipping them. LocalDB needs the prerequisites in [section 2](#2-prerequisites).

To list every test with its result:

```powershell
dotnet test --solution Rendivo.slnx --output detailed
```

What the tests that run without any SQL Server cover today:

| Project | Tests |
|---|---|
| `Rendivo.Domain.UnitTests` | Emails, slugs, time zones, booking policy limits, tenants, services, staff members, working hours, time off, invitations, availability (including daylight saving changes), appointments, pending bookings, verification codes, customers, and booking checks |
| `Rendivo.Application.UnitTests` | Sign-in, switching tenant, registering a business, resolving a slug, staff access (AUTH-005), invitation codes, validation, and the dispatcher, against in-memory fakes |
| `Rendivo.ArchitectureTests` | Layer dependencies; Application doesn't use EF Core; Domain uses only the base class library |
| `Rendivo.Api.IntegrationTests` | Health without a database; which tokens and roles are accepted; every endpoint declares its access; the EF Core model has its migration, tenant filters, and tenant-scoped foreign keys; Problem Details, OpenAPI, Scalar, and favicon |

The integration tests host the API in memory, so they don't need the app to be running and don't use any port.

## Step 3: Run the API without a database

```powershell
dotnet run --project src/Rendivo.Api
```

The API starts on **http://localhost:5005** and opens the Scalar API reference in your browser. The console
shows `Hosting environment: Development`.

In a second terminal:

```powershell
curl.exe -i http://localhost:5005/health/live
curl.exe -i http://localhost:5005/health/ready
curl.exe -i http://localhost:5005/openapi/v1.json
curl.exe -i http://localhost:5005/does-not-exist
```

(Use `curl.exe`, not `curl`: in Windows PowerShell, `curl` is an alias for `Invoke-WebRequest`.)

| Request | Expected |
|---|---|
| `/health/live` | `200`, body `Healthy` |
| `/health/ready` | `503`, body `Unhealthy`, after up to 5 seconds (no SQL Server) |
| `/openapi/v1.json` | `200`, JSON containing `"Rendivo API"` |
| `/does-not-exist` | `404`, `Content-Type: application/problem+json`, body with `"instance":"GET /does-not-exist"` and a `traceId` |

Also open http://localhost:5005/scalar and check that the page loads with the Rendivo favicon in the browser tab.

Without SQL Server, the console also shows errors from `/health/ready`, and a warning every 5 to 10 seconds:
`Cannot reach SQL Server to apply migrations (attempt N of 12)`. After 12 attempts the API logs
`Could not apply migrations; the API runs, but isn't ready` and keeps running. All of this is expected here, and so is
a `500` from any endpoint that needs the database, such as `POST /tenants`. Stop the API with `Ctrl+C`.

## Step 4: Run the API against SQL Server LocalDB

This runs the API against a real database, so you can try the endpoints by hand
([CONTRIBUTING.md § 4](../CONTRIBUTING.md#try-the-endpoints)) and check readiness.

**4.1 Start LocalDB:**

```powershell
sqllocaldb start MSSQLLocalDB
```

It prints `LocalDB instance "MSSQLLocalDB" started.` You don't need to create the database: in Development, the API
applies the EF Core migrations at startup, creating the database if it's missing.

**4.2 Point the API at LocalDB and start it.** The connection string is passed as an environment variable,
which overrides the Docker one in `appsettings.Development.json` without changing any file:

```powershell
$env:ConnectionStrings__Rendivo = 'Server=(localdb)\MSSQLLocalDB;Database=Rendivo;Integrated Security=True;TrustServerCertificate=True'
dotnet run --project src/Rendivo.Api
```

*bash* (Git Bash on Windows):

```bash
export ConnectionStrings__Rendivo='Server=(localdb)\MSSQLLocalDB;Database=Rendivo;Integrated Security=True;TrustServerCertificate=True'
dotnet run --project src/Rendivo.Api
```

The variable only applies to the terminal you set it in, so start the API from that terminal.

**4.3 Check readiness** from a second terminal:

```powershell
curl.exe -i http://localhost:5005/health/ready
```

**Expected:** `200`, body `Healthy`. When there are new migrations, the API console shows
`Applied 1 migration(s) to database Rendivo: 20261007015639_InitialCreate` shortly after startup, and readiness
returns `503` for a few seconds until then.

Repeat the other checks from [Step 3](#step-3-run-the-api-without-a-database). Their results are the same.

**4.4 Clean up** when you're done:

```powershell
Remove-Item Env:ConnectionStrings__Rendivo      # or close the terminal
sqllocaldb stop MSSQLLocalDB                   # optional
```

To delete the database as well:

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -Q "DROP DATABASE Rendivo;"
```

> LocalDB is SQL Server Express, and its version depends on how it was installed (often 2019). CI and
> `docker compose` use SQL Server 2022. A check that passes on LocalDB still needs CI to confirm it.

## Step 5: Let CI verify the rest

Push your branch and open a pull request to `main`. CI then does what this machine can't:

- runs every test, including those that need SQL Server, with `skipped: 0` expected for them
- builds the Docker image
- starts the `docker compose` stack, checks `/health/ready`, and books as a guest through it: the verification email
  must reach Mailpit, and the Aspire dashboard must be up

A change that touches the database, the Dockerfile, or `docker-compose.yml` is verified only once CI passes.

---

## Before you commit (without Docker)

- [ ] Step 1: build and format pass.
- [ ] Step 2: `failed: 0`, and every skipped test is one that needs SQL Server.
- [ ] Step 2 with `RENDIVO_TEST_SQL_SERVER`, if your change touches the database, endpoints, or authentication: `skipped: 0`, `failed: 0`.
- [ ] Step 3: the endpoints you changed respond as expected.
- [ ] Step 4, if your change touches the database or health checks: readiness is healthy against LocalDB.
- [ ] Rest of the checklist in [CONTRIBUTING.md § 6](../CONTRIBUTING.md#6-before-you-commit): specification, Decision Log, no secrets, git identity, staged files.
- [ ] After pushing: CI passes on the pull request.

## Troubleshooting

| Problem | Cause and fix |
|---|---|
| The SQL Server tests **fail** instead of being skipped | The `CI` environment variable is set in your terminal, which tells the tests they're in CI, where skipping isn't allowed. Remove it: `Remove-Item Env:CI`. |
| The SQL Server tests fail to connect with `RENDIVO_TEST_SQL_SERVER` set | LocalDB isn't installed or the value has a typo; `$env:RENDIVO_TEST_SQL_SERVER` prints it. It must name the server, not a database. Remove the variable to skip those tests instead. |
| `Connection string 'Rendivo' is not configured` | The API isn't running as Development. Start it with `dotnet run --project src/Rendivo.Api`, which uses the launch profile. |
| `/health/ready` is `503` in Step 4 | LocalDB isn't started (`sqllocaldb info MSSQLLocalDB` shows the state), or the variable was set in a different terminal (`$env:ConnectionStrings__Rendivo` prints it). Right after startup, wait a few seconds while migrations are applied. |
| `Cannot open database "Rendivo" requested by the login` in the console | The API isn't running as Development, so it doesn't apply migrations. Start it with `dotnet run --project src/Rendivo.Api`. |
| `sqllocaldb` or `sqlcmd` isn't recognized | LocalDB isn't installed. See [Prerequisites](#2-prerequisites), or skip Step 4 and rely on CI. |
| `NU1507` or restore reaches a source other than nuget.org | `nuget.config` was changed. It must clear inherited sources and list nuget.org only. |
| `Testing with VSTest target is no longer supported` | Run `dotnet test --solution …` or `--project …` from the repository root, so `global.json` selects Microsoft Testing Platform. |
| Port 5005 is already in use | Another copy of the API is still running. Stop it, or change `applicationUrl` in `src/Rendivo.Api/Properties/launchSettings.json`. |
