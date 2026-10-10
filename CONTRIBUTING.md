# Contributing to Rendivo

How to run Rendivo, check it by hand, and run the tests before you commit.

- [1. Prerequisites](#1-prerequisites)
- [2. One-time setup](#2-one-time-setup)
- [3. Run the app](#3-run-the-app)
- [4. Check it by hand](#4-check-it-by-hand)
- [5. Run the tests](#5-run-the-tests)
- [6. Before you commit](#6-before-you-commit)
- [7. Troubleshooting](#7-troubleshooting)
- [8. Changing the database schema](#8-changing-the-database-schema)

---

## 1. Prerequisites

| Tool | Needed for | Check |
|---|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Building, running, testing | `dotnet --version` shows `10.0.x` |
| [Docker Desktop](https://www.docker.com/products/docker-desktop/) | SQL Server, Mailpit, the Aspire dashboard, integration tests against a real database | `docker version` shows a *Server* section |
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

# Installs the repository's local tools: dotnet-ef, for database migrations (section 8).
dotnet tool restore
```

Do not add package sources to `nuget.config`. It clears any feeds configured on your machine so the build
only depends on public packages.

## 3. Run the app

Pick one of the three ways. Run every command in this guide from the **repository root** (the folder with
`Rendivo.slnx`), not from `src/`. The paths are relative to it: from `src/`, `dotnet run --project src/Rendivo.Api`
fails with *The provided file path does not exist*.

### A. The API from the SDK, dependencies in Docker (day-to-day development)

```bash
docker compose up -d sqlserver mailpit aspire-dashboard
dotnet run --project src/Rendivo.Api
```

The API listens on **http://localhost:5005** and opens the API reference in your browser. In Development it applies
the database migrations at startup, creating the `Rendivo` database if it's missing; the console shows
`Applied 1 migration(s) to database Rendivo` the first time. It sends its traces, metrics, and logs to the Aspire
dashboard on `localhost:4317`. Stop it with `Ctrl+C`, and stop the containers with `docker compose stop`.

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
| Aspire dashboard (traces, metrics, logs) | http://localhost:18888 | http://localhost:18888 |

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

### Try the endpoints

The quickest way is the Scalar page: register a business with **POST /tenants**, copy `accessToken` from the response,
and paste it as the bearer token under *Authentication* to call the endpoints that need sign-in.

The same with curl (bash):

```bash
# Register a business. The response is a session: an accessToken and the business it acts in.
curl -s -X POST http://localhost:5005/tenants -H 'Content-Type: application/json' \
  -d '{"businessName":"Smile Dental","email":"owner@example.com","password":"correct horse"}'

# Sign in (the same response) and keep the token.
TOKEN=$(curl -s -X POST http://localhost:5005/auth/sign-in -H 'Content-Type: application/json' \
  -d '{"email":"owner@example.com","password":"correct horse"}' | sed -E 's/.*"accessToken":"([^"]+)".*/\1/')

curl -i http://localhost:5005/t/smile-dental                                     # 200, the public profile
curl -i http://localhost:5005/tenant/settings -H "Authorization: Bearer $TOKEN"  # 200, owners only
curl -i http://localhost:5005/tenant/settings                                    # 401, code Auth.Unauthenticated
```

Booking pages read **GET /t/{slug}/services**, **GET /t/{slug}/staff**, and
**GET /t/{slug}/availability?serviceId=…&staffMemberId=…&date=yyyy-MM-dd**, without signing in. A staff member has
slots once they offer the service (**PUT /staff/{id}/services**) and have working hours on that day
(**PUT /staff/{id}/working-hours**).

Owners book with **POST /appointments**, giving a `startUtc` from availability and the customer's name and email;
then **POST /appointments/{id}/reschedule**, **/cancel**, **/complete**, or **/no-show**. Send the appointment's
`version` with a change to make it fail if someone else changed the appointment first. **GET
/appointments/{id}/history** lists every change and who made it, and **GET /customers** lists the customers with their
completed appointments and no-shows. **GET /dashboard** (optionally `?from=yyyy-MM-dd&to=yyyy-MM-dd`) shows the business's
statistics. Every setting the API reads is listed in
[the specification's § 9.2](docs/specification.md#9-system-defaults-and-limits).

Guests book with **POST /t/{slug}/appointments**, giving `serviceId`, `staffMemberId`, `startUtc`, and
`guest` (`name`, `email`, `phone`). The booking is `Pending`, and the code is emailed: open Mailpit, or, without it,
read the API console, which logs the text of emails it couldn't send in Development (and keeps retrying them). Confirm with
**POST /t/{slug}/appointments/{id}/verify** and `{"code":"123456"}`; the response and the confirmation email carry the
manage link's `token`, for **GET /t/{slug}/appointments/{id}?token=…** and its **/cancel** and **/reschedule**.

Customers create an account with **POST /t/{slug}/customers** (`name`, `email`, `password`) and book with
**POST /t/{slug}/my/appointments**, using the returned token. Until their email is verified, their bookings need the
emailed code too; **POST /t/{slug}/my/email-verification** and **/confirm** verify it directly.

A service can take a deposit: set `deposit` with **PUT /services/{id}**. Guests' and customers' bookings of it stay
`Pending` until it's paid. **POST /t/{slug}/appointments/{id}/deposit** returns a `checkoutUrl`: open it in a browser
and press *Pay the deposit*, or post to it with `/pay` added. It's the fake payment provider, so nothing is charged.
**GET** on the same address shows whether the deposit is due, paid, or refunded.

To act as a staff member, add one with **POST /staff**, create their invitation with
**POST /staff/{id}/invitation**, and accept its `code` at **POST /t/{slug}/staff-invitations/accept** with a new
email and password. The response is the staff member's session.

Platform admins are made directly in the database; no endpoint grants it. To try the `/platform` endpoints, make an
account one, then sign in again for a token that says so:

```bash
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P 'Rendivo_Dev_Passw0rd!' -C -d Rendivo \
  -Q "UPDATE Users SET IsPlatformAdmin = 1 WHERE Email = 'owner@example.com'"
```

The console shows one Serilog line per request, for example `HTTP GET /health/live responded 200 in 0.6 ms`.
Anything logged as `ERR` or `FTL` needs a look.

### See a request's trace

With the Aspire dashboard running, open http://localhost:18888 and choose *Traces*. A guest booking, for example,
shows the request, the `BookAsGuest` command inside it, its SQL commands, and the verification email sent from the
outbox. *Structured* lists the logs, each linked to its trace, and *Metrics* shows `rendivo.use_case.duration`,
`rendivo.outbox.messages`, `rendivo.outbox.lag`, and `rendivo.lock.wait` (OBS-001 to OBS-003 in the specification).
Every error response has a `traceId`; the part after `00-` and before the next `-` is the trace ID to search for.
Health checks aren't traced.

## 5. Run the tests

```bash
dotnet test --solution Rendivo.slnx
```

Expected result: **Passed!** The summary ends with `failed: 0`.

| Project | What it covers | Needs SQL Server |
|---|---|---|
| `Rendivo.Domain.UnitTests` | Entities, value objects, and their rules | No |
| `Rendivo.Application.UnitTests` | Use cases, validation, and the dispatcher, against in-memory fakes | No |
| `Rendivo.ArchitectureTests` | Layer dependency rules | No |
| `Rendivo.Api.IntegrationTests` | HTTP endpoints, tokens, tenant isolation, and the EF Core model, with an in-memory API host | Most tests |

The tests that need SQL Server share one server for the whole run: a Testcontainers container, which needs Docker.
Without Docker they are reported as **skipped**, not failed. In CI they never skip.

To run them against another SQL Server instead, such as LocalDB, set `RENDIVO_TEST_SQL_SERVER` to a connection string
for the server (no database name). The tests create their own databases there and drop them when the run ends:

```powershell
$env:RENDIVO_TEST_SQL_SERVER = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True'
dotnet test --solution Rendivo.slnx
```

Use a server set aside for development. The full no-Docker routine is in
[docs/testing-without-docker.md](docs/testing-without-docker.md).

Running a subset:

```bash
# One project
dotnet test --project tests/Rendivo.ArchitectureTests

# One test class
dotnet test --project tests/Rendivo.Api.IntegrationTests --filter-class "*HealthEndpointTests"

# Every test for one rule or feature in docs/specification.md
dotnet test --solution Rendivo.slnx --filter-trait "Rule=TEN-002"
dotnet test --solution Rendivo.slnx --filter-trait "Feature=F-020"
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
- [ ] If I changed an entity or its mapping, I added a migration (section 8).
- [ ] **Specification updated** if behavior changed ([docs/specification.md § 1.3](docs/specification.md#13-how-to-update-this-document)):
  rule added or edited with its status, *Implemented* only when a test carries the rule's trait, error codes in § 8,
  settings in § 4, a change log line in § 12, and *Last updated* / *Implemented through* at the top.
- [ ] **Decision Log updated** in [the planning thread](docs/planning/rendivo-planning-thread.md) if a decision was made or changed.
- [ ] No secrets, personal data, or machine-specific paths in the change. Development-only values stay in
  `appsettings.Development.json` or `docker-compose.yml`.
- [ ] No new package sources, and new packages are added to `Directory.Packages.props`, not to a project file.
- [ ] `git config user.email` shows the identity you want in the public history.
- [ ] Only intended files are staged: `git status`, and no `bin/`, `obj/`, or `TestResults/`.

Once pushed, open a pull request to `main`. CI builds, runs every test with SQL Server, starts the Docker Compose stack, and books as a guest
through it: the email must reach Mailpit and the Aspire dashboard must be up (`.github/scripts/smoke-test.sh`).

## 7. Troubleshooting

| Problem | Fix |
|---|---|
| `The provided file path does not exist: src/Rendivo.Api` | You're not in the repository root. `cd` to the folder with `Rendivo.slnx`, or from `src/` use `--project Rendivo.Api`. |
| `Connection string 'Rendivo' is not configured` on startup | Run with the Development environment. `dotnet run --project src/Rendivo.Api` does this through its launch profile. |
| `Jwt:SigningKey must be at least 32 bytes` on startup | You're running outside Development, which has no signing key. Set `Jwt__SigningKey` to a secret of at least 32 bytes, or run in Development. |
| `Outbox:PayloadKey must be 32 bytes in base64` on startup | You're running outside Development, which has no outbox key. Set `Outbox__PayloadKey` to 32 random bytes in base64, for example from `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))` in PowerShell, or run in Development. |
| `Payments:WebhookSecret must be at least 32 characters` on startup | You're running outside Development, which has no webhook secret. Set `Payments__WebhookSecret` to a secret of at least 32 characters, or run in Development. |
| `429` with code `RateLimited` while trying endpoints by hand | You sent more than the rate limits allow from your address (LIM-001, LIM-002): wait the seconds in `Retry-After`. For local testing, raise them, for example `RateLimiting__Accounts__PermitLimit=100`. |
| Nothing appears in the Aspire dashboard | Start it (`docker compose up -d aspire-dashboard`), then send a request; traces arrive within seconds. Option B sends to it inside Docker; options A and C send to `localhost:4317`. Without a dashboard the API runs normally and its telemetry is dropped. To turn exporting off, set `OTEL_EXPORTER_OTLP_ENDPOINT` to an empty value. |
| An email didn't arrive in Mailpit | It's retried until sent (NTF-003): start Mailpit and it arrives within seconds to minutes. `Couldn't send outbox message` warnings in the console show each failed attempt. |
| `NU1507: There are N package sources defined` | Something removed `<clear />` or added a source in `nuget.config`. Restore it to nuget.org only. |
| Restore hangs or tries to reach a feed that isn't nuget.org | Same as above: check `dotnet nuget list source --configfile nuget.config`. |
| `/health/ready` returns 503 | SQL Server isn't running or isn't reachable (`docker compose ps`, then `docker compose logs sqlserver`), or the database is missing migrations. In Development the API applies them at startup; look for `Applied … migration(s)` or `Cannot reach SQL Server to apply migrations` in the console. |
| Integration tests are skipped | Docker isn't running. Start Docker Desktop, or set `RENDIVO_TEST_SQL_SERVER` (section 5), and run the tests again. |
| Integration tests fail to connect after setting `RENDIVO_TEST_SQL_SERVER` | The server in the variable isn't reachable, or the value has a typo. For LocalDB, `sqllocaldb info MSSQLLocalDB` shows its state. Remove the variable to skip those tests instead. |
| `Every_model_change_has_a_migration` fails | An entity or its mapping changed without a migration. Add one (section 8). |
| `Testing with VSTest target is no longer supported` | Use `dotnet test --solution …` or `--project …` from the repository root, where `global.json` selects Microsoft Testing Platform. |
| Port 5005, 8080, 1433, or 8025 already in use | Stop the other process, or change the port in `launchSettings.json` or `docker-compose.yml`. |

## 8. Changing the database schema

Entities are mapped with EF Core in `src/Rendivo.Infrastructure/Database`. After changing an entity or its mapping,
add a migration and review the generated files:

```bash
dotnet ef migrations add <Name> --project src/Rendivo.Infrastructure --startup-project src/Rendivo.Infrastructure --output-dir Database/Migrations
```

Running the API in Development applies new migrations at startup. Other environments will apply them as a deployment
step. The test `Every_model_change_has_a_migration` fails while the model has changes that no migration captures.

To undo a migration you haven't committed yet:

```bash
dotnet ef migrations remove --project src/Rendivo.Infrastructure --startup-project src/Rendivo.Infrastructure
```

Entities that belong to a tenant implement `ITenantOwned`. They get the tenant query filter automatically, and their
indexes must start with `TenantId` (`TEN-003`); a test checks both. Only Infrastructure can turn the filter off, and
only for a reason named in the code, such as finding a user's memberships at sign-in.
