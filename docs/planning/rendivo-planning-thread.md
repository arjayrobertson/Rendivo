# Rendivo — Project Planning Thread

![Rendivo](../../assets/brand/wwwroot/img/brand/rendivo-lockup.svg)

> Exported from a Claude.ai planning conversation on 2026-09-28 and revised the same day in Claude Code
> after a review of the plan, the brand kit, and the repository.
> This is a consolidated record of the thread: decisions, requirements, phasing, and open questions.
> Superseded ideas are kept in the appendices.
>
> **This file records *why* and *when*.** The behavior of the system — rules, conditions, permissions,
> error codes — is defined in [docs/specification.md](../specification.md), which is the source of truth.
> If the two disagree, the specification wins and this file should be corrected.

---

## Revision history

| Date | Change |
|---|---|
| 2026-09-28 | Initial export from Claude.ai. |
| 2026-09-28 | Review in Claude Code: resolved decisions #5 and #12, added decisions #13–#19, fixed the guest-limit locking gap, added pending-booking expiry, added tenant resolution by slug, snapshotted buffer and price on appointments, replaced the phasing with Phase 0–4 and Phase 1 milestones, added the brand kit, and created `docs/specification.md`. |
| 2026-09-28 | Phase 0 built: brand kit moved to `assets/brand/`, solution scaffolded, Docker Compose and CI added. Added decisions #20–#23. |
| 2026-09-28 | CI's Docker Compose smoke test failed because nothing created the `Rendivo` database. Added decision #24. |
| 2026-10-07 | Milestone 1A built: tenancy and identity. Added decisions #25–#36; #32 replaces #24. Detailed the 1A entities in section 9. |
| 2026-10-07 | Milestone 1B built: services, staff, working hours, time off, and staff invitations. Added decisions #37–#44; detailed the 1B entities in section 9. |
| 2026-10-07 | Milestone 1C built: availability, with daylight saving handled, and public lists of services and staff. Added decisions #45–#50. |
| 2026-10-07 | Milestone 1D built for owners and staff: booking, rescheduling, cancelling, status changes, and the concurrency guarantees. Decision #8 finalized; added decisions #51–#57; customer self-booking moved to 1E. |
| 2026-10-07 | Milestone 1E built: customer accounts, guest and customer self-booking with email codes, manage links, code send limits, and branded emails. Phase 1 is complete. Added decisions #58–#66. |
| 2026-10-08 | Phase 2 split into milestones 2A–2E. Milestone 2A built: emails go through an outbox and are retried. Added decisions #67–#73. |
| 2026-10-08 | Milestone 2B built: domain events through the outbox, and appointment history as their first consumer. Added decisions #74–#78. |
| 2026-10-08 | Milestone 2C built: reminder emails, and pending bookings that expire, both on events scheduled through the outbox. Added decisions #79–#83. |
| 2026-10-08 | Milestone 2D built: linking customers to accounts, per business or at every business by configuration, and owners' customer list with no-show counts. Added decisions #84–#87. |
| 2026-10-10 | Milestone 2E built: traces, metrics, and logs through OpenTelemetry. Phase 2 is complete. Added decisions #88–#94. |
| 2026-10-10 | Phase 2 merged (pull requests #7 and #8) and tagged `v0.2`. Phase 3 split into milestones 3A–3E; 3A built: rate limits. Added decisions #95–#96. |
| 2026-10-10 | Milestone 3B built: availability caching with `HybridCache`. Added decisions #97–#98. |
| 2026-10-10 | Milestone 3C built: owners' dashboard statistics. Added decision #99. |
| 2026-10-10 | Milestone 3D built: deposits, with a fake payment provider until a real one is chosen. Added decisions #100–#102. |
| 2026-10-10 | Milestone 3E built: deployment to Azure on its free allowances, ready for an Azure account. Hosting chosen over moving to PostgreSQL. Added decisions #103–#105. |
| 2026-12-01 | CI's restore failed on advisories published in November against `System.Security.Cryptography.Pkcs`, which MimeKit and SqlClient bring in. Added decision #106: pin such packages to a patched version. |

---

## How to use this file with Claude Code

`CLAUDE.md` at the repository root imports this file and the specification, so every session has the context.
When a decision marked **Open** is resolved, update the Decision Log here and the affected rules in
`docs/specification.md`.

---

## 1. Context and goal

- **Developer:** mid-level .NET developer with a few APIs built, based in the Philippines.
- **Goal:** a portfolio project that impresses software product (SaaS) companies.
- **Target audience:** technical recruiters, technical development managers, and senior developers.
- **Stack focus:** C#, ASP.NET Core, EF Core, Microsoft SQL Server. The project showcases .NET backend skills; a frontend is optional (Phase 4).
- **Project type:** Clean Architecture Web API for a multi-tenant booking SaaS.

---

## 2. Decision log

| # | Topic | Decision | Status |
|---|---|---|---|
| 1 | Project type | Clean Architecture Web API | Decided |
| 2 | Business domain | Multi-tenant appointment booking SaaS (employee/HR system considered, see Appendix B) | Decided |
| 3 | Product name | **Rendivo** — tagline "booked for you." | Decided |
| 4 | Customer model | Hybrid: guest booking allowed, registration required for multiple bookings on the same day | Decided |
| 5 | Scope of guest limit | **Same business only (option a).** Cross-business tracking (option b) needs a query across tenants and tracks guests across unrelated businesses; it is documented in the README as a considered alternative. | Decided 2026-09-28 |
| 6 | Guest identity | Verify guest email with a one-time code before confirming a booking | Decided |
| 7 | Multi-tenancy | Shared database, `TenantId` column, EF Core global query filters | Decided |
| 8 | Double-booking prevention | `sp_getapplock` per staff member + tenant-local date, inside the booking transaction, backed by an index on `(TenantId, StaffMemberId, StartUtc)`. `UPDLOCK, HOLDLOCK` remains the fallback. Proven by a 20-parallel-request test. | Decided 2026-10-07; details in #53 |
| 9 | CQRS dispatch | Custom lightweight command/query dispatcher (MediatR moved to commercial licensing in 2025) | Decided |
| 10 | Object mapping | Manual mapping or Mapster (AutoMapper moved to commercial licensing in 2025) | Decided |
| 11 | Error handling | Result pattern for expected business failures; exceptions only for unexpected errors; RFC 7807 Problem Details responses | Decided |
| 12 | .NET version | **.NET 10 LTS.** .NET 8 support ends on 10 Nov 2026. | Decided 2026-09-28 |
| 13 | Frontend | None in Phases 0–3. Optional Blazor demo client using the brand kit in Phase 4. | Decided 2026-09-28 |
| 14 | Brand assets | Brand kit kept in the repo under `assets/brand/` (moved in Phase 0). Used for the README header, API docs page, favicon, and emails. | Decided 2026-09-28 |
| 15 | Tenant resolution | `ITenantContext` resolves the tenant from the JWT claim (signed-in users) **or** the route slug `/t/{slug}/…` (public and guest endpoints). A token is issued per tenant; users in several tenants switch with a "switch tenant" endpoint. | Decided 2026-09-28 |
| 16 | Guest-limit concurrency | A second app lock on `(TenantId, NormalizedEmail, local date)`, always acquired **before** the staff lock to avoid deadlocks. The staff lock alone does not cover two guest bookings with different staff. | Decided 2026-09-28 |
| 17 | Unverified bookings | Guest bookings carry `PendingExpiresAt` (default 15 minutes). Expired `Pending` bookings are ignored by all overlap and limit checks; no background job is required for correctness. | Decided 2026-09-28 |
| 18 | Appointment snapshots | `BlockedUntilUtc` (end + buffer) and `PriceAtBooking` are stored on the appointment when it is booked, so editing a service does not change existing bookings. | Decided 2026-09-28 |
| 19 | Source of truth for behavior | `docs/specification.md` holds every rule, permission, setting, and error code with a stable ID. It is updated in the same change as the code. | Decided 2026-09-28 |
| 20 | API style | Minimal APIs, grouped by feature. | Decided 2026-09-28 |
| 21 | Test stack | xUnit v3 on Microsoft Testing Platform, with Shouldly for assertions (FluentAssertions v8 moved to commercial licensing). NetArchTest.Rules for architecture tests. | Decided 2026-09-28 |
| 22 | Solution and packages | `Rendivo.slnx` solution format; central package management; a repo `nuget.config` that restores from nuget.org only. | Decided 2026-09-28 |
| 23 | Health checks | `/health/live` runs no checks; `/health/ready` checks SQL Server. | Decided 2026-09-28 |
| 24 | Database creation before migrations | In Development, the API creates its database at startup if it is missing, retrying while SQL Server starts and never blocking the API. Replaced by applying EF Core migrations in milestone 1A. Chosen over a compose init container (Docker only) and a server-only readiness check (would not prove the app's database is reachable). | Replaced by #32 on 2026-10-07 |
| 25 | Manager role | No Manager role between Owner and Staff in Phase 1 (Q-11); revisit after Phase 1. | Decided 2026-10-07 |
| 26 | Tenant settings | The proposed § 4 values are confirmed, with one addition: the booking window must be longer than the lead time, or nothing could ever be booked. The API takes the lead time and cancellation deadline in minutes and the booking window in days. Slugs can't be changed in Phase 1, so public URLs and links in emails stay valid. | Decided 2026-10-07 |
| 27 | Access tokens | JWTs signed with HS256, valid for 60 minutes, with no refresh tokens in Phase 1. A token carries the user's ID and email, at most one tenant with the user's role there, and a platform-admin claim. Signing in without choosing a tenant uses the oldest membership. The signing key comes from configuration and must be at least 32 bytes; Development has its own. Refresh tokens are left for the Phase 4 client, which is what would use them. | Decided 2026-10-07 |
| 28 | Passwords | ASP.NET Core Identity's `PasswordHasher` (PBKDF2 with HMAC-SHA512 and 100,000 iterations) without the rest of Identity, whose user store doesn't fit global accounts with tenant memberships. Passwords are 8 to 128 characters with no composition rules (NIST SP 800-63B). Signing in with an unknown email still checks a password hash, so response times don't reveal which emails have accounts. | Decided 2026-10-07 |
| 29 | Registering with an existing account | Registering a business with an email that already has an account adds the business to that account when the password matches. One onboarding endpoint serves new and existing owners. Like any sign-up form, it reveals that an email has an account; rate limiting arrives in Phase 3. | Decided 2026-10-07 |
| 30 | Persistence boundary | Use cases reach the database through repositories and a unit of work defined in Application and implemented with EF Core in Infrastructure; an architecture test keeps EF Core out of Application. Every `ITenantOwned` entity gets a named EF Core query filter automatically, and only the sign-in membership lookup turns it off. Saving refuses changes to another tenant's records. Chosen over exposing the `DbContext` to Application: fewer types, but any handler could bypass the tenant filter. | Decided 2026-10-07 |
| 31 | IDs and time | Entity IDs are version 7 GUIDs created in the domain. SQL Server doesn't sort `uniqueidentifier` by their time bits, so a table that grows large (Appointment in 1D) chooses its clustered index explicitly. Instants are UTC `DateTime` values in `datetime2`, marked UTC when read. Durations are stored as whole minutes, because SQL Server's `time` type stops at 24 hours. | Decided 2026-10-07 |
| 32 | Migrations | EF Core migrations live in Infrastructure and are created with `dotnet-ef`, installed as a local tool. Development applies them at startup, creating the database if it's missing (replacing #24); other environments will apply them as a deployment step (Phase 3). `/health/ready` reports unhealthy while migrations are missing, and a test fails when the model has changes without a migration. | Decided 2026-10-07 |
| 33 | Public tenant routes | Endpoints under `/t/{slug}` resolve the tenant in an endpoint filter, which returns `Tenant.NotFound` or `Tenant.Suspended`; there, the slug decides the tenant, not the token. Authorization runs before the filter, so a signed-in endpoint there must also check that the token names the same tenant (AUTH-010, 1D). | Decided 2026-10-07 |
| 34 | Error codes for every error | Every error response has a `code`: business errors their own, and errors raised by the framework a general code for their status. Malformed requests are a 400 in every environment, where Development would otherwise throw and return a 500. Validation errors use the request's JSON field names. | Decided 2026-10-07 |
| 35 | Database tests | One SQL Server per test run (an xUnit assembly fixture) with one shared, migrated database; tests use unique slugs and emails. The `RENDIVO_TEST_SQL_SERVER` variable points the tests at another server, such as LocalDB, on machines without Docker. CI keeps Testcontainers and never skips them. | Decided 2026-10-07 |
| 36 | SQL Server client version | `Microsoft.Data.SqlClient` comes from EF Core (6.1.x), the version EF Core 10 is built against, instead of a direct reference to 7.1.0. | Decided 2026-10-07 |
| 37 | Staff and working hours (Q-07) | Staff manage their own time off and can read their own working hours; only owners set working hours. | Decided 2026-10-07 |
| 38 | Deactivating with future appointments (Q-08) | Deactivating a staff member or service is refused while it has future active appointments (SVC-008). It's built with appointments in 1D. | Decided 2026-10-07 |
| 39 | How staff get an account | An owner creates a one-time invitation code for a staff member and shares it; the staff member accepts it at `/t/{slug}/staff-invitations/accept` with a new account, or with an existing account's password (AUTH-011). Codes are 256 random bits, stored as SHA-256 hashes, valid for 7 days, and replaced by a newer code; a concurrency token makes each work once. Chosen over owner-set passwords, which the owner would know, and over linking any account by email, which needs no consent and lets owners probe which emails have accounts. Email delivery of codes can follow in 1E. | Decided 2026-10-07 |
| 40 | Tenant-scoped foreign keys | A tenant-owned record points at another as `(TenantId, ParentId)` against the parent's `(TenantId, Id)` key, so SQL Server itself refuses a reference across tenants. A staff member's account link points at the user's membership `(TenantId, UserId)`, so the account must belong to the same tenant. A test checks every such reference. | Decided 2026-10-07 |
| 41 | Services and staff limits | Service durations are 1 minute to 12 hours and buffers 0 to 4 hours, in whole minutes; prices are 0 to 1,000,000 PHP with two decimals; the currency is PHP (confirmed). Services and staff members are deactivated, never deleted. | Decided 2026-10-07 |
| 42 | Working hours API | A `PUT` replaces the whole week. Times are local `HH:mm` strings; ranges are half-open, so a range can end when the next starts; no range crosses midnight, so the latest end is 23:59. | Decided 2026-10-07 |
| 43 | Time off API | Times are UTC instants ending in `Z`; others are refused, so an offset can't be misread. Listing shows time off that hasn't ended, unless `fromUtc` asks for earlier. | Decided 2026-10-07 |
| 44 | Rules that need availability or booking | Rules whose effect is on availability or booking are built and tested with those milestones: SVC-002, SVC-006, SVC-007, SCH-004, and TIME-002 in 1C; SVC-003 and SCH-005 in 1D. 1B builds the data they use. | Decided 2026-10-07 |
| 45 | Slot interval (Q-01) | Per tenant, as part of the booking policy: 15 minutes by default, 5 to 120 minutes. Existing tenants got the default in the migration. | Decided 2026-10-07 |
| 46 | Buffer past working hours (Q-02) | Allowed: only the service itself must fit inside a working-hours range. | Decided 2026-10-07 |
| 47 | Availability calculation | A pure domain function. Slot starts step through each range in local wall-clock time, then every comparison uses UTC instants, so elapsed time is right across daylight saving changes. A skipped local time isn't offered, a repeated one is offered at its first occurrence, and a range ending in skipped time ends where the clocks land. Busy periods are generic: schedule exceptions now, active appointments `[StartUtc, BlockedUntilUtc)` from 1D, and a slot's buffer must not overlap them. | Decided 2026-10-07 |
| 48 | Availability errors | Unknown IDs are `Service.NotFound` or `Staff.NotFound`; an inactive service or staff member, or one who doesn't offer the service, is `Booking.ServiceNotOffered`, as in booking (BKG-004), so clients handle one code in both places. | Decided 2026-10-07 |
| 49 | Booking pages | Anonymous endpoints under `/t/{slug}/`: `services` (active ones, without the buffer), `staff` (active ones, optionally only those who offer a service), and `availability`. | Decided 2026-10-07 |
| 50 | Testing daylight saving | Unit tests build time zones with fixed rules, so they don't depend on the operating system's time zone data or on future changes to it. | Decided 2026-10-07 |
| 51 | Customer self-booking moves to 1E | Registered customers must verify their email before a booking is confirmed (Q-12, Q-10), which needs the one-time email code that 1E builds for guests. So 1D builds booking for owners and staff (owners book for walk-ins and phone customers without verification, Q-06), and 1E builds customer accounts (Q-13), account verification, and self-booking for customers and guests together, with AUTH-010. | Decided 2026-10-07 |
| 52 | Booking questions (Q-03, Q-05, Q-06, Q-09) | As proposed: a reschedule inside the cancellation deadline is allowed and flagged late; only owners cancel and reschedule in Phase 1; owners book for customers without verification and staff don't; Completed and NoShow only once the appointment has started. | Decided 2026-10-07 |
| 53 | Booking locks | One transaction (read committed) per booking or reschedule takes `sp_getapplock` locks owned by the transaction, keyed `(TenantId, StaffMemberId, local date)`, for every local date the appointment's `[StartUtc, BlockedUntilUtc)` touches: at most two, because a buffer may run past midnight (Q-02) and an appointment is shorter than a day. Overlapping appointments therefore share a lock. A reschedule locks its old and new days; all locks are taken in ascending order (CON-003). Every rule is checked under the locks. A lock wait over 15 seconds returns `409 Conflict`. A stress run of 300 simultaneous bookings and 40 opposing reschedules found no double booking, deadlock, or error. | Decided 2026-10-07 |
| 54 | Appointment storage | Clustered on `(TenantId, StaffMemberId, StartUtc)`, the order overlap checks read, with a nonclustered primary key (#31). Duration, buffer, and price are copied at booking (BKG-008) and kept when rescheduled. A `rowversion` column guards every change (STS-004). References to staff, services, and customers include `TenantId` (#40). | Decided 2026-10-07 |
| 55 | Optimistic concurrency in the API | Appointment responses include `version`, the base64 `rowversion`. Changes may send it back; if the appointment changed since, the change fails with `Appointment.ConcurrencyConflict`. Without it, simultaneous changes are still caught when saving. | Decided 2026-10-07 |
| 56 | Order of booking checks | Lead time, booking window, working hours, slot grid, time off, then other appointments (BKG-009): the first broken rule is returned, so clients see the most basic problem first. | Decided 2026-10-07 |
| 57 | Customers in owner bookings | Owners give the customer's name, email, and phone; the business's customer with that email is reused, or one is added. A customer is unique per business by email, as 1E's guest limit needs. | Decided 2026-10-07 |
| 58 | One code mechanism (Q-12) | A `VerificationCode` record serves guests' bookings, unverified customers' bookings, and account verification: six digits, a salted SHA-256 hash, 10 minutes, 5 wrong attempts, used once; only the newest code for a booking or account works. Confirming a booking's code also verifies the account's email. Six digits can't be protected by hashing alone, so the short life and the attempt limit protect them. | Decided 2026-10-07 |
| 59 | Counting wrong attempts | Attempts at one booking's or account's code take an app lock and are saved even when wrong (the transaction commits a failed attempt). Without the lock, simultaneous guesses would each see the same attempt count, and many more than five could be tried. A test sends 20 at once: five are checked. | Decided 2026-10-07 |
| 60 | Manage links (Q-04) | A random 256-bit secret, returned once when the booking is confirmed and emailed in a link, stored as a SHA-256 hash on the appointment. Chosen over a signed token: it needs no signing key, and it is checked against the booking itself. It doesn't expire in Phase 1. The link points at the API's own endpoint (`Email:ManageAppointmentUrl`) until a client app exists. | Decided 2026-10-07 |
| 61 | Code send limits | Counted in the database from `VerificationCodes`, across businesses, under app locks on the email address and the IP address, so they hold with several API instances and with simultaneous requests (CON-007). Chosen over ASP.NET Core's rate limiter, which counts per instance and would limit whole endpoints, including bookings by verified customers that send no code. | Decided 2026-10-07 |
| 62 | Lock order | Guest day, then staff days, then code sends (email, then IP address); each kind in ascending order. Code attempts take their own lock alone. No request takes them in another order, so they can't deadlock (CON-003). | Decided 2026-10-07 |
| 63 | Customer accounts (Q-13) | `POST /t/{slug}/customers` creates the account or proves an existing one's password and adds a Customer membership. A business's customer is unique by email, so the one with the account's email, perhaps from guest or owner bookings, becomes the account's. Since that history may belong to someone else until the email is verified, the account sees and changes bookings only once it is (AUTH-013). An account with another role at the business can't also be its customer. | Decided 2026-10-07 |
| 64 | Customer routes | Customers act under `/t/{slug}/my/…` with a token for that business (AUTH-010, checked by the tenant route filter for every signed-in endpoint under `/t/{slug}`); guests act under `/t/{slug}/appointments/…` with the manage link's `token` query parameter. Request logs record the path without the query string. | Decided 2026-10-07 |
| 65 | Email delivery | MailKit over SMTP (Mailpit locally); without `Email:SmtpHost`, emails are logged instead. The HTML uses inline styles and the brand kit's PNG logo as an inline attachment, with a plain-text copy. Emails go out after the change is saved, and a failure is logged without failing the request (NTF-005) until the Phase 2 outbox. The logo is copied into `src/` because the Docker build context leaves out `assets/`. | Decided 2026-10-07 |
| 66 | Guest limit details | The limit counts the active appointments of the business's customer with the guest's email on the local date, including ones an owner booked, and is checked after the booking rules. It applies to guest bookings and to guests' own reschedules, not to owners or signed-in customers. | Decided 2026-10-07 |
| 67 | Phase 2 milestones | 2A: the outbox, carrying the emails that exist today (NTF-003). 2B: domain events (`AppointmentBooked`, `AppointmentCancelled`, and the other status changes) through the outbox, with the audit trail and status history as their first consumer. 2C: reminder emails (NTF-002) and the cleanup of expired `Pending` bookings. 2D: linking guest bookings to a new account (GST-011) and no-show tracking. 2E: OpenTelemetry. Domain events wait for 2B so they arrive with something that uses them. | Decided 2026-10-08 |
| 68 | Outbox delivery | A notification is saved as an `OutboxMessage` in the transaction of the change it reports. When the command finishes, the dispatcher sends the messages it saved, so emails still go out before the response; a background service on every instance sends the rest: failed sends, and messages whose request stopped. Chosen over sending only from the background, which delays every email by the polling interval and makes tests wait for it. Delivery is at least once. | Decided 2026-10-08 |
| 69 | Claiming outbox messages | One `UPDATE` with `ROWLOCK, UPDLOCK, READPAST` takes up to 20 due messages and leases them for 2 minutes; a message is created already leased to its request. Senders on any number of instances never take the same message (CON-008), with no extra lock or coordinator. | Decided 2026-10-08 |
| 70 | Outbox payloads | Payloads hold codes and manage-link secrets, so they're encrypted with AES-256-GCM under `Outbox:PayloadKey` from configuration, with the message ID as associated data, and removed once the message is sent or given up. Chosen over plaintext, since manage links don't expire, and over ASP.NET Core Data Protection, whose keys would need storage shared by every container: in the database they'd sit beside the data they protect. | Decided 2026-10-08 |
| 71 | Outbox retries | 10 seconds after the first failure, doubling, at most 15 minutes. A code email is given up when its code expires; a confirmation email when the appointment starts, or after 24 hours. Unreadable messages are given up at once. Processed messages are deleted after 7 days. | Decided 2026-10-08 |
| 72 | Outbox scope | `OutboxMessage` lives in Infrastructure and isn't tenant-owned, like `User`: the background sender works for every business, and a notification carries its business's details. Application queues notifications through `INotificationOutbox`, which replaces `INotificationSender`. | Decided 2026-10-08 |
| 73 | Unsent emails in development | With `Email:LogBodies`, each failed send logs the email's text, so the code or link is at hand without Mailpit; the outbox still retries it. | Decided 2026-10-08 |
| 74 | Domain events | Entities raise events (`Entity.Raise`); `Appointment` raises one per change: booked, confirmed, rescheduled, cancelled, completed, no-show. Saving moves the events of every tracked entity into the outbox in the same transaction, with the user and role from the request, and clears them only once the save succeeds. The context does this itself rather than through an EF Core interceptor, which would need a scoped instance in the context's options. | Decided 2026-10-08 |
| 75 | Handling events | `IDomainEventHandler<TEvent>` in Application. The outbox sender hands an event to its handlers in a scope of its own, acting in the event's tenant (`ITenantSelector`), so a handler saves through the normal repositories and tenant checks. Delivery is at least once, so handlers must tolerate seeing an event again; a handler that throws fails the message, which is retried for every handler. | Decided 2026-10-08 |
| 76 | Appointment history | The first consumer of events (F-027): `AppointmentHistory` rows keyed by the event's ID, so a second delivery is skipped, or refused by the key if it races. Clustered on `(TenantId, AppointmentId, OccurredAtUtc)`, the order they're read. Owners see any appointment's history and staff their own, through `GET /appointments/{id}/history`. Chosen over writing history in the request's transaction: simpler, but it would leave the outbox's event path without a consumer until reminders. | Decided 2026-10-08 |
| 77 | Event retries | The email retry delays (#71); an event is given up after 7 days. | Decided 2026-10-08 |
| 78 | Who made a change | The signed-in user's ID and role when the change is saved; neither for guests acting with a code or manage link. Pending bookings that expire aren't recorded, since no one makes that change; the 2C cleanup may record expiry. | Decided 2026-10-08 |
| 79 | Scheduled events | An event can be scheduled for later (`IEventScheduler`): it's an outbox message whose first attempt is in the future, handled like any other event when it comes due. Its handler checks the appointment as it is then, since it may have changed. Chosen over a polling job, which would query every business's appointments outside the tenant filter (#30) and need its own way to share work between instances. | Decided 2026-10-08 |
| 80 | Reminders (NTF-002) | 24 hours before the start, for every business (§ 9). Scheduled whenever an appointment is confirmed at a time: booked confirmed, confirmed with its code, or moved while confirmed; not when that's already less than 24 hours ahead. When due, it's sent only if the appointment is still confirmed at that start, hasn't started, and wasn't reminded. Sent reminders are rows in `AppointmentReminders`, unique per appointment and start, so a reminder goes once, and sending it doesn't change the appointment's `rowversion` (STS-004) under an owner editing it. Owners' bookings are reminded too: a reminder helps the business, and the owner gave the customer's email. Reminders carry no manage link, since only its hash is stored. | Decided 2026-10-08 |
| 81 | Expired bookings (STS-006) | Booking a pending appointment schedules its expiry; when due, a booking still `Pending` becomes `Expired`, a final status recorded in its history by no one. This replaces the cleanup job the plan listed: nothing scans for expired bookings. The migration expired those already past their expiry. | Decided 2026-10-08 |
| 82 | What handlers save | After an event's handlers run, the outbox messages they saved are sent at once, like a request's (#68): a reminder's email, or the event of an expiry, isn't held for a lease. | Decided 2026-10-08 |
| 83 | History covers every change | A unit test fails if `AppointmentHistoryRecorder` doesn't handle every kind of `AppointmentEvent`, since a missing handler loses events silently. | Decided 2026-10-08 |
| 84 | Linking customers to accounts (GST-011) | Both ways, chosen by the platform setting `Customers:AccountLinking` (§ 9.2 of the specification): `PerBusiness` by default, which is AUTH-012 as built in 1E; or `AllBusinesses`, as GST-011 first read. A platform setting rather than a business's: linking at every business is a decision about the platform's accounts, not one business's data. | Decided 2026-10-08 |
| 85 | Linking at every business | Driven by events: verifying an account's email (`AccountEmailVerified`) finds the businesses with an unlinked customer with that email, a query across tenants that returns only their IDs, and publishes a `CustomerAccountLinkDue` for each, which links the customer acting in that business's tenant; a customer verified later (`CustomerEmailVerified`) links to a verified account. A business where the account has another role is skipped. Linking needs the account's email verified, so it never reveals another person's bookings. | Decided 2026-10-08 |
| 86 | No-show tracking | Owners see each customer's completed appointments and no-shows, through `GET /customers` and `GET /customers/{id}`; nothing acts on them yet. The counts are computed from appointments when read, rather than kept on the customer by events: always correct, with no duplicate-delivery handling, and the appointment index on `(TenantId, CustomerId, StartUtc)` serves them. | Decided 2026-10-08 |
| 87 | Configuration reference | The specification lists every setting the API reads, with its default (§ 9.2), alongside the defaults and limits (§ 9.1), so operators have one place to look. | Decided 2026-10-08 |
| 88 | OpenTelemetry (F-060) | The OpenTelemetry .NET SDK in the API, configured by its standard `OTEL_` environment variables and exporting over OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so any collector or vendor can receive it. Docker Compose adds the Aspire dashboard, which shows traces, metrics, and logs in one container; Development points at it on `localhost:4317`. Chosen over Jaeger, Prometheus, and Seq together: three containers for a local view. | Decided 2026-10-10 |
| 89 | Logs through OpenTelemetry | Serilog stays the logging API and the console sink, and hands every event to the OpenTelemetry logger provider (`writeToProviders`), so logs are exported with their trace through the same exporter as traces and metrics. Chosen over `Serilog.Sinks.OpenTelemetry`, which is configured separately. The default console provider is removed, or each line would print twice. Request logs use the host's Serilog logger, not the static one, which belongs to whichever host started last. | Decided 2026-10-10 |
| 90 | What's traced | ASP.NET Core and SQL Server client instrumentation, and Rendivo's own `ActivitySource`: a span for each command and query, from the dispatcher, and for each outbox attempt. Database commands are traced only inside another span, so the outbox's polling isn't a trace every few seconds; health checks aren't traced. EF Core's own instrumentation is still in beta, and the SQL client's covers the commands. | Decided 2026-10-10 |
| 91 | Outbox trace context (OBS-002) | An outbox message stores the `traceparent` of the span that saved it. Sent by that request, its span is a child of the request's; sent later, it starts a trace with a link to the saving trace. Chosen over continuing the saving trace, which would stretch a reminder's trace over a day, and as OpenTelemetry's messaging conventions link a consumer to its producer. | Decided 2026-10-10 |
| 92 | Metrics (OBS-003) | `RendivoMetrics` in Application uses only .NET's `System.Diagnostics.Metrics` through the host's `IMeterFactory`, so Application takes no OpenTelemetry dependency and tests measure one host. Commands and queries are measured by name and error code, which covers booking conflicts and limits without a counter per feature; the outbox's lag is from when a message was due, read as the sender takes it. | Decided 2026-10-10 |
| 93 | No personal data in telemetry (OBS-004) | Spans and metrics name records by ID only, the SQL client doesn't record parameter values, and ASP.NET Core redacts query string values, which hide manage-link secrets. A test runs a guest's booking, code, and manage link, a customer's registration, and a failed sign-in, and checks every exported span and log for their personal data and secrets. | Decided 2026-10-10 |
| 94 | Testing telemetry | The test host adds exporters that keep spans and copies of log records in memory. Instrumentation listens to every host in the process, so each test sends its requests with its own `traceparent` and reads only its trace. | Decided 2026-10-10 |
| 95 | Phase 3 milestones | 3A: rate limits on public endpoints, which close a known gap (§ 10) and need no outside service. 3B: availability caching with `HybridCache`. 3C: owners' dashboard statistics (F-025). 3D: deposits (F-046), once Q-14 (provider) and Q-15 (amounts and refunds) are answered. 3E: Azure deployment, once a subscription and budget are chosen. Those needing no outside account come first. | Decided 2026-10-10 |
| 96 | Rate limits (LIM) | ASP.NET Core's rate limiter, partitioned by client IP address, with sliding windows of six segments, so a burst at a window's edge can't double a limit. Endpoints name a policy (`public` or `accounts`), checked by a test, rather than a global limiter that would also count health probes and signed-in users. Counted in memory by each instance: unlike the code send limits (#61), a few extra requests across instances are harmless, and the database stays out of every public request. 120 a minute for public endpoints allows a booking page's browsing; 10 a minute for signing in and account creation stops password guessing. | Decided 2026-10-10 |
| 97 | Availability caching (AVL-008) | `HybridCache`, in memory on each instance, keeps what availability reads from the database (settings, service, staff member, time off, active appointments) per service, staff member, and date; slots are worked out from it on each request, so the lead time, the booking window, and pending bookings that expire never go stale. Errors such as an inactive service are cached too. Entries carry tags for the tenant, the service, and the staff member, and saving a change to any of those records clears them. One minute by default (`Availability:CacheDuration`), which bounds how long another instance shows old slots; booking reads the database, so a stale slot can't be double-booked. Chosen over caching the response, which would go stale as time passes, and over a distributed cache (Redis), one more service to run for a few database reads. | Decided 2026-10-10 |
| 98 | Clearing the cache on commit | The database context works out from its change tracker which tags a save makes stale, and clears them once the change is committed: straight after a save, or after the transaction it was part of commits (`IUnitOfWork.InTransactionAsync`); a rollback clears nothing. Earlier, a request could cache the old data again before the commit. Chosen over clearing from each command or from domain events: no command can forget it, and owners' changes to hours or services raise no events. HybridCache runs a loader without the caller's execution context, so the loader is run in it, keeping its database commands in the request's trace. | Decided 2026-10-10 |
| 99 | Dashboard statistics (F-025) | `GET /dashboard` for owners, over local dates (30 days ending today by default, at most 366). Counted from the appointments when asked for, as the no-show counts are (#86): a small business has hundreds of appointments a month, and nothing to keep in step. The period's appointments are read once and counted in memory by a pure function, since grouping by local date needs the tenant's IANA time zone, which SQL Server's `AT TIME ZONE` doesn't know. *Booked* excludes pending, cancelled, and expired bookings, which are counted apart; the no-show rate is out of appointments with an outcome, so future ones don't dilute it. | Decided 2026-10-10 |
| 100 | A fake payment provider (Q-14) | Deposits are built against `IPaymentProvider` (checkout, signed notifications, refunds) with a fake implementation until a real provider is chosen. Its checkout is a page of the API whose button sends the notification a real provider would, signed with HMAC-SHA256 like Stripe's (`t=…,v1=…`, at most 5 minutes old), so everything after the checkout runs as it will with a real provider. Its reference carries the business, booking, payment, and amount, as a real provider's metadata would. PayMongo stays the proposed real provider. | Decided 2026-10-10 |
| 101 | Deposit flow (Q-15) | As proposed: a fixed deposit per service, none for owners' bookings. A booking waits for its code and its deposit separately (`IsAwaitingCode`, `IsAwaitingDeposit`) and is confirmed by whichever comes last, keeping one `Pending` status and its expiry. The `Payment` row is saved with the booking; the checkout is started by a separate request, so no call to the provider happens inside the booking's transaction and locks. | Decided 2026-10-10 |
| 102 | Payment notifications and refunds | The notification names its business, so the handler acts in that tenant, and takes the booking's confirmation lock, also taken by code attempts: a payment reported many times at once is recorded once, and a code and a payment arriving together confirm the booking once (CON-009). State makes it idempotent: a payment already paid is left as it is. Refunds are a domain event (`DepositRefundDue`) through the outbox, so a provider failure is retried (#75); cancellations decide refunds in a handler of `AppointmentCancelled`, so every way of cancelling is covered. | Decided 2026-10-10 |
| 103 | Hosting | Azure Container Apps (consumption, 0 to 1 replica) and the Azure SQL Database free offer (serverless, paused rather than billed when its allowance runs out), in Southeast Asia, with a monthly budget alert. The image is in GitHub Container Registry, public, and logs are streamed, so no container registry or Log Analytics workspace bills. Chosen over moving to PostgreSQL for free hosts such as Neon and Render: it keeps SQL Server, which the project showcases (section 1), and its tested locking design, at the cost of a card to verify the Azure account. Scaling to zero means cold starts and background work that waits for the next request. | Decided 2026-10-10 |
| 104 | Deploy pipeline | A workflow runs after CI passes on `main`, or on demand: it pushes the image, applies `infra/main.bicep` with it, and applies migrations with an EF Core migrations bundle while a firewall rule admits the runner (#32). The new revision takes traffic once `/health/ready`, which needs the migrations, passes. GitHub signs in to Azure with OpenID Connect as a Contributor on the resource group only; production secrets are generated once by `infra/setup.ps1` and kept as repository secrets. Until the setup has run, the workflow does nothing. | Decided 2026-10-10 |
| 105 | Forwarded headers | `ForwardedHeaders:Enabled` reads the client's address from `X-Forwarded-For`, trusting the one address the proxy added, so rate limits (#96) and code send limits (#61) count per visitor behind Azure's ingress rather than per proxy. Off by default: a client reaching the API directly could claim any address. | Decided 2026-10-10 |
| 106 | Vulnerable dependencies of dependencies | NuGet's audit fails the restore, since warnings are errors, when a package Rendivo uses brings in one with a known vulnerability. Central package management pins such a package (`CentralPackageTransitivePinningEnabled`) to a patched version, listed apart in `Directory.Packages.props` with the advisory, until the packages asking for it ask for a patched one. The first: `System.Security.Cryptography.Pkcs` 10.0.15, which MimeKit and SqlClient ask for at vulnerable versions. Chosen over turning the audit's warnings off, which would hide the next one too, and over referencing the package from a project, which would make it look used. | Decided 2026-12-01 |

---

## 3. Product

- **Name:** Rendivo (a play on "rendezvous").
- **Tagline:** booked for you.
- **Pitch for README:** *Rendivo — booked for you. A multi-tenant booking platform for small service businesses such as clinics, dental offices, and salons.*
- **Branding:** teal calendar mark with a checkmark and a coral accent dot. The brand kit is in the repository under `assets/brand/` (`wwwroot/`, `Blazor/`, `Mvc/`, `Maui/`, `Shared/`):
  - SVG logos: logo, lockup (with tagline), mark, app icon, favicon, each with a reversed version.
  - PNG exports for email, app stores, and social.
  - `rendivo.css` with `rv-` prefixed tokens and components; Blazor component, MVC tag helper, MAUI colors.
  - Colors: teal `#0F6E6A` (brand), coral-deep `#C4411F` (main actions), coral `#FF7A59` (graphics only), mint `#DDF1ED`, ink `#12302F`, linen `#FBF8F3`.
- **Brand kit fixes to make when it is used (Phase 0 / Phase 4):**
  - `rendivo.css` also styles `body`, `h1–h3`, and `a`, which contradicts the "nothing collides" claim; scope them or reword the README.
  - Add badge variants per appointment status and an `aria-invalid` input style.
  - `BookingDemo.razor` confirms immediately and asks for no email; it must follow the guest flow (email, one-time code, `Pending`) before it is connected to the API.
  - Save the brand kit README as `assets/brand/README.md`, fixing the contradictory coral guidance.
- **To do:** check availability of the name (existing apps/trademarks), domain (rendivo.com / .app / .dev), and GitHub organization.

---

## 4. User roles

| Role | Scope | Responsibilities |
|---|---|---|
| Owner / Admin | Their business (tenant) | Sets up business, services, staff, working hours, booking policies |
| Staff | Their own schedule | Manages personal time off, views own appointments, marks Completed / No-Show |
| Customer | Their own bookings | Views available slots, books, reschedules, cancels (guest or registered) |
| Platform Admin (optional) | All tenants | Manages and suspends tenants; stored as a flag on `User`, not a tenant membership |

A user can belong to multiple tenants with a different role in each (via `TenantMembership`).
The full permission matrix is in [docs/specification.md § 3](../specification.md#3-roles-and-permissions).

---

## 5. Phases

Estimates assume 1–2 hours per day (about 10 hours per week).

### Phase 0 — Foundation (week 1)

**Goal:** an empty solution that builds, tests, and runs in CI.

- Clean up the repository: move the brand kit to `assets/brand/`; add `LICENSE` (MIT), `.gitignore`, `.gitattributes`.
- .NET 10 solution with the projects in section 10.
- `Directory.Build.props` (nullable enabled, warnings as errors) and `Directory.Packages.props` (central package versions).
- `docker-compose.yml` with SQL Server and Mailpit.
- API basics: Serilog, Problem Details, health checks, OpenAPI with Scalar and the Rendivo favicon.
- Architecture tests.
- GitHub Actions CI running build and tests (Testcontainers works on Ubuntu runners).

**Done when:** a fresh clone runs with `docker compose up` and CI passes.

### Phase 1 — Core booking MVP (7–9 weeks)

#### 1A — Tenancy and identity (~1.5 weeks) — built 2026-10-07
- `Tenant`, `User`, `TenantMembership`; platform-admin flag on `User`.
- JWT per tenant, with a "switch tenant" endpoint.
- `ITenantContext` from JWT claim or route slug.
- EF Core global query filters; every tenant-owned index starts with `TenantId`.
- Minimal onboarding: "register tenant" creates the tenant and its owner.
- Tenant isolation tests.
- Also built: the first EF Core migration (replacing #24), tenant settings, suspend and reactivate, a public
  profile at `/t/{slug}`, the command/query dispatcher with validation, and a `code` on every error response.
  Decisions #25–#36.

#### 1B — Services and schedules (~1 week) — built 2026-10-07
- `Service`, `StaffMember` (`UserId` nullable), `StaffService`, `WorkingHours`, `ScheduleException`.
- Tenant time zone stored as an IANA ID.
- Resource-based authorization: staff manage only their own time off.
- Shifts that cross midnight are out of scope.
- Also built: staff invitations, so staff can sign in (#39); tenant-scoped foreign keys (#40). Decisions #37–#44.

#### 1C — Availability (~1 week) — built 2026-10-07
- Slot calculation as a pure domain function.
- Answer Q-01 (slot interval) and Q-02 (buffer past working hours) first.
- Public lists of active services and staff under `/t/{slug}/…`, for booking pages.
- Complete SVC-002, SVC-006, SVC-007, SCH-004, and TIME-002, whose effect is on availability (#44).
- Built as planned; decisions #45–#50.
- Unit tests, including a tenant in a time zone with daylight saving time.

#### 1D — Booking, the showcase feature (~2 weeks) — built 2026-10-07 for owners and staff
- Book, cancel, reschedule; status state machine; late-cancellation flag.
- `BlockedUntilUtc` and `PriceAtBooking` snapshots.
- App lock per staff member + local date; supporting index; `RowVersion` for status changes.
- Test: 20 parallel requests for one slot, exactly one succeeds.
- Booking endpoints go under `/t/{slug}/…`, so a suspended tenant refuses them (TEN-004); add a TEN-004 booking test.
  Signed-in endpoints there check that the token names the slug's tenant (AUTH-010).
- Customer self-booking, with Q-10, Q-12, and Q-13 answered as proposed, moved to 1E (#51).
- Built: decisions #51–#57; the 20-request test and a stress run pass.

#### 1E — Customer and guest booking (~2 weeks) — built 2026-10-07
- Customer accounts at a business (Q-13) with a Customer membership; account email verification with the one-time
  code (Q-12); registered customers' bookings confirmed once verified (STS-005); self-booking under `/t/{slug}/…`
  with AUTH-010; customers and guests cancel and reschedule their own bookings.
- `Customer` (unique `(TenantId, NormalizedEmail)`), `VerificationCode` (#58).
- `Pending` booking with one-time code; `PendingExpiresAt`.
- Guest lock on `(TenantId, NormalizedEmail, local date)`, acquired before the staff lock.
- Reschedule checks the guest limit on the target day.
- Rate limiting on code sends (per email and per IP).
- `IEmailSender` sending to Mailpit locally; branded HTML email with the PNG logo and inline styles.
- Test: parallel guest bookings on the same day with different staff.
- Built: decisions #58–#66; Q-04 answered with a manage link (#60), and the § 9 values confirmed as proposed.

**Done when:** tagged `v0.1`, with a README containing the logo, the pitch, a section on the concurrency tests, and local run instructions.

> **Stop here and publish.** A finished Phase 1 is worth more than a half-built Phase 3. If the budget allows, deploy now (for example Azure Container Apps with the Azure SQL free tier) for a live link.

### Phase 2 — Reliability and events (3–4 weeks)

Built in milestones (#67): 2A outbox; 2B domain events, audit trail, and status history; 2C reminders and cleanup;
2D account linking and no-show tracking; 2E OpenTelemetry.

#### 2A — Reliable email through an outbox — built 2026-10-08
- `OutboxMessage`, saved with the change it reports and sent once it's committed, by the request and then by a
  background service on every instance (NTF-003, #68).
- Claims with `READPAST` and a lease, so instances never take the same message (CON-008, #69).
- Encrypted payloads, removed once sent (#70); retries with a doubling delay until the email is no longer useful (#71).
- Tests: a failed email is sent once the mail server is back; 30 emails, four senders at once, each sent once.

#### 2B — Domain events and appointment history — built 2026-10-08
- Domain events raised by `Appointment`, saved to the outbox with the change and who made it (#74), and handled in the
  event's tenant (#75).
- Appointment history as the first consumer, recorded once per event (HIS-001–HIS-003, #76).
- Tests: every kind of change and who made it, a change refused for an outdated version isn't recorded, an event
  delivered seven times is recorded once, and an event its request didn't send is recorded in the background.

#### 2C — Reminders and expiry — built 2026-10-08
- Events scheduled through the outbox (#79).
- Reminder emails a day before confirmed appointments, once per start time (NTF-002, #80).
- Pending bookings become `Expired` when they aren't confirmed in time, instead of a cleanup job (STS-006, #81).
- Tests: a reminder's timing and content, a moved appointment reminded once for its new time, a cancelled one not at
  all, a reminder due six times sent once; a pending booking expiring, and a confirmed one not.

#### 2D — Account linking and no-show counts — built 2026-10-08
- Linking customers to accounts per business, or at every business with `Customers:AccountLinking` (GST-011, #84, #85).
- Owners' customer list with completed appointments and no-shows (F-028, CUS-001, #86).
- The configuration reference in the specification (#87).
- Tests: linking in each mode, including a guest verified after the account and an account that is staff elsewhere;
  the counts, searching, and access.

#### 2E — OpenTelemetry — built 2026-10-10
- Traces, metrics, and logs through the OpenTelemetry SDK, exported over OTLP when an endpoint is set; the Aspire
  dashboard in Docker Compose shows them locally (F-060, #88).
- Serilog hands its events to OpenTelemetry, so logs carry their trace (#89).
- Spans for requests, commands and queries, database commands, and each outbox attempt (#90); a message sent in the
  background links back to the request that saved it (OBS-002, #91).
- Metrics for commands and queries by outcome, outbox messages and their lag, and booking lock waits (OBS-003, #92).
- No personal data in telemetry (OBS-004, #93), and `traceId` in every error response (OBS-005).
- Tests: a booking's trace from request to email, an email sent in the background linked to its request, the metrics,
  a guest's whole journey checked for personal data and secrets, and the polling and health checks left out (#94).

#### Phase 2 scope
- Domain events (`AppointmentBooked`, `AppointmentCancelled`) with the outbox pattern, sent by a hosted background service.
- Reminder emails from events.
- Cleanup job for expired `Pending` bookings (tidying only; queries already ignore them).
- Audit trail and appointment status history.
- No-show tracking per customer.
- Guest-to-registered account linking ("claim your booking history").
- OpenTelemetry.

**Done when:** a test shows events are not lost and are retried when the email provider fails.

### Phase 3 — Product polish (3–4 weeks)

Built in milestones (#95): 3A rate limits; 3B availability caching; 3C dashboard statistics; 3D deposits; 3E Azure
deployment.

#### 3A — Rate limits — built 2026-10-10
- ASP.NET Core's rate limiter, per client IP address: one limit for every endpoint that doesn't need sign-in, and a
  tighter one for signing in and creating accounts (F-061, LIM-001–LIM-003, #96).
- `RateLimited` with `Retry-After`; limits configurable under `RateLimiting`.
- Tests: the public limit shared across endpoints, the accounts limit counted apart, a refused registration creating
  nothing, and every anonymous endpoint naming a policy.

#### 3B — Availability caching — built 2026-10-10
- What availability reads is cached for a minute in `HybridCache`, and slots are worked out from it on each request
  (AVL-008, #97).
- Every save that changes what a cached copy read clears it, once committed (#98). Spans say whether the cache answered
  (`rendivo.cache.hit`).
- Tests: a repeated request answered without the database, bookings, guest bookings, reschedules to another staff
  member, cancellations, hours, time off, settings, and deactivating the service each clearing it at once, and pending
  bookings expiring while cached.

#### 3C — Dashboard statistics — built 2026-10-10
- `GET /dashboard` for owners: totals with the no-show rate and completed revenue, each date's appointments, and staff
  members by booked hours (F-025, DSH-001–DSH-003, #99).
- Tests: the counting rules, including local dates across UTC midnight; a period with completed, booked, and cancelled
  appointments, another business's not counted; the default period; the limits on a period; and staff refused.

#### 3D — Deposits — built 2026-10-10
- A deposit per service; guests' and customers' bookings wait for it as well as for their code (F-046, DEP-001, DEP-002, #101).
- Checkout through `IPaymentProvider`, with a fake provider and its checkout page (DEP-003, DEP-006, #100).
- Signed notifications, recorded once; refunds through the outbox (DEP-004, DEP-005, CON-009, #102).
- Tests: the deposit and its limits, code then payment and payment then code, a verified customer, owners' bookings,
  forged, unsigned, and old notifications, ten notifications at once, refunds on time and none when late, a payment
  after expiry refunded, and an unpaid deposit made void.

#### 3E — Azure deployment — built 2026-10-10
- `infra/main.bicep`: Azure SQL free offer and Container Apps, scaling to zero; `infra/budget.bicep` and
  `infra/setup.ps1` for the one-time setup (#103).
- `.github/workflows/deploy.yml`: image, infrastructure, migrations, and a readiness check after each green `main` (#104).
- `ForwardedHeaders:Enabled`, so limits count per visitor behind the ingress (#105).
- The runbook is [docs/deployment.md](../deployment.md). Deploying needs an Azure account first.
- Tests: rate limits per forwarded client address.

#### Phase 3 scope
- Deposits via PayMongo or Stripe test mode, with idempotent webhook handling. A booking awaiting payment reuses the `Pending` expiry mechanism.
- Availability caching with `HybridCache`, invalidated on booking changes.
- Rate limiting on all public endpoints.
- Tenant dashboard stats (bookings per day, no-show rate, busiest staff).
- Azure deployment, if not done after Phase 1.

### Phase 4 (optional) — Blazor demo client
- Brand kit as a Razor Class Library (`Rendivo.Brand`).
- `BookingDemo.razor` rebuilt against the real API: email, one-time code, `Pending`, real slots, tenant time zone.
- Status badge styles.

**Total:** about 14–18 weeks for Phases 0–2. Phases 3–4 are extra.

---

## 6. Domain rules

Summary only. The authoritative, numbered rules are in [docs/specification.md § 6](../specification.md#6-business-rules).

- An appointment must fall within the staff member's working hours and outside any schedule exception.
- No two active appointments for the same staff member may overlap, **including buffer time**.
- The staff member must offer the requested service.
- Tenant booking policies: minimum lead time, maximum booking window, cancellation deadline (late cancellations are flagged).
- Status state machine: `Pending → Confirmed`, `Confirmed → Completed | NoShow`, `Pending | Confirmed → Cancelled`.
- All times stored in UTC; working hours in the tenant's local time zone.
- Buffer and price are snapshotted on the appointment when it is booked.
- Expired `Pending` bookings are not active.

---

## 7. Guest booking and registration policy

Summary only. The authoritative rules are in [docs/specification.md § 6.7](../specification.md#67-guest-booking-gst).

- A guest is a `Customer` with a verified email and no linked `User`.
- At most `MaxGuestBookingsPerDay` active bookings per guest per tenant-local calendar day, **at the same business** (decision #5).
- "Active" = `Confirmed`, or `Pending` that has not expired.
- Rescheduling is not a new booking, but the limit is checked on the target day.
- Exceeding the limit returns `Booking.RegistrationRequired`.
- A booking is `Pending` until the emailed one-time code is verified; it expires after `PendingExpiresAt`.
- The guest-limit check runs under its own lock on `(TenantId, NormalizedEmail, local date)`, taken before the staff lock (decision #16).
- On registration, existing `Customer` records with the same verified email are linked to the new `User` (Phase 2).

---

## 8. Key technical decisions

### 8.1 Preventing double-booking
SQL Server has no exclusion constraints (unlike PostgreSQL). Options:

| Option | Pros | Cons |
|---|---|---|
| Fixed slots + unique index on `(StaffId, SlotStartUtc)` | Simple, bulletproof | Inflexible with varying service durations |
| Transactional overlap check with `UPDLOCK, HOLDLOCK` | Handles variable durations | Must be implemented carefully; needs a supporting index or it locks far more than intended |
| `sp_getapplock` per staff member + date | Easy to reason about; serializes only that staff member's bookings | Coarser locking |

**Chosen:** `sp_getapplock` (decision #8), keyed on staff member + tenant-local date, plus a separate guest lock (decision #16). Locks are always acquired in the order guest → staff.

### 8.2 Multi-tenancy
- Shared database with a `TenantId` column on every tenant-owned table.
- Tenant resolved from the JWT claim or the route slug into `ITenantContext` (decision #15).
- EF Core global query filters apply `WHERE TenantId = @current` automatically.
- Every index on tenant-owned tables starts with `TenantId`.
- Integration tests prove Tenant A can never read Tenant B's data (filters can be bypassed by `IgnoreQueryFilters()` or raw SQL).

### 8.3 Libraries and patterns
- Custom command/query dispatcher instead of MediatR.
- Manual mapping or Mapster instead of AutoMapper.
- FluentValidation for request validation.
- Serilog for structured logging, handing its events to OpenTelemetry (#89).
- OpenTelemetry for traces, metrics, and logs, exported over OTLP (#88).
- Result pattern for business failures, mapped to Problem Details.
- Resource-based authorization where access depends on the relationship to the record.
- ASP.NET Core built-in rate limiter; `HybridCache` in Phase 3.

---

## 9. Phase 1 entities

| Entity | Scope | Key fields |
|---|---|---|
| Tenant | Platform | Name, Slug (unique), TimeZoneId (IANA), Status, SuspendedAtUtc, CreatedAtUtc, and a `BookingPolicy` value object stored as LeadTimeMinutes, BookingWindowMinutes, CancellationDeadlineMinutes, MaxGuestBookingsPerDay, SlotIntervalMinutes |
| User | Global (outside tenant scope) | Email (normalized, unique), PasswordHash, IsPlatformAdmin, EmailVerifiedAtUtc (AUTH-013), CreatedAtUtc |
| TenantMembership | Tenant | TenantId, UserId, Role (Owner, Staff, Customer), CreatedAtUtc. Unique `(TenantId, UserId)`; an index on `UserId` alone serves sign-in, the one deliberate exception to "indexes start with `TenantId`". |
| StaffMember | Tenant | UserId (nullable; points at the user's membership in the tenant), DisplayName, IsActive, CreatedAtUtc |
| Service | Tenant | Name, Duration and Buffer (stored as whole minutes), Price (`decimal(10,2)`, PHP), IsActive, CreatedAtUtc |
| StaffService | Tenant | Key `(TenantId, StaffMemberId, ServiceId)`; part of the StaffMember aggregate |
| WorkingHours | Tenant | StaffMemberId, DayOfWeek, StartLocal, EndLocal (`time(0)`); part of the StaffMember aggregate |
| ScheduleException | Tenant | StaffMemberId, StartUtc, EndUtc, Reason, CreatedAtUtc |
| StaffInvitation | Tenant | StaffMemberId, CodeHash (SHA-256, unique per tenant), ExpiresAtUtc, AcceptedAtUtc (concurrency token), CreatedAtUtc |
| Customer | Tenant | UserId (nullable; points at the user's membership), Name, Email (normalized, unique per tenant), Phone, EmailVerifiedAtUtc, CreatedAtUtc |
| VerificationCode | Tenant (the business that sent it) | Email, AppointmentId or UserId (exactly one), CodeHash (salted SHA-256), RequestedFromIp, CreatedAtUtc, ExpiresAtUtc, FailedAttempts, ConsumedAtUtc, RowVersion. Indexes on email, IP address, and account don't start with `TenantId`: the send limits count across businesses. |
| Appointment | Tenant | StaffMemberId, ServiceId, CustomerId, StartUtc, EndUtc, BlockedUntilUtc, PriceAtBooking, Status, PendingExpiresAtUtc, CancelledAtUtc, IsLateCancellation, IsLateReschedule, CreatedAtUtc, ManageTokenHash, RowVersion. Clustered on `(TenantId, StaffMemberId, StartUtc)` |
| AppointmentHistoryEntry (2B) | Tenant | Id (the event's), AppointmentId, Kind, Status, StaffMemberId, StartUtc, PreviousStaffMemberId, PreviousStartUtc, IsLate, ByUserId, ByRole, OccurredAtUtc. Clustered on `(TenantId, AppointmentId, OccurredAtUtc)` |
| AppointmentReminder (2C) | Tenant | AppointmentId, StartUtc, SentAtUtc. Unique `(TenantId, AppointmentId, StartUtc)` |
| OutboxMessage (2A) | Platform (Infrastructure only) | Type, Payload (encrypted, removed once processed), CreatedAtUtc, NextAttemptAtUtc (also the lease), ExpiresAtUtc, Attempts, LastError, Status (Pending, Sent, Abandoned), ProcessedAtUtc, TraceParent (2E, the W3C trace context that saved it). Filtered index on `NextAttemptAtUtc` for pending messages. |
| Payment (3D) | Tenant | AppointmentId (unique per tenant), Amount, Status (Due, Paid, Refunding, Refunded, Void), Provider, ProviderReference, CheckoutUrl, CreatedAtUtc, PaidAtUtc, RefundedAtUtc, RowVersion. Services gained Deposit, and appointments DepositAmount, IsAwaitingCode, and IsAwaitingDeposit. |

A guest is a `Customer` with `UserId = null`. Unique index on `Customer (TenantId, NormalizedEmail)`.
Index on `Appointment (TenantId, StaffMemberId, StartUtc)`.

Built so far: Tenant, User, and TenantMembership (1A), in migration `InitialCreate`; Service, StaffMember, StaffService,
WorkingHours, ScheduleException, and StaffInvitation (1B), in migration `ServicesAndStaff`; the slot interval (1C), in
`SlotInterval`; Customer and Appointment (1D), in `Appointments`; VerificationCode, the manage link, and account email
verification (1E), in `CustomerBooking`; OutboxMessage (2A), in `Outbox`; AppointmentHistoryEntry (2B), in
`AppointmentHistory`; AppointmentReminder and the `Expired` status (2C), in `RemindersAndExpiry`; the cross-business customer email index
(2D), in `CustomerLinking`; the outbox message's trace context (2E), in `OutboxTraceContext`; deposits and payments (3D), in `Deposits`. IDs are version 7 GUIDs
(#31), and references between tenant-owned tables include `TenantId` (#40).

---

## 10. Solution structure

```
src/
  Rendivo.Domain          → entities, value objects, domain events, rules (no dependencies)
  Rendivo.Application     → commands/queries, validators, interfaces, DTOs
  Rendivo.Infrastructure  → EF Core, SQL Server, email, background jobs
  Rendivo.Api             → endpoints, auth, middleware, OpenAPI
tests/
  Rendivo.Domain.UnitTests
  Rendivo.Application.UnitTests
  Rendivo.Api.IntegrationTests   → WebApplicationFactory + Testcontainers (SQL Server)
  Rendivo.ArchitectureTests      → enforce layer dependency rules (NetArchTest)
docs/
  specification.md               → source of truth for rules, permissions, settings, error codes
  planning/                      → this file
assets/
  brand/                         → brand kit (moved from the repo root in Phase 0)
```

Dependency rule: Domain ← Application ← Infrastructure / Api. Domain references nothing.
No `.csproj` or `Directory.Build.props` may sit where it would pick up the brand kit's `.cs` files.

---

## 11. Testing strategy

- **Unit tests:** domain rules, state machine transitions, availability computation (including DST), guest-limit policy.
- **Integration tests:** real SQL Server via Testcontainers, using `WebApplicationFactory`. On a machine without
  Docker, `RENDIVO_TEST_SQL_SERVER` points them at another server, such as LocalDB (#35).
- **Concurrency tests:** parallel bookings for the same slot; parallel guest bookings on the same day with different staff.
- **Tenant isolation tests:** Tenant A cannot read or modify Tenant B's data.
- **Architecture tests:** enforce Clean Architecture layer boundaries.
- **Traceability:** tests that verify a rule carry its ID, e.g. `[Trait("Rule", "BKG-002")]`, so a rule ID can be searched across the specification, code, and tests.

---

## 12. Tooling and prerequisites

- .NET 10 SDK
- IDE: Visual Studio 2022/2026, JetBrains Rider, or VS Code with C# Dev Kit
- SQL Server in Docker (preferred) or SQL Server Developer Edition
- SSMS or the MSSQL extension for VS Code
- Docker Desktop
- Git + GitHub account
- API testing: Postman, Bruno, or `.http` files

---

## 13. Next steps

1. ~~Resolve the open question on guest-limit scope.~~ Done — same business only.
2. ~~Choose the .NET version.~~ Done — .NET 10 LTS.
3. Phase 0: repository cleanup, solution scaffold, Docker, CI. Built 2026-09-28; merged in pull requests #1 and #2.
4. Design the detailed Phase 1 database schema and domain model. Done for 1A (section 9); each milestone extends it.
5. Milestones 1A → 1E, updating `docs/specification.md` with each one. Built 2026-10-07: Phase 1 is complete.
   Before tagging `v0.1`, check the Docker Compose run end to end (Mailpit shows the emails) and that CI passes.
6. Resolve the open questions in `docs/specification.md § 11` as the relevant milestone starts.
7. Publish Phase 1 ("Stop here and publish" above), then Phase 2. Milestone 2A (the outbox, NTF-003) was built
   2026-10-08, followed the same day by 2B (domain events and appointment history), 2C (reminders and expiry), and 2D
   (account linking and no-show counts), and on 2026-10-10 by 2E (OpenTelemetry), which completes Phase 2.
8. ~~Before Phase 3, merge the Phase 2 branches, check the Docker Compose run end to end, and tag the release.~~ Done
   2026-10-10: pull requests #7 and #8, tag `v0.2`. CI's Compose smoke test now books as a guest and waits for the
   email in Mailpit, and checks the Aspire dashboard is up.
9. Phase 3 in milestones (#95). 3A (rate limits), 3B (availability caching), 3C (dashboard statistics), 3D (deposits, with a
   fake payment provider), and 3E (Azure deployment) built 2026-10-10. To go live: create the Azure account and follow
   docs/deployment.md § 2. Choose the real payment provider (Q-14) before taking real money. Then tag Phase 3.

---

## Appendix A — Portfolio guidance (earlier in the thread)

- **Where it lives:** GitHub is the real portfolio (pin 4–6 best repos, add a profile README). Optionally a simple personal site, e.g. built with Blazor and hosted on GitHub Pages or Azure Static Web Apps.
- **Quality over quantity:** 2–3 strong, finished projects beat many tutorial clones.
- **Each README should include:** what it does and why, screenshots or a live demo link, tech stack and key architectural decisions, how to run locally (ideally `docker compose up`), and what you would improve next.
- **Show modern .NET:** recent LTS, dependency injection, correct async/await, minimal APIs, EF Core migrations, health checks, options pattern, records, pattern matching, nullable reference types.
- **Observability and DevOps:** Serilog, health checks, OpenTelemetry, Dockerfile, GitHub Actions CI, Azure deployment.
- **Extra signals:** blog posts, open-source contributions, Microsoft certification such as AZ-204.
- **Suggested .NET-focused project set:** Clean Architecture API (this project) as the foundation, plus a microservices or worker-service project for depth, plus a Blazor app or NuGet package for range.
- **README framing tip:** present the project like a product — name, one-line pitch, customer-facing feature list, then the technical architecture.

## Appendix B — Alternatives considered

### Employee service system (HRIS)
Considered as a multi-tenant HR and payroll platform for Philippine SMEs with four roles: Employee, Manager, HR, Payroll.

- **Strengths:** real SaaS category (e.g. BambooHR, Sprout Solutions), rich workflows (leave accrual, multi-level approvals), relationship-based permissions, separation of duties (HR vs Payroll), local domain knowledge (SSS, PhilHealth, Pag-IBIG, withholding tax, 13th month pay).
- **Risks:** very large scope; can look like CRUD if workflows aren't the focus; payroll is complex.
- **Suggested phasing if revisited:** (1) employee records, org structure, leave with two-level approval; (2) attendance, notifications, audit logs; (3) payroll with PH contributions and payslip PDFs.
- **Why booking SaaS was chosen:** sharper engineering problems (concurrency on shared slots, time zones, availability computation) in a smaller, more finishable scope.

### Other domains
- **Inventory and sales:** solid second choice (stock reservation concurrency, reporting) but reads as an internal business system unless made multi-tenant.
- **School enrollment:** tends to read as a school or internal project; less relevant to product companies.

## Appendix C — Superseded ideas

- **.NET 8 LTS** (decision #12): rejected because support ends 10 Nov 2026.
- **Cross-business guest limit, option (b)** (decision #5): rejected for privacy and because it breaks tenant scoping.
- **One shared lock for double-booking and the guest limit** (original section 7): the staff lock does not serialize guest bookings with different staff members; replaced by decision #16.
- **Original phasing** (three phases, Phase 1 at 4–6 weeks): replaced by Phase 0–4 with Phase 1 milestones. Email sending, pending expiry, and code-send rate limiting moved into Phase 1; CI and architecture tests moved into Phase 0.
- **Logo file `rendivo-logo.png`:** replaced by the brand kit's SVG and PNG files.
