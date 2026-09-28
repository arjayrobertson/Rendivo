# Rendivo Specification

The source of truth for how Rendivo behaves: roles and permissions, tenant settings, features, business rules,
error codes, defaults, and open questions.

- **Use it to settle bugs and confusion.** If the code and this document disagree, one of them is wrong. Decide which, then fix it in the same change.
- **Use it to write guides.** Section 1.4 maps each audience to the sections their guide is built from.
- **Why decisions were made** is recorded in [planning/rendivo-planning-thread.md](planning/rendivo-planning-thread.md). This document only says *what* the system does.

**Last updated:** 2026-09-28 · **Implemented through:** Phase 0 (foundation only; no business rules implemented yet)

---

## Contents

1. [About this document](#1-about-this-document)
2. [Glossary](#2-glossary)
3. [Roles and permissions](#3-roles-and-permissions)
4. [Tenant settings](#4-tenant-settings)
5. [Features](#5-features)
6. [Business rules](#6-business-rules)
7. [Concurrency guarantees](#7-concurrency-guarantees)
8. [Error codes](#8-error-codes)
9. [System defaults and limits](#9-system-defaults-and-limits)
10. [Out of scope and known limitations](#10-out-of-scope-and-known-limitations)
11. [Open questions](#11-open-questions)
12. [Change log](#12-change-log)

---

## 1. About this document

### 1.1 Status values

Every feature and rule has a status. Only **Implemented** items describe what the running system does today.

| Status | Meaning |
|---|---|
| Planned | Agreed, not built yet |
| In progress | Being built on a branch |
| Implemented | Built, merged, and covered by a test |
| Changed | Behavior was revised; the change log says what and when |
| Removed | No longer applies; kept so old references still resolve |

Values marked **(proposed)** are defaults suggested during planning. They must be confirmed when the milestone starts; confirming one removes the marker and adds a change log entry.

### 1.2 IDs

Every rule has a stable ID: `AREA-NNN`, for example `BKG-004`. Features use `F-NNN`. IDs are never reused or renumbered. A removed rule keeps its ID with status **Removed**.

The same ID appears in three places, so searching for it finds everything related:

- this document
- the code that enforces it, in a comment only where the link is not obvious
- the tests that verify it: `[Trait("Rule", "BKG-004")]`

### 1.3 How to update this document

Update it **in the same commit or pull request as the code change**, never afterwards.

1. **New or changed behavior:** add or edit the rule, and set its status.
2. **Implemented:** set the status to Implemented only when a test with the rule's trait exists.
3. **Resolved open question:** move the answer into the relevant rule, and mark the question Resolved in § 11.
4. **New error code or setting:** add it to § 8 or § 4.
5. **Always:** add a line to the change log in § 12, and update **Last updated** and **Implemented through** at the top.

### 1.4 Building guides from this document

| Guide | Audience | Build from |
|---|---|---|
| Customer guide | People booking appointments, guests and registered | § 5 (Customer features), § 6.6, § 6.7, § 6.8, and the *User message* column of § 8 |
| Staff guide | Staff members | § 3, § 5 (Staff features), § 6.4, § 6.8 |
| Owner / admin guide | Business owners and admins | § 3, § 4, § 5 (Owner features), § 6.3–§ 6.8 |
| Platform admin guide | Rendivo operators | § 5 (Platform features), § 6.1, § 6.2 |
| Developer onboarding | New contributors | Whole document, plus the planning thread |

Guides only describe items with status **Implemented**.

---

## 2. Glossary

| Term | Meaning |
|---|---|
| Tenant | One business using Rendivo (a clinic, salon, dental office). All its data is isolated from other tenants. |
| Slug | The tenant's short public name used in URLs, e.g. `/t/smile-dental/...`. |
| Owner | A user who runs a tenant and can change its settings. Also called *Admin*. |
| Staff member | A person who performs services and has a schedule. May or may not have a login. |
| Customer | A person who books appointments at a tenant. Either a guest or registered. |
| Guest | A customer with a verified email and no Rendivo account. |
| Registered customer | A customer linked to a Rendivo user account. |
| Service | Something a tenant offers, with a duration, buffer time, and price. |
| Buffer time | Time blocked *after* a service before the staff member's next appointment (cleanup, notes). |
| Working hours | A staff member's regular weekly hours, in the tenant's local time. |
| Schedule exception | A period when a staff member is unavailable (time off, holiday). |
| Slot | A start time at which a service can be booked with a staff member. |
| Appointment | A booking of one service with one staff member for one customer. |
| Active appointment | `Confirmed`, or `Pending` that has not expired. Only active appointments block time and count toward limits. |
| Local date | A calendar date in the tenant's time zone. |
| Lead time | The minimum time between now and an appointment's start. |
| Booking window | The furthest ahead an appointment can be booked. |
| Cancellation deadline | How long before the start a cancellation is still on time. Later cancellations are *late*. |
| One-time code | A short code emailed to a guest to verify their email before a booking is confirmed. |

---

## 3. Roles and permissions

### 3.1 Roles

| Role | Scope | Assigned by |
|---|---|---|
| Owner | One tenant | Created when the tenant registers; further owners assigned by an owner (proposed) |
| Staff | One tenant, own schedule | Owner |
| Customer | Own bookings at one tenant | Self (booking or registering) |
| Platform admin | All tenants | Rendivo operators only; a flag on the user, not a tenant role |

A user can belong to several tenants with a different role in each. A signed-in user acts in one tenant at a time; switching tenant issues a new token (`AUTH-003`).

### 3.2 Permission matrix

✅ allowed · 🔸 own records only · ❌ not allowed · ❓ open question

| Action | Owner | Staff | Customer | Guest | Platform admin |
|---|---|---|---|---|---|
| Change tenant settings (§ 4) | ✅ | ❌ | ❌ | ❌ | ❌ |
| Create, edit, deactivate services | ✅ | ❌ | ❌ | ❌ | ❌ |
| Add, edit, deactivate staff | ✅ | ❌ | ❌ | ❌ | ❌ |
| Assign services to staff | ✅ | ❌ | ❌ | ❌ | ❌ |
| Set working hours | ✅ | ❓ Q-07 | ❌ | ❌ | ❌ |
| Add time off (schedule exceptions) | ✅ | 🔸 | ❌ | ❌ | ❌ |
| View all tenant appointments | ✅ | ❌ | ❌ | ❌ | ❌ |
| View appointments | ✅ | 🔸 | 🔸 | 🔸 via link ❓ Q-04 | ❌ |
| View available slots | ✅ | ✅ | ✅ | ✅ | ❌ |
| Book an appointment for themselves | — | — | ✅ | ✅ within limit | ❌ |
| Book on behalf of a customer | ❓ Q-06 | ❓ Q-06 | ❌ | ❌ | ❌ |
| Reschedule | ✅ | ❓ Q-05 | 🔸 | 🔸 via link ❓ Q-04 | ❌ |
| Cancel | ✅ | ❓ Q-05 | 🔸 | 🔸 via link ❓ Q-04 | ❌ |
| Mark Completed / No-show | ✅ | 🔸 | ❌ | ❌ | ❌ |
| Suspend or reactivate a tenant | ❌ | ❌ | ❌ | ❌ | ✅ |

Platform admins cannot read or change a tenant's appointments or customers through the normal API (`TEN-005`).

---

## 4. Tenant settings

Set by an owner. Changes apply to new bookings and changes made afterwards; existing appointments are not re-checked.

| Setting | Type | Default | Allowed values | Rules |
|---|---|---|---|---|
| `Name` | text | — (required) | 1–100 characters (proposed) | — |
| `Slug` | text | from name | lowercase letters, digits, hyphens; unique across Rendivo | `TEN-002` |
| `TimeZoneId` | IANA time zone | `Asia/Manila` (proposed) | any IANA ID supported by .NET | `TIME-002` |
| `LeadTime` | duration | 2 hours | 0 to 30 days (proposed) | `BKG-005` |
| `BookingWindow` | duration | 60 days | 1 to 365 days (proposed) | `BKG-006` |
| `CancellationDeadline` | duration | 24 hours (proposed) | 0 to 30 days (proposed) | `BKG-010` |
| `MaxGuestBookingsPerDay` | integer | 1 | 0 to 10 (proposed); 0 disables guest booking | `GST-003`, `GST-004` |
| `SlotInterval` | duration | 15 minutes (proposed) | ❓ Q-01 | `AVL-004` |

---

## 5. Features

| ID | Feature | For | Phase | Status | Rules |
|---|---|---|---|---|---|
| **Platform** | | | | | |
| F-001 | Register a new business (creates tenant and owner) | Public | 1A | Planned | `TEN-001`, `TEN-002` |
| F-002 | Suspend and reactivate tenants | Platform admin | 1A | Planned | `TEN-004` |
| **Identity** | | | | | |
| F-010 | Sign in and receive a tenant-scoped token | All users | 1A | Planned | `AUTH-001`–`AUTH-003` |
| F-011 | Switch between tenants | Users in several tenants | 1A | Planned | `AUTH-003` |
| **Owner** | | | | | |
| F-020 | Manage tenant settings | Owner | 1A | Planned | § 4 |
| F-021 | Manage services | Owner | 1B | Planned | `SVC-001`–`SVC-004` |
| F-022 | Manage staff and the services they offer | Owner | 1B | Planned | `SVC-005`–`SVC-007` |
| F-023 | Set staff working hours | Owner | 1B | Planned | `SCH-001`–`SCH-003` |
| F-024 | View all appointments | Owner | 1D | Planned | — |
| F-025 | Dashboard statistics | Owner | 3 | Planned | — |
| **Staff** | | | | | |
| F-030 | Add and remove own time off | Staff | 1B | Planned | `SCH-004`, `SCH-005` |
| F-031 | View own appointments | Staff | 1D | Planned | — |
| F-032 | Mark appointments Completed or No-show | Staff, Owner | 1D | Planned | `STS-001`–`STS-004` |
| **Customer** | | | | | |
| F-040 | View available slots | Everyone | 1C | Planned | `AVL-001`–`AVL-007` |
| F-041 | Book an appointment | Customer, Guest | 1D | Planned | `BKG-001`–`BKG-009` |
| F-042 | Reschedule an appointment | Customer, Guest, Owner | 1D | Planned | `BKG-011`–`BKG-013` |
| F-043 | Cancel an appointment | Customer, Guest, Owner | 1D | Planned | `BKG-010`, `STS-001` |
| F-044 | Book as a guest with email verification | Guest | 1E | Planned | `GST-001`–`GST-010` |
| F-045 | Link guest bookings to a new account | Customer | 2 | Planned | `GST-011` |
| F-046 | Pay a deposit | Customer, Guest | 3 | Planned | — |
| **Notifications** | | | | | |
| F-050 | Verification code email | Guest | 1E | Planned | `NTF-001` |
| F-051 | Reminder emails | Customer, Guest | 2 | Planned | `NTF-002` |

---

## 6. Business rules

### 6.1 Tenancy (TEN)

| ID | Rule | Phase | Status |
|---|---|---|---|
| TEN-001 | Registering a business creates a tenant and makes the registering user its owner. | 1A | Planned |
| TEN-002 | A tenant's slug is unique across Rendivo and is used in public URLs. | 1A | Planned |
| TEN-003 | Every tenant-owned record has a `TenantId`. Every query on tenant-owned data is limited to the current tenant. | 1A | Planned |
| TEN-004 | A suspended tenant cannot receive new bookings, and its public endpoints return `Tenant.Suspended`. Existing data is kept. | 1A | Planned |
| TEN-005 | No user, including a platform admin, can read or change another tenant's data through the API. | 1A | Planned |
| TEN-006 | A request for an unknown slug returns `Tenant.NotFound`. | 1A | Planned |

### 6.2 Identity and access (AUTH)

| ID | Rule | Phase | Status |
|---|---|---|---|
| AUTH-001 | User accounts are global; a user can hold memberships in several tenants with a different role in each. | 1A | Planned |
| AUTH-002 | A signed-in user's token names exactly one tenant and their role in it. | 1A | Planned |
| AUTH-003 | Switching tenant issues a new token; it is only allowed for tenants the user is a member of. | 1A | Planned |
| AUTH-004 | Public and guest endpoints identify the tenant by the slug in the URL (`/t/{slug}/…`). | 1A | Planned |
| AUTH-005 | Where access depends on ownership (for example a staff member's own time off), it is checked against the record, not only the role. | 1B | Planned |
| AUTH-006 | Emails are compared after trimming and lowercasing. | 1A | Planned |

### 6.3 Services and staff (SVC)

| ID | Rule | Phase | Status |
|---|---|---|---|
| SVC-001 | A service has a name, a duration greater than zero, a buffer of zero or more, and a price of zero or more (in PHP). | 1B | Planned |
| SVC-002 | An inactive service cannot be booked and is not shown in availability. | 1B | Planned |
| SVC-003 | Changing a service's duration, buffer, or price does not change existing appointments (see `BKG-008`). | 1B | Planned |
| SVC-004 | Services are deactivated, not deleted, once they have appointments. | 1B | Planned |
| SVC-005 | A staff member may exist without a user account. | 1B | Planned |
| SVC-006 | A staff member can only be booked for services assigned to them. | 1B | Planned |
| SVC-007 | An inactive staff member cannot be booked and is not shown in availability. What happens to their future appointments is ❓ Q-08. | 1B | Planned |

### 6.4 Schedules (SCH)

| ID | Rule | Phase | Status |
|---|---|---|---|
| SCH-001 | Working hours are set per staff member per day of week, as local start and end times. | 1B | Planned |
| SCH-002 | A day may have several ranges (for example a lunch break between them); ranges on the same day must not overlap. | 1B | Planned |
| SCH-003 | A range must end after it starts on the same day. Ranges crossing midnight are not supported. | 1B | Planned |
| SCH-004 | A schedule exception blocks the staff member for its whole period, which may span several days. | 1B | Planned |
| SCH-005 | Adding a schedule exception does not cancel appointments already inside it; the response lists them so they can be handled (proposed). | 1B | Planned |

### 6.5 Availability (AVL)

| ID | Rule | Phase | Status |
|---|---|---|---|
| AVL-001 | Availability is requested for one service, one staff member, and one local date. | 1C | Planned |
| AVL-002 | A slot is offered only if the service's full duration fits inside one working-hours range. Whether buffer may extend past the range is ❓ Q-02. | 1C | Planned |
| AVL-003 | A slot is not offered if the appointment plus buffer would overlap a schedule exception or another active appointment for that staff member. | 1C | Planned |
| AVL-004 | Slots start at multiples of `SlotInterval` from the start of each working-hours range. | 1C | Planned |
| AVL-005 | Slots that start sooner than `LeadTime` from now, or later than `BookingWindow` from now, are not offered. | 1C | Planned |
| AVL-006 | Slots are returned in UTC together with the tenant's time zone ID. | 1C | Planned |
| AVL-007 | Availability is a snapshot. A slot shown as free can still be taken before booking; the booking itself is the final check (`BKG-009`). | 1C | Planned |

### 6.6 Booking and changes (BKG)

| ID | Rule | Phase | Status |
|---|---|---|---|
| BKG-001 | An appointment must fall within the staff member's working hours (`AVL-002`). | 1D | Planned |
| BKG-002 | Two active appointments for the same staff member may not overlap. Each appointment occupies `[StartUtc, BlockedUntilUtc)`; an appointment may start exactly when the previous one's buffer ends. | 1D | Planned |
| BKG-003 | An appointment may not overlap a schedule exception for its staff member. | 1D | Planned |
| BKG-004 | The staff member must offer the service (`SVC-006`), and both must be active. | 1D | Planned |
| BKG-005 | An appointment must start at least `LeadTime` from now. | 1D | Planned |
| BKG-006 | An appointment must start no later than `BookingWindow` from now. | 1D | Planned |
| BKG-007 | The requested start must be a slot the availability rules would offer (`AVL-002`–`AVL-005`). | 1D | Planned |
| BKG-008 | When booked, the appointment stores `EndUtc` (start + duration), `BlockedUntilUtc` (end + buffer), and `PriceAtBooking`. | 1D | Planned |
| BKG-009 | All checks above run inside one transaction under the locks in § 7. If the slot was taken in the meantime, the request fails with `Booking.SlotUnavailable`. | 1D | Planned |
| BKG-010 | A cancellation made less than `CancellationDeadline` before the start is allowed but flagged as late (`IsLateCancellation`). | 1D | Planned |
| BKG-011 | Rescheduling moves the same appointment to a new start (and optionally a new staff member); it keeps its ID and history. | 1D | Planned |
| BKG-012 | A rescheduled appointment must pass every booking rule (`BKG-001`–`BKG-009`) for its new time, ignoring its own old time. | 1D | Planned |
| BKG-013 | Only `Pending` or `Confirmed` appointments can be rescheduled. Whether the cancellation deadline also limits rescheduling is ❓ Q-03. | 1D | Planned |

### 6.7 Guest booking (GST)

| ID | Rule | Phase | Status |
|---|---|---|---|
| GST-001 | A guest books with a name, email, and phone number. The email is normalized (`AUTH-006`). | 1E | Planned |
| GST-002 | A guest booking is created as `Pending` with `PendingExpiresAt` set (§ 9), and a one-time code is emailed to the guest. | 1E | Planned |
| GST-003 | A guest may hold at most `MaxGuestBookingsPerDay` active appointments per local date **at the same tenant**. Bookings at other tenants do not count. | 1E | Planned |
| GST-004 | If `MaxGuestBookingsPerDay` is 0, guest booking is disabled and requests return `Booking.GuestBookingDisabled`. | 1E | Planned |
| GST-005 | Exceeding the limit returns `Booking.RegistrationRequired`, so the client can prompt the guest to register. | 1E | Planned |
| GST-006 | Rescheduling is not a new booking, but the limit is checked for the local date the appointment moves to. | 1E | Planned |
| GST-007 | Entering the correct code before it expires changes the booking to `Confirmed` and sets the customer's `EmailVerifiedAt`. | 1E | Planned |
| GST-008 | Codes are stored hashed. A code can be used once, expires after the code lifetime (§ 9), and is locked after the maximum number of wrong attempts. | 1E | Planned |
| GST-009 | A `Pending` booking past `PendingExpiresAt` is no longer active: it frees its slot and stops counting toward the guest limit. Verifying it afterwards returns `Guest.BookingExpired`. | 1E | Planned |
| GST-010 | Sending codes is rate-limited per email and per IP address (§ 9). | 1E | Planned |
| GST-011 | When a guest registers, customer records at any tenant with the same verified email are linked to the new account, keeping their booking history. | 2 | Planned |

### 6.8 Appointment status (STS)

| ID | Rule | Phase | Status |
|---|---|---|---|
| STS-001 | Allowed transitions are exactly those in the table below; any other returns `Appointment.InvalidStatusTransition`. | 1D | Planned |
| STS-002 | `Completed`, `NoShow`, and `Cancelled` are final. | 1D | Planned |
| STS-003 | Whether `Completed` and `NoShow` can be set before the appointment's start time is ❓ Q-09. | 1D | Planned |
| STS-004 | A status change based on an outdated copy of the appointment fails with `Appointment.ConcurrencyConflict` (`RowVersion`). | 1D | Planned |
| STS-005 | Whether a registered customer's booking starts as `Confirmed` or `Pending` is ❓ Q-10. | 1D | Planned |

| From | To | Who | Condition |
|---|---|---|---|
| Pending | Confirmed | System | Guest enters the correct code in time (`GST-007`) |
| Pending | Cancelled | Customer, guest, owner | — |
| Confirmed | Cancelled | Customer, guest, owner | Late if after the deadline (`BKG-010`) |
| Confirmed | Completed | Staff (own), owner | See Q-09 |
| Confirmed | NoShow | Staff (own), owner | See Q-09 |

### 6.9 Time (TIME)

| ID | Rule | Phase | Status |
|---|---|---|---|
| TIME-001 | All instants are stored and returned in UTC. | 1A | Planned |
| TIME-002 | Each tenant has one IANA time zone. Working hours, "today", local dates, and the guest limit's "same day" use it. | 1B | Planned |
| TIME-003 | On days with a daylight saving change, local times that do not exist are skipped, and local times that occur twice are offered once (the first occurrence). | 1C | Planned |

### 6.10 Notifications (NTF)

| ID | Rule | Phase | Status |
|---|---|---|---|
| NTF-001 | The verification email contains the code, its expiry time in the tenant's local time, the booking details, and the Rendivo logo. | 1E | Planned |
| NTF-002 | Reminder emails are sent before confirmed appointments; timing to be defined in Phase 2. | 2 | Planned |
| NTF-003 | From Phase 2, emails are sent through the outbox: a failed send is retried and never lost. | 2 | Planned |

---

## 7. Concurrency guarantees

These are the promises the system makes when requests happen at the same time. Each one has a concurrency test.

| ID | Guarantee | How | Phase | Status |
|---|---|---|---|---|
| CON-001 | Of any number of simultaneous bookings that would overlap for one staff member, at most one succeeds. | App lock on `(TenantId, StaffMemberId, local date)` held for the booking transaction | 1D | Planned |
| CON-002 | Simultaneous guest bookings cannot together exceed `MaxGuestBookingsPerDay`, even with different staff members. | App lock on `(TenantId, NormalizedEmail, local date)` | 1E | Planned |
| CON-003 | Locks are always acquired in the order guest → staff, and for reschedules in ascending key order, so requests cannot deadlock each other. | Lock ordering | 1D | Planned |
| CON-004 | Two conflicting status changes on the same appointment cannot both succeed. | `RowVersion` | 1D | Planned |

---

## 8. Error codes

Returned as RFC 7807 Problem Details with the code in the `code` extension. Clients should use the **code**, not the HTTP status or the message, to decide what to do. *User message* is suggested wording for clients and guides.

| Code | HTTP | When | User message | Rule |
|---|---|---|---|---|
| `Tenant.NotFound` | 404 | Unknown slug | "We couldn't find this business." | TEN-006 |
| `Tenant.Suspended` | 403 | Tenant is suspended | "This business isn't taking bookings right now." | TEN-004 |
| `Booking.SlotUnavailable` | 409 | Slot overlaps an active appointment or was just taken | "That time was just booked. Please pick another." | BKG-002, BKG-009 |
| `Booking.OutsideWorkingHours` | 422 | Not within working hours | "That time isn't available." | BKG-001 |
| `Booking.StaffUnavailable` | 422 | Overlaps time off | "That staff member is away at that time." | BKG-003 |
| `Booking.ServiceNotOffered` | 422 | Staff member doesn't offer the service, or either is inactive | "This service isn't available with that staff member." | BKG-004 |
| `Booking.LeadTimeNotMet` | 422 | Too soon | "Bookings must be made at least {LeadTime} ahead." | BKG-005 |
| `Booking.OutsideBookingWindow` | 422 | Too far ahead | "Bookings can be made up to {BookingWindow} ahead." | BKG-006 |
| `Booking.InvalidSlot` | 422 | Start isn't an offered slot | "Please choose one of the available times." | BKG-007 |
| `Booking.RegistrationRequired` | 422 | Guest limit reached | "Create a free account to make more bookings on this day." | GST-005 |
| `Booking.GuestBookingDisabled` | 422 | Guest booking turned off | "Please sign in or create an account to book." | GST-004 |
| `Appointment.NotFound` | 404 | Unknown or not visible to the caller | "We couldn't find this appointment." | — |
| `Appointment.InvalidStatusTransition` | 409 | Transition not allowed | "This appointment can't be changed that way." | STS-001 |
| `Appointment.ConcurrencyConflict` | 409 | Changed by someone else meanwhile | "This appointment was just updated. Please reload." | STS-004 |
| `Guest.CodeInvalid` | 422 | Wrong code | "That code isn't right. Please try again." | GST-008 |
| `Guest.CodeExpired` | 422 | Code past its lifetime | "That code has expired. We can send a new one." | GST-008 |
| `Guest.TooManyAttempts` | 429 | Too many wrong codes | "Too many attempts. Please request a new code." | GST-008 |
| `Guest.BookingExpired` | 410 | Pending booking expired before verification | "This booking expired. Please book again." | GST-009 |
| `RateLimited` | 429 | Too many requests | "Please wait a moment and try again." | GST-010 |
| `Validation` | 400 | Request fails validation; field errors in `errors` | Field-specific | — |

---

## 9. System defaults and limits

Values not set per tenant. All are **(proposed)** until confirmed in the listed milestone.

| Setting | Value | Confirm in | Rule |
|---|---|---|---|
| Pending booking lifetime (`PendingExpiresAt`) | 15 minutes | 1E | GST-002, GST-009 |
| One-time code length | 6 digits | 1E | GST-008 |
| One-time code lifetime | 10 minutes (must not exceed the pending lifetime) | 1E | GST-008 |
| Wrong code attempts before lock | 5 | 1E | GST-008 |
| Code sends per email | 3 per 15 minutes | 1E | GST-010 |
| Code sends per IP address | 10 per 15 minutes | 1E | GST-010 |
| Currency | PHP | 1B | SVC-001 |

---

## 10. Out of scope and known limitations

- Shifts that cross midnight (`SCH-003`).
- Appointments with more than one staff member or more than one service.
- Recurring appointments.
- Resources other than staff (rooms, chairs, equipment).
- Guest limits across different businesses (decided: same business only).
- The guest limit is a policy, not a security control: a person can use a different email address.
- Multiple currencies.

---

## 11. Open questions

Each question names the milestone where it must be answered. When resolved, record the answer in the rule and mark it Resolved here.

| ID | Question | Proposed answer | Decide by | Status |
|---|---|---|---|---|
| Q-01 | What is the slot interval, and is it set per tenant or per service? | Per tenant, default 15 minutes | 1C | Open |
| Q-02 | May buffer time extend past the end of working hours? | Yes; only the service itself must fit | 1C | Open |
| Q-03 | Does the cancellation deadline also restrict rescheduling? | Allowed but flagged late, like cancellation | 1D | Open |
| Q-04 | How do guests, who have no login, view, reschedule, or cancel a booking? | A signed link in the confirmation email | 1E | Open |
| Q-05 | Can staff cancel or reschedule their own appointments, or only owners? | Owners only in Phase 1 | 1D | Open |
| Q-06 | Can owners or staff book on behalf of a customer (walk-ins, phone bookings)? | Owners yes, without email verification; staff no | 1D | Open |
| Q-07 | Can staff edit their own working hours, or only time off? | Time off only; owners set working hours | 1B | Open |
| Q-08 | What happens to future appointments when a staff member or service is deactivated? | Deactivation is blocked while future active appointments exist | 1B | Open |
| Q-09 | Can Completed or No-show be set before the appointment starts? | No: Completed and No-show only after `StartUtc` | 1D | Open |
| Q-10 | Do registered customers' bookings start as `Confirmed` or `Pending`? | `Confirmed`, since their email is already verified | 1D | Open |
| Q-11 | Is there a *Manager* role between Owner and Staff (for example, manages schedules but not settings or prices)? | Not in Phase 1; revisit after Phase 1 | 1A | Open |

---

## 12. Change log

Newest first. One line per change, naming the rule, feature, or question IDs.

| Date | Change |
|---|---|
| 2026-09-28 | Phase 0 fix: in Development, the API creates its database at startup if it is missing (until EF Core migrations in 1A), so `/health/ready` is healthy against a fresh SQL Server. No rules, features, settings, or error codes changed status. |
| 2026-09-28 | Phase 0: API foundation added (Problem Details for errors, `/health/live` and `/health/ready`, OpenAPI with Scalar). No rules, features, settings, or error codes changed status. |
| 2026-09-28 | Document created from the planning thread. All features and rules are Planned. Open questions Q-01 to Q-11 recorded. |
