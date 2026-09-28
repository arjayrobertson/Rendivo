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
| Integration tests that need SQL Server | ⏭️ Skipped | Only in CI, or locally with Docker |
| API running, without a database | ✅ | [Step 3](#step-3-run-the-api-without-a-database) |
| API running against a real SQL Server | ✅ with LocalDB | [Step 4](#step-4-run-the-api-against-sql-server-localdb) |
| Docker image and `docker compose` stack | ❌ | Only in CI |
| Email (Mailpit) | ❌ | Needs Docker; no feature sends email yet |

**Automated tests that need SQL Server always use a Docker container** (Testcontainers). They don't use
LocalDB. Without Docker they are *skipped*, so a passing local run doesn't prove the database-backed behavior.
CI runs them with Docker on every pull request.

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

**Expected summary** (as of Phase 0):

```
Test run summary: Passed!
  ...Rendivo.Domain.UnitTests.dll ...          passed
  ...Rendivo.Application.UnitTests.dll ...     passed
  ...Rendivo.ArchitectureTests.dll ...         passed
  ...Rendivo.Api.IntegrationTests.dll ...      passed

  total: 11
  failed: 0
  succeeded: 9
  skipped: 2
```

The two skipped tests are expected without Docker. The output names each one and gives the reason:

```
skipped Rendivo.Api.IntegrationTests.Health.ReadinessWithDatabaseTests.Ready_returns_healthy_when_the_database_is_reachable
  SQL Server container could not start (is Docker running?): Docker is either not running or misconfigured. ...
skipped Rendivo.Api.IntegrationTests.Health.DevelopmentDatabaseCreationTests.Development_startup_creates_a_missing_database_so_ready_becomes_healthy
  SQL Server container could not start (is Docker running?): ...
```

`failed` must be `0`. Any count of *skipped* tests above what's listed here needs a look: every test that skips
should be one that needs SQL Server.

To list every test with its result:

```powershell
dotnet test --solution Rendivo.slnx --output detailed
```

What the tests that run without Docker cover today:

| Project | Tests |
|---|---|
| `Rendivo.ArchitectureTests` | Domain references no other layer; Application doesn't depend on Infrastructure or Api; Infrastructure doesn't depend on Api |
| `Rendivo.Api.IntegrationTests` | `/health/live` returns 200 without a database; `/health/ready` returns 503 when SQL Server is unreachable; unknown routes return Problem Details; the OpenAPI document, Scalar page, and favicon are served |
| `Rendivo.Domain.UnitTests`, `Rendivo.Application.UnitTests` | No tests yet |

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

Without SQL Server, the console also shows errors from `/health/ready`, and a warning every 10 seconds or so:
`Cannot reach SQL Server to create database Rendivo (attempt N of 12)`. After 12 attempts the API gives up and
keeps running. Both are expected here. Stop the API with `Ctrl+C`.

## Step 4: Run the API against SQL Server LocalDB

This checks the readiness endpoint against a real database, which the skipped test would otherwise cover.

**4.1 Start LocalDB:**

```powershell
sqllocaldb start MSSQLLocalDB
```

It prints `LocalDB instance "MSSQLLocalDB" started.` You don't need to create the database: in Development, the API
creates it at startup if it's missing (until EF Core migrations take over in milestone 1A).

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

**Expected:** `200`, body `Healthy`. On the first run, the API console shows `Created database Rendivo` shortly after
startup, and readiness can return `503` for a few seconds while the database is being created.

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
- starts the `docker compose` stack and checks `/health/ready`

A change that touches the database, the Dockerfile, or `docker-compose.yml` is verified only once CI passes.

---

## Before you commit (without Docker)

- [ ] Step 1: build and format pass.
- [ ] Step 2: `failed: 0`, and every skipped test is one that needs SQL Server.
- [ ] Step 3: the endpoints you changed respond as expected.
- [ ] Step 4, if your change touches the database or health checks: readiness is healthy against LocalDB.
- [ ] Rest of the checklist in [CONTRIBUTING.md § 6](../CONTRIBUTING.md#6-before-you-commit): specification, Decision Log, no secrets, git identity, staged files.
- [ ] After pushing: CI passes on the pull request.

## Troubleshooting

| Problem | Cause and fix |
|---|---|
| The SQL Server test **fails** instead of being skipped | The `CI` environment variable is set in your terminal, which tells the tests they're in CI, where skipping isn't allowed. Remove it: `Remove-Item Env:CI`. |
| `Connection string 'Rendivo' is not configured` | The API isn't running as Development. Start it with `dotnet run --project src/Rendivo.Api`, which uses the launch profile. |
| `/health/ready` is `503` in Step 4 | LocalDB isn't started (`sqllocaldb info MSSQLLocalDB` shows the state), or the variable was set in a different terminal (`$env:ConnectionStrings__Rendivo` prints it). Right after the first start, wait a few seconds while the database is created. |
| `Cannot open database "Rendivo" requested by the login` in the console | The API isn't running as Development, so it doesn't create the database. Start it with `dotnet run --project src/Rendivo.Api`. |
| `sqllocaldb` or `sqlcmd` isn't recognized | LocalDB isn't installed. See [Prerequisites](#2-prerequisites), or skip Step 4 and rely on CI. |
| `NU1507` or restore reaches a source other than nuget.org | `nuget.config` was changed. It must clear inherited sources and list nuget.org only. |
| `Testing with VSTest target is no longer supported` | Run `dotnet test --solution …` or `--project …` from the repository root, so `global.json` selects Microsoft Testing Platform. |
| Port 5005 is already in use | Another copy of the API is still running. Stop it, or change `applicationUrl` in `src/Rendivo.Api/Properties/launchSettings.json`. |
