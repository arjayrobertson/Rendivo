# Contributing to Rendivo

How to run Rendivo, check it by hand, and run the tests before you commit.

- [1. Prerequisites](#1-prerequisites)
- [2. One-time setup](#2-one-time-setup)
- [3. Run the app](#3-run-the-app)
- [4. Check it by hand](#4-check-it-by-hand)
- [5. Run the tests](#5-run-the-tests)
- [6. Before you commit](#6-before-you-commit)
- [7. Troubleshooting](#7-troubleshooting)

---

## 1. Prerequisites

| Tool | Needed for | Check |
|---|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Building, running, testing | `dotnet --version` shows `10.0.x` |
| [Docker Desktop](https://www.docker.com/products/docker-desktop/) | SQL Server, Mailpit, integration tests against a real database | `docker version` shows a *Server* section |
| Git | Committing | `git --version` |

You can build, run, and test without Docker, but SQL Server isn't available: `/health/ready` reports unhealthy and the
tests that need a database are skipped. CI always runs them, so run them locally whenever you can.
No Docker? Follow [Testing without Docker](docs/testing-without-docker.md), which also shows how to run the API
against SQL Server LocalDB.

> On Windows PowerShell, `curl` is an alias for `Invoke-WebRequest`. Use `curl.exe` for the commands below.

## 2. One-time setup

```bash
git clone https://github.com/arjayrobertson/Rendivo.git
cd Rendivo

# Commit with the identity you want on the public history, set for this repository only.
git config user.name  "<your name>"
git config user.email "<your email>"

# Packages come from nuget.org only (see nuget.config). This should list exactly one source.
dotnet nuget list source --configfile nuget.config
```

Do not add package sources to `nuget.config`. It clears any feeds configured on your machine so the build
only depends on public packages.

## 3. Run the app

Pick one of the three ways. Run every command in this guide from the **repository root** (the folder with
`Rendivo.slnx`), not from `src/`. The paths are relative to it: from `src/`, `dotnet run --project src/Rendivo.Api`
fails with *The provided file path does not exist*.

### A. The API from the SDK, dependencies in Docker (day-to-day development)

```bash
docker compose up -d sqlserver mailpit
dotnet run --project src/Rendivo.Api
```

The API listens on **http://localhost:5005** and opens the API reference in your browser. Stop it with `Ctrl+C`,
and stop the containers with `docker compose stop`.

### B. Everything in Docker (the same way CI runs it)

```bash
docker compose up --build
```

The API listens on **http://localhost:8080**. Stop with `Ctrl+C`, then `docker compose down`
(add `--volumes` to delete the database too).

### C. Without Docker

```bash
dotnet run --project src/Rendivo.Api
```

The API starts on **http://localhost:5005**, but `/health/ready` returns `503` because there is no SQL Server.
To run it against a real database without Docker, see [Testing without Docker, Step 4](docs/testing-without-docker.md#step-4-run-the-api-against-sql-server-localdb).

### Useful URLs

| What | Option A / C | Option B |
|---|---|---|
| API reference (Scalar) | http://localhost:5005/scalar | http://localhost:8080/scalar |
| OpenAPI document | http://localhost:5005/openapi/v1.json | http://localhost:8080/openapi/v1.json |
| Liveness | http://localhost:5005/health/live | http://localhost:8080/health/live |
| Readiness (checks SQL Server) | http://localhost:5005/health/ready | http://localhost:8080/health/ready |
| Mailpit inbox | http://localhost:8025 | http://localhost:8025 |

SQL Server is on `localhost,1433`, user `sa`, password `Rendivo_Dev_Passw0rd!` unless you set `MSSQL_SA_PASSWORD`.
This password is for local development only.

## 4. Check it by hand

With the API running (use port `8080` for option B):

```bash
curl -i http://localhost:5005/health/live            # 200 Healthy
curl -i http://localhost:5005/health/ready           # 200 Healthy (503 Unhealthy without SQL Server, after up to 5 s)
curl -i http://localhost:5005/openapi/v1.json        # 200, JSON containing "Rendivo API"
curl -i http://localhost:5005/does-not-exist         # 404, Content-Type: application/problem+json
```

Then open the Scalar page and check that it loads with the Rendivo favicon. For features that send email,
check that the message arrives in Mailpit.

The console shows one Serilog line per request, for example `HTTP GET /health/live responded 200 in 0.6 ms`.
Anything logged as `ERR` or `FTL` needs a look.

## 5. Run the tests

```bash
dotnet test --solution Rendivo.slnx
```

Expected result: **Passed!** The summary ends with `failed: 0`.

| Project | What it covers | Needs Docker |
|---|---|---|
| `Rendivo.Domain.UnitTests` | Domain rules | No |
| `Rendivo.Application.UnitTests` | Use cases and validation | No |
| `Rendivo.ArchitectureTests` | Layer dependency rules | No |
| `Rendivo.Api.IntegrationTests` | HTTP endpoints, in-memory API host | Some tests (SQL Server via Testcontainers) |

Without Docker, the tests that need SQL Server are reported as **skipped**, not failed. In CI they never skip, so a
change that touches the database is only verified once Docker is available locally or CI has run.
The full no-Docker routine is in [docs/testing-without-docker.md](docs/testing-without-docker.md).

Running a subset:

```bash
# One project
dotnet test --project tests/Rendivo.ArchitectureTests

# One test class
dotnet test --project tests/Rendivo.Api.IntegrationTests --filter-class "*HealthEndpointTests"

# Every test for one rule in docs/specification.md
dotnet test --solution Rendivo.slnx --filter-trait "Rule=BKG-004"
```

Tests that verify a rule carry its ID, so `--filter-trait` finds them:

```csharp
[Fact]
[Trait("Rule", "BKG-004")]
public void Staff_member_must_offer_the_service() { ... }
```

## 6. Before you commit

Run these from the repository root. All of them must pass.

```bash
dotnet build Rendivo.slnx --configuration Release    # warnings are errors
dotnet format Rendivo.slnx --verify-no-changes       # code style (run without --verify-no-changes to fix)
dotnet test --solution Rendivo.slnx                  # failed: 0
```

If Docker is available, also run the stack the way CI does:

```bash
docker compose up --build --detach --wait
curl -f http://localhost:8080/health/ready           # must print Healthy
docker compose down
```

Then go through the checklist:

- [ ] Build, format, and tests pass as above.
- [ ] I ran the app and checked the endpoints I changed (section 4).
- [ ] **Specification updated** if behavior changed ([docs/specification.md § 1.3](docs/specification.md#13-how-to-update-this-document)):
  rule added or edited with its status, *Implemented* only when a test carries the rule's trait, error codes in § 8,
  settings in § 4, a change log line in § 12, and *Last updated* / *Implemented through* at the top.
- [ ] **Decision Log updated** in [the planning thread](docs/planning/rendivo-planning-thread.md) if a decision was made or changed.
- [ ] No secrets, personal data, or machine-specific paths in the change. Development-only values stay in
  `appsettings.Development.json` or `docker-compose.yml`.
- [ ] No new package sources, and new packages are added to `Directory.Packages.props`, not to a project file.
- [ ] `git config user.email` shows the identity you want in the public history.
- [ ] Only intended files are staged: `git status`, and no `bin/`, `obj/`, or `TestResults/`.

Once pushed, open a pull request to `main`. CI builds, runs every test with SQL Server, and starts the Docker Compose stack.

## 7. Troubleshooting

| Problem | Fix |
|---|---|
| `The provided file path does not exist: src/Rendivo.Api` | You're not in the repository root. `cd` to the folder with `Rendivo.slnx`, or from `src/` use `--project Rendivo.Api`. |
| `Connection string 'Rendivo' is not configured` on startup | Run with the Development environment. `dotnet run --project src/Rendivo.Api` does this through its launch profile. |
| `NU1507: There are N package sources defined` | Something removed `<clear />` or added a source in `nuget.config`. Restore it to nuget.org only. |
| Restore hangs or tries to reach a feed that isn't nuget.org | Same as above: check `dotnet nuget list source --configfile nuget.config`. |
| `/health/ready` returns 503 | SQL Server isn't running or isn't reachable: `docker compose ps`, then `docker compose logs sqlserver`. |
| Integration tests are skipped | Docker isn't running. Start Docker Desktop and run the tests again. |
| `Testing with VSTest target is no longer supported` | Use `dotnet test --solution …` or `--project …` from the repository root, where `global.json` selects Microsoft Testing Platform. |
| Port 5005, 8080, 1433, or 8025 already in use | Stop the other process, or change the port in `launchSettings.json` or `docker-compose.yml`. |
