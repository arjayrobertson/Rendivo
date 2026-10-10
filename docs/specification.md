# Rendivo Specification

The source of truth for how Rendivo behaves: roles and permissions, tenant settings, features, business rules,
error codes, defaults, and open questions.

- **Use it to settle bugs and confusion.** If the code and this document disagree, one of them is wrong. Decide which, then fix it in the same change.
- **Use it to write guides.** Section 1.4 maps each audience to the sections their guide is built from.
- **Why decisions were made** is recorded in [planning/rendivo-planning-thread.md](planning/rendivo-planning-thread.md). This document only says *what* the system does.

**Last updated:** 2026-10-10 · **Implemented through:** Milestone 3E (Azure deployment): Phases 1 and 2 are complete, Phase 3 is under way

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

Tests of a feature as a whole may also carry its ID: `[Trait("Feature", "F-020")]`.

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
| Customer guide | People booking appointments, guests and registered | § 5 (Customer features), § 6.6, § 6.7, § 6.8, § 6.16, and the *User message* column of § 8 |
| Staff guide | Staff members | § 3, § 5 (Staff features), § 6.4, § 6.8, § 6.11 |
| Owner / admin guide | Business owners and admins | § 3, § 4, § 5 (Owner features), § 6.3–§ 6.8, § 6.11, § 6.12, § 6.15, § 6.16 |
| Platform admin guide | Rendivo operators | § 5 (Platform and Operations features), § 6.1, § 6.2, § 6.13, § 6.14, § 9.2 |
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
| Appointment history | The record of every change to an appointment: what changed, when, and who made it. |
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
| One-time code | A six-digit code emailed to prove someone receives mail at an address: a guest's, before their booking is confirmed, or an account's. |
| Manage link | The link in a booking's confirmation email. It carries a secret that lets whoever has it see, cancel, or reschedule that booking without signing in. |
| Account | A Rendivo user: an email and password. Accounts are global; one account can belong to several tenants. |
| Membership | An account's role (Owner, Staff, or Customer) in one tenant. |
| Access token | What a signed-in client sends with each request. It names the account, and at most one tenant with the account's role there. |
| Platform admin | A Rendivo operator. Manages tenants, never the data inside them. |
| Trace | The record of one request, or one piece of background work, as it passes through Rendivo: a tree of *spans*, such as its commands, database commands, and emails sent, with the logs written along the way. |

---

## 3. Roles and permissions

### 3.1 Roles

| Role | Scope | Assigned by |
|---|---|---|
| Owner | One tenant | Created when the tenant registers; further owners assigned by an owner (proposed) |
| Staff | One tenant, own schedule | Owner |
| Customer | Own bookings at one tenant | Self (booking or registering) |
| Platform admin | All tenants | Rendivo operators only, directly in the database; a flag on the user, not a tenant role. No endpoint grants or removes it. |

A user can belong to several tenants with a different role in each. A signed-in user acts in one tenant at a time; switching tenant issues a new token (`AUTH-003`).

There is no Manager role between Owner and Staff in Phase 1 (Q-11). It will be reconsidered after Phase 1.

### 3.2 Permission matrix

✅ allowed · 🔸 own records only · ❌ not allowed · ❓ open question

| Action | Owner | Staff | Customer | Guest | Platform admin |
|---|---|---|---|---|---|
| Register a new business, becoming its owner | ✅ | ✅ | ✅ | ✅ | ✅ |
| View a business's public profile | ✅ | ✅ | ✅ | ✅ | ✅ |
| View and change tenant settings (§ 4) | ✅ | ❌ | ❌ | ❌ | ❌ |
| Create, edit, deactivate services, and set their deposits | ✅ | ❌ | ❌ | ❌ | ❌ |
| Pay a booking's deposit, and see whether it's paid | — | — | ✅ | ✅ | ❌ |
| Add, edit, deactivate staff | ✅ | ❌ | ❌ | ❌ | ❌ |
| Assign services to staff | ✅ | ❌ | ❌ | ❌ | ❌ |
| Invite a staff member to sign in | ✅ | ❌ | ❌ | ❌ | ❌ |
| Set working hours | ✅ | ❌ | ❌ | ❌ | ❌ |
| View working hours | ✅ | 🔸 | ❌ | ❌ | ❌ |
| View, add, and remove time off (schedule exceptions) | ✅ | 🔸 | ❌ | ❌ | ❌ |
| View an appointment's history | ✅ | 🔸 | ❌ | ❌ | ❌ |
| View customers, with their completed appointments and no-shows | ✅ | ❌ | ❌ | ❌ | ❌ |
| View the business's statistics (dashboard) | ✅ | ❌ | ❌ | ❌ | ❌ |
| View all tenant appointments | ✅ | ❌ | ❌ | ❌ | ❌ |
| View appointments | ✅ | 🔸 | 🔸 once their email is verified | 🔸 via link | ❌ |
| View available slots | ✅ | ✅ | ✅ | ✅ | ❌ |
| Create a customer account at a business | ❌ | ❌ | — | ✅ | ✅ |
| Book an appointment for themselves | — | — | ✅ | ✅ within limit | ❌ |
| Confirm a pending booking with its emailed code | — | — | ✅ | ✅ | ❌ |
| Book on behalf of a customer | ✅ | ❌ | ❌ | ❌ | ❌ |
| Reschedule | ✅ | ❌ | 🔸 once their email is verified | 🔸 via link, within limit | ❌ |
| Cancel | ✅ | ❌ | 🔸 once their email is verified | 🔸 via link | ❌ |
| Mark Completed / No-show | ✅ | 🔸 | ❌ | ❌ | ❌ |
| Suspend or reactivate a tenant | ❌ | ❌ | ❌ | ❌ | ✅ |

Platform admins cannot read or change a tenant's appointments or customers through the normal API (`TEN-005`).

---

## 4. Tenant settings

Set by an owner. Changes apply to new bookings and changes made afterwards; existing appointments are not re-checked.

| Setting | Type | Default | Allowed values | Rules |
|---|---|---|---|---|
| `Name` | text | — (required) | 1–100 characters, trimmed | — |
| `Slug` | text | made from the name | 3–50 lowercase letters, digits, and single hyphens, starting and ending with a letter or digit; unique across Rendivo. Chosen at registration; can't be changed in Phase 1. | `TEN-002` |
| `TimeZoneId` | IANA time zone | `Asia/Manila` | any IANA ID, such as `America/New_York`; Windows IDs are rejected | `TIME-002` |
| `LeadTime` | duration | 2 hours | 0 to 30 days, in whole minutes | `BKG-005` |
| `BookingWindow` | duration | 60 days | 1 to 365 days, in whole days; longer than `LeadTime` | `BKG-006` |
| `CancellationDeadline` | duration | 24 hours | 0 to 30 days, in whole minutes | `BKG-010` |
| `MaxGuestBookingsPerDay` | integer | 1 | 0 to 10; 0 disables guest booking | `GST-003`, `GST-004` |
| `SlotInterval` | duration | 15 minutes | 5 to 120 minutes, in whole minutes | `AVL-004` |

In the API, `GET` and `PUT /tenant/settings` express `LeadTime`, `CancellationDeadline`, and `SlotInterval` in
minutes (`leadTimeMinutes`, `cancellationDeadlineMinutes`, `slotIntervalMinutes`) and `BookingWindow` in days
(`bookingWindowDays`). A `PUT` replaces every setting except `Slug`, so each one is required; a missing one is a
validation error rather than a 0.

---

## 5. Features

| ID | Feature | For | Phase | Status | Rules |
|---|---|---|---|---|---|
| **Platform** | | | | | |
| F-001 | Register a new business (creates tenant and owner) | Public | 1A | Implemented | `TEN-001`, `TEN-002`, `AUTH-009` |
| F-002 | Suspend and reactivate tenants | Platform admin | 1A | Implemented | `TEN-004` |
| F-003 | View a business's public profile (name, slug, time zone) | Public | 1A | Implemented | `AUTH-004`, `TEN-004`, `TEN-006` |
| **Identity** | | | | | |
| F-010 | Sign in and receive a tenant-scoped token | All users | 1A | Implemented | `AUTH-001`–`AUTH-003`, `AUTH-006`–`AUTH-008` |
| F-011 | Switch between tenants | Users in several tenants | 1A | Implemented | `AUTH-003` |
| **Owner** | | | | | |
| F-020 | Manage tenant settings | Owner | 1A | Implemented | § 4 |
| F-021 | Manage services | Owner | 1B | Implemented | `SVC-001`–`SVC-004` |
| F-022 | Manage staff and the services they offer | Owner | 1B | Implemented | `SVC-005`–`SVC-008` |
| F-023 | Set staff working hours | Owner | 1B | Implemented | `SCH-001`–`SCH-003` |
| F-024 | View all appointments | Owner | 1D | Implemented | — |
| F-025 | Dashboard statistics: appointments per day, no-show rate, revenue, and the busiest staff | Owner | 3C | Implemented | `DSH-001`–`DSH-003` |
| F-026 | Invite staff members to sign in | Owner, Staff | 1B | Implemented | `AUTH-011`, `CON-006` |
| F-027 | View an appointment's history | Owner, Staff | 2B | Implemented | `HIS-001`–`HIS-003` |
| F-028 | View customers, with their completed appointments and no-shows | Owner | 2D | Implemented | `CUS-001` |
| **Staff** | | | | | |
| F-030 | Add and remove own time off | Staff | 1B | Implemented | `AUTH-005`, `SCH-004`, `SCH-005` |
| F-031 | View own appointments | Staff | 1D | Implemented | `AUTH-005` |
| F-032 | Mark appointments Completed or No-show | Staff, Owner | 1D | Implemented | `STS-001`–`STS-004` |
| **Customer** | | | | | |
| F-040 | View available slots | Everyone | 1C | Implemented | `AVL-001`–`AVL-008`, `TIME-002`, `TIME-003` |
| F-041 | Book an appointment for yourself as a signed-in customer | Customer | 1E | Implemented | `BKG-001`–`BKG-009`, `STS-005`, `AUTH-010`, `AUTH-013` |
| F-048 | Book for a customer, such as a walk-in or a phone booking | Owner | 1D | Implemented | `BKG-001`–`BKG-009` |
| F-049 | Create a customer account at a business, and verify its email | Customer | 1E | Implemented | `AUTH-012`, `AUTH-013` |
| F-042 | Reschedule an appointment | Owner, Customer, Guest | 1D (owners), 1E | Implemented | `BKG-011`–`BKG-013`, `GST-006`, `GST-012` |
| F-043 | Cancel an appointment | Owner, Customer, Guest | 1D (owners), 1E | Implemented | `BKG-010`, `STS-001`, `GST-012` |
| F-044 | Book as a guest with email verification | Guest | 1E | Implemented | `GST-001`–`GST-010`, `GST-012` |
| F-045 | Link guest bookings to a customer's account | Customer | 2D | Implemented | `GST-011`, `AUTH-012` |
| F-046 | Pay a deposit | Customer, Guest | 3D | Implemented | `DEP-001`–`DEP-006`, `CON-009` |
| F-047 | Browse a business's active services and the staff who offer them | Everyone | 1C | Implemented | `SVC-002`, `SVC-006`, `SVC-007` |
| **Notifications** | | | | | |
| F-050 | Verification code email | Guest, Customer | 1E | Implemented | `NTF-001`, `NTF-003`, `NTF-005` |
| F-051 | Reminder emails | Customer, Guest | 2C | Implemented | `NTF-002`, `NTF-003` |
| F-052 | Booking confirmation email with the manage link | Guest, Customer | 1E | Implemented | `NTF-003`, `NTF-004`, `GST-012` |
| **Operations** | | | | | |
| F-060 | Traces, metrics, and logs through OpenTelemetry | Platform admin | 2E | Implemented | `OBS-001`–`OBS-005` |
| F-061 | Rate limits on endpoints that don't need sign-in | Everyone | 3A | Implemented | `LIM-001`–`LIM-003` |

---

## 6. Business rules

### 6.1 Tenancy (TEN)

| ID | Rule | Phase | Status |
|---|---|---|---|
| TEN-001 | Registering a business creates a tenant with the default settings (§ 4) and makes the registering user its owner. If the email already has an account, the business is added to that account, which requires its password. | 1A | Implemented |
| TEN-002 | A tenant's slug is unique across Rendivo and is used in public URLs. It is chosen at registration, or made from the business name, and can't be changed in Phase 1. | 1A | Implemented |
| TEN-003 | Every tenant-owned record has a `TenantId`. Every query on tenant-owned data is limited to the current tenant, and every index on it starts with `TenantId`. | 1A | Implemented |
| TEN-004 | A suspended tenant cannot receive new bookings, and its public endpoints return `Tenant.Suspended`. Existing data is kept, and its members can still sign in. | 1A | Implemented |
| TEN-005 | No user, including a platform admin, can read or change another tenant's data through the API. | 1A | Implemented |
| TEN-006 | A request for an unknown slug returns `Tenant.NotFound`. | 1A | Implemented |

### 6.2 Identity and access (AUTH)

| ID | Rule | Phase | Status |
|---|---|---|---|
| AUTH-001 | User accounts are global; a user can hold memberships in several tenants with a different role in each. | 1A | Implemented |
| AUTH-002 | A signed-in user's token names exactly one tenant and their role in it, or no tenant if the user has no memberships (for example, a platform admin). Signing in without choosing a tenant uses the user's oldest membership. | 1A | Implemented |
| AUTH-003 | Switching tenant issues a new token; it is only allowed for tenants the user is a member of. | 1A | Implemented |
| AUTH-004 | Public and guest endpoints identify the tenant by the slug in the URL (`/t/{slug}/…`), in any letter case. | 1A | Implemented |
| AUTH-005 | Where access depends on ownership (for example a staff member's own time off), it is checked against the record, not only the role. | 1B | Implemented |
| AUTH-006 | Emails are compared after trimming and lowercasing. | 1A | Implemented |
| AUTH-007 | Signing in needs the account's email and password. A failed attempt doesn't reveal whether the email has an account: the error is the same, and the same password-checking work is done. | 1A | Implemented |
| AUTH-008 | Signed-in endpoints need a valid, unexpired access token, sent as `Authorization: Bearer <token>`. Tokens expire after the access token lifetime (§ 9); without a valid one, requests fail with `Auth.Unauthenticated`. | 1A | Implemented |
| AUTH-009 | A new account's password is 8 to 128 characters, with no other composition rules. Passwords are stored only as salted PBKDF2 hashes. | 1A | Implemented |
| AUTH-010 | A signed-in endpoint under `/t/{slug}/…` accepts only a token that names the slug's tenant; another tenant's token gets `Auth.WrongTenant`. Public endpoints there ignore any token, so a signed-in user can browse other businesses. | 1E | Implemented |
| AUTH-011 | A staff member gets an account through an owner's invitation: a one-time code, valid for 7 days, that a newer code replaces. It is used at the business's `/t/{slug}/…` address and links the staff member to the account with the given email, creating it if it's new; an existing account needs its password. An account is at most one staff member per business, and an owner who also works as staff keeps the Owner role. | 1B | Implemented |
| AUTH-012 | A customer gets an account at a business on its pages (`/t/{slug}/customers`): a new account, or an existing one with its password, as in `TEN-001`. It adds a Customer membership, and the business's customer with that email, if any, becomes the account's. An account that already has a role at the business can't also register as its customer (`Customer.AlreadyRegistered`). | 1E | Implemented |
| AUTH-013 | An account's email is verified with a one-time code (`GST-008`), sent on request or with a booking: confirming a booking's code also verifies the account's email. Until it's verified, a customer's bookings are `Pending` until their code is entered (`STS-005`), and the customer can't see, cancel, or reschedule bookings through the account (`Customer.EmailNotVerified`), since the business's earlier bookings for that email may not be theirs. | 1E | Implemented |

### 6.3 Services and staff (SVC)

| ID | Rule | Phase | Status |
|---|---|---|---|
| SVC-001 | A service has a name of 1–100 characters, a duration of 1 minute to 12 hours, a buffer of 0 to 4 hours, both in whole minutes, and a price of 0 to 1,000,000 PHP with at most two decimal places; and a deposit (`DEP-001`). | 1B | Implemented |
| SVC-002 | An inactive service cannot be booked and is not shown in availability. | 1C | Implemented |
| SVC-003 | Changing a service's duration, buffer, or price does not change existing appointments (see `BKG-008`). | 1D | Implemented |
| SVC-004 | Services and staff members are never deleted, only deactivated and reactivated, so appointments keep them. | 1B | Implemented |
| SVC-005 | A staff member may exist without a user account. | 1B | Implemented |
| SVC-006 | A staff member can only be booked for services assigned to them. Only the business's own services can be assigned. | 1C | Implemented |
| SVC-007 | An inactive staff member cannot be booked and is not shown in availability. | 1C | Implemented |
| SVC-008 | A staff member or service with future active appointments can't be deactivated. | 1D | Implemented |

### 6.4 Schedules (SCH)

| ID | Rule | Phase | Status |
|---|---|---|---|
| SCH-001 | Working hours are set per staff member per day of week, as local start and end times in whole minutes. Owners set them; a staff member can read their own. | 1B | Implemented |
| SCH-002 | A day may have several ranges (for example a lunch break between them); ranges on the same day must not overlap. A range covers `[start, end)`, so 09:00–12:00 and 12:00–13:00 don't overlap. | 1B | Implemented |
| SCH-003 | A range must end after it starts on the same day. Ranges crossing midnight are not supported. | 1B | Implemented |
| SCH-004 | A schedule exception blocks the staff member for its whole period, which may span several days. | 1C | Implemented |
| SCH-005 | Adding a schedule exception does not cancel appointments already inside it; the response lists them so they can be handled. | 1D | Implemented |

### 6.5 Availability (AVL)

| ID | Rule | Phase | Status |
|---|---|---|---|
| AVL-001 | Availability is requested for one service, one staff member, and one local date. An unknown service or staff member is `Service.NotFound` or `Staff.NotFound`; an inactive one, or a staff member who doesn't offer the service, is `Booking.ServiceNotOffered`. | 1C | Implemented |
| AVL-002 | A slot is offered only if the service's full duration fits inside one working-hours range; the buffer after it may extend past the range. | 1C | Implemented |
| AVL-003 | A slot is not offered if the appointment plus buffer would overlap a schedule exception or another active appointment for that staff member. | 1C | Implemented |
| AVL-004 | Slots start at multiples of `SlotInterval` from the start of each working-hours range, in local time. | 1C | Implemented |
| AVL-005 | Slots that start sooner than `LeadTime` from now, or later than `BookingWindow` from now, are not offered. | 1C | Implemented |
| AVL-006 | Slots are returned in UTC together with the tenant's time zone ID. | 1C | Implemented |
| AVL-007 | Availability is a snapshot. A slot shown as free can still be taken before booking; the booking itself is the final check (`BKG-009`). | 1D | Implemented |
| AVL-008 | What availability reads (the business's settings, the service, the staff member's hours and time off, and their active appointments around the date) is cached per service, staff member, and date for up to a minute, by default (§ 9.2). Slots are still worked out on each request, so lead time, the booking window, and expiring pending bookings are exact. Booking, confirming, rescheduling, cancelling, or completing an appointment, or changing the settings, the service, or the staff member's services, hours, or time off, clears the affected copies as soon as the change is saved, on the API instance that saved it. Booking always reads the database (`AVL-007`). | 3B | Implemented |

### 6.6 Booking and changes (BKG)

| ID | Rule | Phase | Status |
|---|---|---|---|
| BKG-001 | An appointment must fall within the staff member's working hours (`AVL-002`). | 1D | Implemented |
| BKG-002 | Two active appointments for the same staff member may not overlap. Each appointment occupies `[StartUtc, BlockedUntilUtc)`; an appointment may start exactly when the previous one's buffer ends. | 1D | Implemented |
| BKG-003 | An appointment may not overlap a schedule exception for its staff member. | 1D | Implemented |
| BKG-004 | The staff member must offer the service (`SVC-006`), and both must be active. | 1D | Implemented |
| BKG-005 | An appointment must start at least `LeadTime` from now. | 1D | Implemented |
| BKG-006 | An appointment must start no later than `BookingWindow` from now. | 1D | Implemented |
| BKG-007 | The requested start must be a slot the availability rules would offer (`AVL-002`–`AVL-005`). | 1D | Implemented |
| BKG-008 | When booked, the appointment stores `EndUtc` (start + duration), `BlockedUntilUtc` (end + buffer), and `PriceAtBooking`. | 1D | Implemented |
| BKG-009 | All checks above run inside one transaction under the locks in § 7. If the slot was taken in the meantime, the request fails with `Booking.SlotUnavailable`. The checks run in this order, and the first broken rule is returned: `BKG-005`, `BKG-006`, `BKG-001`, `BKG-007`, `BKG-003`, `BKG-002`. | 1D | Implemented |
| BKG-010 | A cancellation made less than `CancellationDeadline` before the start is allowed but flagged as late (`IsLateCancellation`). | 1D | Implemented |
| BKG-011 | Rescheduling moves the same appointment to a new start (and optionally a new staff member); it keeps its ID and history. | 1D | Implemented |
| BKG-012 | A rescheduled appointment must pass every booking rule (`BKG-001`–`BKG-009`) for its new time, ignoring its own old time. | 1D | Implemented |
| BKG-013 | Only `Pending` or `Confirmed` appointments can be rescheduled. A reschedule less than `CancellationDeadline` before the old start is allowed but flagged as late (`IsLateReschedule`). | 1D | Implemented |

### 6.7 Guest booking (GST)

| ID | Rule | Phase | Status |
|---|---|---|---|
| GST-001 | A guest books with a name, email, and phone number. The email is normalized (`AUTH-006`). | 1E | Implemented |
| GST-002 | A guest booking is created as `Pending` with `PendingExpiresAt` set (§ 9), and a one-time code is emailed to the guest (`NTF-001`). It holds its time like a confirmed booking until it expires. | 1E | Implemented |
| GST-003 | A guest may hold at most `MaxGuestBookingsPerDay` active appointments per local date **at the same tenant**: those of the business's customer with that email, whoever booked them. Bookings at other tenants do not count. The limit is checked after the booking rules (`BKG-009`). | 1E | Implemented |
| GST-004 | If `MaxGuestBookingsPerDay` is 0, guest booking is disabled and requests return `Booking.GuestBookingDisabled`. | 1E | Implemented |
| GST-005 | Exceeding the limit returns `Booking.RegistrationRequired`, so the client can prompt the guest to register. | 1E | Implemented |
| GST-006 | Rescheduling is not a new booking, but when a guest reschedules through the manage link, the limit is checked for the local date the appointment moves to, not counting the appointment itself. An owner's reschedule isn't limited. | 1E | Implemented |
| GST-007 | Entering the correct code before it expires changes the booking to `Confirmed`, unless its deposit is still due (`DEP-002`), and sets the customer's `EmailVerifiedAtUtc`, and the account's if the customer has one (`AUTH-013`). The confirmation email follows (`NTF-004`). | 1E | Implemented |
| GST-008 | Codes are stored hashed. A code can be used once, expires after the code lifetime (§ 9), and is locked after the maximum number of wrong attempts; simultaneous attempts are checked one at a time, so each wrong one counts. Only the newest code for a booking or an account works: asking for a new one replaces the old. | 1E | Implemented |
| GST-009 | A `Pending` booking past `PendingExpiresAt` is no longer active: it frees its slot and stops counting toward the guest limit, and soon after its status becomes `Expired` (`STS-006`). Verifying it, or asking for a new code, afterwards returns `Booking.PendingExpired`. | 1E | Implemented |
| GST-010 | Sending codes is rate-limited per email address, counting codes sent to it by any business, and per IP address, counting codes requested from it at any business (§ 9). A refused request returns `RateLimited`; a refused booking isn't made. | 1E | Implemented |
| GST-011 | A business's customer, with the bookings made as a guest or by an owner, is linked to the account with the same email, keeping its booking history. Which businesses are linked depends on the platform's `Customers:AccountLinking` (§ 9.2). `PerBusiness`, the default: only the business where the customer registers (`AUTH-012`). `AllBusinesses`: also, once the account's email is verified, the customer with that email at every other business, with a Customer membership there; and a customer whose email is verified later at a business (`GST-007`), if a verified account has that email. A business where the account already has another role isn't linked (`AUTH-012`). | 2D | Implemented |
| GST-012 | A booking confirmed by its code or its deposit, or a signed-in customer's confirmed booking, gets a manage link (Q-04): its secret is returned once when the booking is confirmed and emailed (`NTF-004`), and only a hash of it is stored. Whoever has the link can see, cancel, and reschedule that booking at that business, without signing in; with a wrong or missing secret the booking isn't found. | 1E | Implemented |

### 6.8 Appointment status (STS)

| ID | Rule | Phase | Status |
|---|---|---|---|
| STS-001 | Allowed transitions are exactly those in the table below; any other returns `Appointment.InvalidStatusTransition`. | 1D | Implemented |
| STS-002 | `Completed`, `NoShow`, `Cancelled`, and `Expired` are final. | 1D | Implemented |
| STS-003 | `Completed` and `NoShow` can only be set once the appointment has started (at or after `StartUtc`). | 1D | Implemented |
| STS-004 | A status change based on an outdated copy of the appointment fails with `Appointment.ConcurrencyConflict` (`RowVersion`). | 1D | Implemented |
| STS-005 | A registered customer's booking starts as `Confirmed` when their account's email is verified, and as `Pending`, like a guest's, when it isn't (Q-10, Q-12); it's `Pending` too while its deposit is due (`DEP-002`). An owner's booking for a customer starts as `Confirmed` without verification (Q-06). | 1E | Implemented |
| STS-006 | A `Pending` booking that isn't confirmed by `PendingExpiresAt` becomes `Expired`, usually within seconds, unless it was cancelled first. | 2C | Implemented |

| From | To | Who | Condition |
|---|---|---|---|
| Pending | Confirmed | System | In time, the guest or customer enters the correct code (`GST-007`) and the deposit is paid (`DEP-002`), whichever is needed; confirmed by the last |
| Pending | Cancelled | Customer, guest, owner | — |
| Confirmed | Cancelled | Customer, guest, owner | Late if after the deadline (`BKG-010`) |
| Confirmed | Completed | Staff (own), owner | Once it has started (`STS-003`) |
| Confirmed | NoShow | Staff (own), owner | Once it has started (`STS-003`) |
| Pending | Expired | System | Not confirmed by `PendingExpiresAt` (`STS-006`) |

### 6.9 Time (TIME)

| ID | Rule | Phase | Status |
|---|---|---|---|
| TIME-001 | All instants are stored and returned in UTC. In JSON they end in `Z`, for example `2026-10-07T09:30:00Z`. | 1A | Implemented |
| TIME-002 | Each tenant has one IANA time zone. Working hours, "today", local dates, and the guest limit's "same day" use it. | 1C | Implemented |
| TIME-003 | On days with a daylight saving change, local times that do not exist are skipped, and local times that occur twice are offered once (the first occurrence). A working-hours range that ends at a skipped time ends where the clocks land. | 1C | Implemented |

### 6.10 Notifications (NTF)

| ID | Rule | Phase | Status |
|---|---|---|---|
| NTF-001 | The verification email contains the code, its expiry time in the tenant's local time, the booking details (service, staff member, local date and times, price), and the Rendivo logo. An account's code email has no booking details. | 1E | Implemented |
| NTF-002 | A confirmed appointment's customer is emailed a reminder 24 hours before it starts (§ 9), with the booking details, once for each start time: a moved appointment is reminded of its new time, and a cancelled one isn't reminded. No reminder is sent when the appointment is booked, confirmed, or moved less than 24 hours before it starts. Owners' bookings get reminders too. The reminder has no manage link, whose secret isn't stored: it points to the confirmation email's link, or, without one, to the business. | 2C | Implemented |
| NTF-003 | Emails are saved in the outbox, in the same transaction as the change they report, and sent once it's saved. A failed send is retried, after a delay that doubles each time, until it succeeds or the email is no longer useful (§ 9); then it's given up and logged. While an email waits, its content is stored encrypted; once it's sent or given up, its content is removed. An email is sent at least once: if the API stops between sending it and recording that, it can be sent twice. | 2A | Implemented |
| NTF-004 | When a guest's or customer's own booking is confirmed, they get a confirmation email with the booking details and its manage link (`GST-012`). Owners' bookings for customers send no confirmation email in Phase 1; they do get reminders (`NTF-002`). | 1E | Implemented |
| NTF-005 | Emails are sent after the change they report is saved, before the response. A failed send is logged and retried (`NTF-003`); it doesn't fail or undo the request, and the customer can also ask for a new code. | 1E | Implemented |

---

### 6.11 Appointment history (HIS)

| ID | Rule | Phase | Status |
|---|---|---|---|
| HIS-001 | Every change to an appointment is recorded in its history: booked, confirmed, rescheduled, cancelled, completed, marked a no-show, and expired. An entry records when, who made the change (the signed-in user and their role, or no one for a guest using a code or manage link, or for an expiry), and the appointment's status, staff member, and start afterwards; a reschedule also records where it moved from, and a late cancellation or reschedule is flagged. | 2B | Implemented |
| HIS-002 | A change and the event that records it are saved together, through the outbox (`NTF-003`): a change that isn't saved isn't recorded, and one that is saved is recorded, usually before the response and otherwise by the background sender. An event delivered more than once is recorded once. | 2B | Implemented |
| HIS-003 | Owners see the history of any of the business's appointments, and staff members that of their own (`AUTH-005`); for anyone else the appointment isn't found. History can't be changed or deleted through the API. | 2B | Implemented |

### 6.12 Customers (CUS)

| ID | Rule | Phase | Status |
|---|---|---|---|
| CUS-001 | Owners can list the business's customers by name, find one by exact email or by name, and see each customer's count of completed appointments and of no-shows, counted from the appointments so they're always current. At most 100 customers are listed at once. Staff and customers can't; another business's customer isn't found (`Customer.NotFound`). | 2D | Implemented |

### 6.13 Observability (OBS)

| ID | Rule | Phase | Status |
|---|---|---|---|
| OBS-001 | Every request is traced, with each command or query it runs, its database commands, and the emails and events it sends; the request's span names its business by ID (`rendivo.tenant.id`). Health checks aren't traced, nor are database commands outside another span, such as the outbox checking for messages every few seconds. Every log event carries the trace and span it was written in. Traces, metrics, and logs are exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (§ 9.2). | 2E | Implemented |
| OBS-002 | Each attempt to send an outbox message, an email or an event, is a span with its outcome: `sent`, `failed` (it's retried), or `abandoned`. A message sent by the request that saved it is part of the request's trace; one sent later, after a failure or when it's due, starts a trace of its own, linked to the trace that saved it. An event's span names its business. | 2E | Implemented |
| OBS-003 | Metrics: how long each command and query takes and how it ends (`rendivo.use_case.duration`, with `error.type` set to the error code of one that fails); outbox messages by type and outcome (`rendivo.outbox.messages`) and how long after they were due they're sent (`rendivo.outbox.lag`); how long requests wait for booking locks, by kind and outcome (`rendivo.lock.wait`); and the metrics of ASP.NET Core, the SQL Server client, and the .NET runtime. Durations are in seconds. | 2E | Implemented |
| OBS-004 | Rendivo's spans, metrics, and logs name businesses, appointments, and messages by ID. They carry no names, email addresses, phone numbers, passwords, codes, or manage-link secrets: database commands are recorded without their parameter values, and the values in a URL's query string are redacted. | 2E | Implemented |
| OBS-005 | Every error response has `traceId`, the W3C trace context of its request, so the request's trace can be found from a client's report. | 2E | Implemented |

### 6.14 Rate limits (LIM)

| ID | Rule | Phase | Status |
|---|---|---|---|
| LIM-001 | Requests to endpoints that don't need sign-in are limited per client IP address: at most 120 a minute to all of them together, by default (§ 9.2). Health checks, the API's documentation, and endpoints that need sign-in aren't limited. | 3A | Implemented |
| LIM-002 | Signing in and creating accounts (signing in, registering a business, creating a customer account, and accepting a staff invitation) are limited more tightly, and counted apart from `LIM-001`: at most 10 a minute per client IP address, by default, since each checks or sets a password. | 3A | Implemented |
| LIM-003 | A request over a limit is refused with `RateLimited` (429) and does nothing; `Retry-After` gives the seconds to wait. A limit counts the requests of the last window, which slides in sixths of it. | 3A | Implemented |

### 6.15 Dashboard (DSH)

| ID | Rule | Phase | Status |
|---|---|---|---|
| DSH-001 | Owners see the business's statistics for a period of local dates: the 30 days ending today by default, or the 30 days from or to one date given, and at most 366 days (`Validation`). Each appointment counts on the local date it starts. They're counted from the appointments when asked for, so they're always current. Staff and customers can't see them (`Auth.Forbidden`). | 3C | Implemented |
| DSH-002 | *Booked* appointments are confirmed, completed, and no-show ones; pending, cancelled, and expired bookings are counted apart. Each date of the period shows its booked, completed, no-show, and cancelled appointments. The totals add pending bookings, late cancellations (`BKG-010`), expired bookings, the no-show rate (no-shows out of completed appointments and no-shows, to three decimal places; none when there are neither), and completed revenue (the prices of completed appointments as booked, `BKG-008`). | 3C | Implemented |
| DSH-003 | Staff members with booked appointments in the period are listed busiest first: by booked hours (the services' durations, without buffers), then by booked appointments, then by name, each with their completed appointments and no-shows. | 3C | Implemented |

### 6.16 Deposits (DEP)

| ID | Rule | Phase | Status |
|---|---|---|---|
| DEP-001 | An owner can set a service's deposit: 0 (none) up to its price, in PHP with at most two decimal places. A booking keeps the deposit it was booked with, as it keeps its price (`BKG-008`). | 3D | Implemented |
| DEP-002 | A guest's or customer's own booking of a service with a deposit is `Pending` until the deposit is paid, as well as until its code is entered when one is needed (`GST-002`, `STS-005`). It's `Confirmed` once both are done, by whichever comes last, and only then gets its manage link and confirmation email (`GST-012`, `NTF-004`). Unpaid in time, it expires like any pending booking (`GST-009`). Owners' bookings take no deposit. | 3D | Implemented |
| DEP-003 | Whoever has the booking's ID pays its deposit through the payment provider's checkout, which starting the payment returns: the same checkout each time while the deposit is due. Starting one for a booking that has expired is `Booking.PendingExpired`; for one with no deposit due, `Payment.NoDepositDue`. | 3D | Implemented |
| DEP-004 | The provider reports a paid deposit in a notification signed with the webhook secret (§ 9.2); one unsigned, wrongly signed, or more than 5 minutes old is refused (`Payment.WebhookInvalid`). A payment reported more than once is recorded once (`CON-009`). | 3D | Implemented |
| DEP-005 | A paid deposit is refunded in full when its booking is cancelled on time (`BKG-010`), or when it's paid after its booking stopped holding its time, such as one expired or cancelled. It's kept for a late cancellation or a no-show. Refunds go through the outbox and are retried until the provider makes them (`NTF-003`). A deposit never paid is void once its booking is cancelled or expires. | 3D | Implemented |
| DEP-006 | Until a real provider is chosen (Q-14), a fake one takes payments: its checkout is a page of the API with a button that pays, sending the same signed notification a provider would. Nothing is charged, and refunds succeed at once. | 3D | Implemented |

## 7. Concurrency guarantees

These are the promises the system makes when requests happen at the same time. Each one has a concurrency test.

| ID | Guarantee | How | Phase | Status |
|---|---|---|---|---|
| CON-001 | Of any number of simultaneous bookings that would overlap for one staff member, at most one succeeds. | App lock on `(TenantId, StaffMemberId, local date)` held for the booking transaction, for every local date the appointment's `[StartUtc, BlockedUntilUtc)` touches, so bookings whose buffer runs past midnight are covered too | 1D | Implemented |
| CON-002 | Simultaneous guest bookings cannot together exceed `MaxGuestBookingsPerDay`, even with different staff members. | App lock on `(TenantId, NormalizedEmail, local date)`, held for the booking transaction | 1E | Implemented |
| CON-003 | Locks are always acquired in the order guest → staff → code sends, and for reschedules in ascending key order, so requests cannot deadlock each other. | Lock ordering | 1D | Implemented |
| CON-004 | Two conflicting status changes on the same appointment cannot both succeed. | `RowVersion` | 1D | Implemented |
| CON-005 | Of simultaneous registrations for one slug, exactly one succeeds; the others get `Tenant.SlugTaken`. | Unique index on the slug; a registration that loses the race checks the slug again | 1A | Implemented |
| CON-006 | Of simultaneous acceptances of one staff invitation, exactly one succeeds; the others get `Staff.InvitationInvalid`. | An acceptance is saved only while the invitation is still unused (a concurrency token) | 1B | Implemented |
| CON-007 | Simultaneous requests for codes cannot together exceed the send limits (`GST-010`). | App locks on the email address and on the IP address, held while the codes are counted and the new one saved | 1E | Implemented |
| CON-008 | Simultaneous outbox senders, such as several API instances, never take the same email or event (`NTF-003`, `HIS-002`). | A sender takes due messages in one statement that skips rows another sender is taking (`READPAST`) and leases them for 2 minutes; the request that saves a message holds the first lease | 2A | Implemented |
| CON-009 | A payment the provider reports several times, even at once, is recorded once, and confirms its booking once (`DEP-004`). | The confirmation lock on the booking, also taken by code attempts, held while the payment is read and marked paid | 3D | Implemented |

---

## 8. Error codes

Returned as RFC 7807 Problem Details with the code in the `code` extension. Clients should use the **code**, not the HTTP status or the message, to decide what to do. *User message* is suggested wording for clients and guides.

Every error response has a code. An error without a specific code below gets a general one for its status:
`BadRequest` (400), `Auth.Unauthenticated` (401), `Auth.Forbidden` (403), `NotFound` (404), `MethodNotAllowed` (405),
`Conflict` (409), `UnsupportedMediaType` (415), `RateLimited` (429), or `ServerError` (500 and above).
It also has `traceId`, which finds the request's trace (`OBS-005`).

| Code | HTTP | When | User message | Rule |
|---|---|---|---|---|
| `Tenant.NotFound` | 404 | Unknown slug | "We couldn't find this business." | TEN-006 |
| `Tenant.Suspended` | 403 | Tenant is suspended | "This business isn't taking bookings right now." | TEN-004 |
| `Tenant.SlugTaken` | 409 | Registering with a slug another business has | "That web address is already taken. Please choose another." | TEN-002, CON-005 |
| `Auth.InvalidCredentials` | 401 | Wrong email or password, when signing in or when registering a business for an existing account | "That email and password don't match an account." | AUTH-007, TEN-001 |
| `Auth.Unauthenticated` | 401 | No access token, or one that is invalid or expired | "Please sign in to continue." | AUTH-008 |
| `Auth.NotAMember` | 403 | Signing in or switching to a business the account doesn't belong to | "Your account doesn't have access to this business." | AUTH-003 |
| `Auth.WrongTenant` | 403 | A signed-in endpoint under `/t/{slug}/…` with a token for another business | "You're signed in to another business. Switch to this one to continue." | AUTH-010 |
| `Customer.AlreadyRegistered` | 409 | Registering as a customer with an account that already has a role at the business | "This account already belongs to this business. Please sign in instead." | AUTH-012 |
| `Customer.EmailNotVerified` | 403 | Seeing or changing bookings through an account whose email isn't verified | "Please verify your email address to see and change your bookings." | AUTH-013 |
| `Customer.EmailAlreadyVerified` | 409 | Asking to verify an email that is already verified | "Your email address is already verified." | AUTH-013 |
| `Customer.NotFound` | 404 | Unknown customer, or another business's | "We couldn't find this customer." | CUS-001 |
| `Auth.Forbidden` | 403 | Signed in, but the role isn't allowed to do this (§ 3.2), or not on this record | "You don't have permission to do that." | AUTH-005 |
| `Service.NotFound` | 404 | Unknown service, or another business's | "We couldn't find this service." | TEN-005 |
| `Staff.NotFound` | 404 | Unknown staff member, or another business's | "We couldn't find this staff member." | TEN-005 |
| `TimeOff.NotFound` | 404 | Unknown time off, or another staff member's | "We couldn't find this time off." | — |
| `Staff.InvitationInvalid` | 404 | Invitation code unknown, used, expired, or replaced | "This invitation isn't valid anymore. Ask the business for a new one." | AUTH-011, CON-006 |
| `Staff.AlreadyHasAccount` | 409 | Inviting a staff member who already has an account | "This staff member already has an account." | AUTH-011 |
| `Staff.AccountInUse` | 409 | Accepting with an account that is already another staff member at the business | "This account already belongs to another staff member at this business." | AUTH-011 |
| `Booking.SlotUnavailable` | 409 | Slot overlaps an active appointment or was just taken | "That time was just booked. Please pick another." | BKG-002, BKG-009 |
| `Booking.OutsideWorkingHours` | 422 | Not within working hours | "That time isn't available." | BKG-001 |
| `Booking.StaffUnavailable` | 422 | Overlaps time off | "That staff member is away at that time." | BKG-003 |
| `Booking.ServiceNotOffered` | 422 | Staff member doesn't offer the service, or either is inactive, when asking for availability or booking | "This service isn't available with that staff member." | AVL-001, BKG-004 |
| `Booking.LeadTimeNotMet` | 422 | Too soon | "Bookings must be made at least {LeadTime} ahead." | BKG-005 |
| `Booking.OutsideBookingWindow` | 422 | Too far ahead | "Bookings can be made up to {BookingWindow} ahead." | BKG-006 |
| `Booking.InvalidSlot` | 422 | Start isn't an offered slot | "Please choose one of the available times." | BKG-007 |
| `Booking.RegistrationRequired` | 422 | Guest limit reached | "Create a free account to make more bookings on this day." | GST-005 |
| `Booking.GuestBookingDisabled` | 422 | Guest booking turned off | "Please sign in or create an account to book." | GST-004 |
| `Appointment.NotFound` | 404 | Unknown or not visible to the caller | "We couldn't find this appointment." | — |
| `Appointment.InvalidStatusTransition` | 409 | Transition not allowed | "This appointment can't be changed that way." | STS-001 |
| `Appointment.ConcurrencyConflict` | 409 | Changed by someone else meanwhile: the request's `version` is out of date, or a simultaneous change won | "This appointment was just updated. Please reload." | STS-004 |
| `Service.HasUpcomingAppointments` | 409 | Deactivating a service with active appointments still to come | "This service has upcoming appointments. Reschedule or cancel them first." | SVC-008 |
| `Staff.HasUpcomingAppointments` | 409 | Deactivating a staff member with active appointments still to come | "This staff member has upcoming appointments. Reschedule or cancel them first." | SVC-008 |
| `Verification.CodeInvalid` | 422 | Wrong code, a code that was already used or replaced, or no code | "That code isn't right. Please try again." | GST-008 |
| `Verification.CodeExpired` | 422 | Code past its lifetime | "That code has expired. We can send a new one." | GST-008 |
| `Verification.TooManyAttempts` | 429 | Too many wrong codes | "Too many attempts. Please request a new code." | GST-008 |
| `Booking.PendingExpired` | 410 | Pending booking expired before verification or payment | "This booking expired. Please book again." | GST-009 |
| `Payment.NoDepositDue` | 409 | Paying or asking for the deposit of a booking that has none due: none, or already paid | "There's no deposit to pay for this booking." | DEP-003 |
| `Payment.WebhookInvalid` | 400 | A payment notification without the provider's valid, recent signature | — (for the provider) | DEP-004 |
| `Payment.ProviderUnavailable` | 503 | The payment provider couldn't start a checkout | "Payments aren't available right now. Please try again in a moment." | DEP-003 |
| `RateLimited` | 429 | Too many requests: too many codes sent to an email or requested from an IP address, or too many requests from an IP address; `Retry-After` gives the seconds to wait | "Please wait a moment and try again." | GST-010, CON-007, LIM-001–LIM-003 |
| `Validation` | 400 | Request fails validation; field errors in `errors`, keyed by the request's JSON field names | Field-specific | — |
| `BadRequest` | 400 | The request can't be read, for example invalid JSON | "Something went wrong with that request. Please try again." | — |
| `Conflict` | 409 | A simultaneous request changed the same data first, for example creating the same account. Retrying gets the specific error, if there is one. | "This conflicts with a change that was just made. Please try again." | — |
| `NotFound` | 404 | No endpoint at that URL | "We couldn't find that page." | — |
| `ServerError` | 500 | Unexpected error | "Something went wrong on our side. Please try again." | — |

---

## 9. System defaults and limits

### 9.1 Defaults and limits

Values not set per tenant. Values marked **(proposed)** are confirmed in the listed milestone.

| Setting | Value | Confirm in | Rule |
|---|---|---|---|
| Access token lifetime | 60 minutes | 1A | AUTH-008 |
| Password length | 8 to 128 characters | 1A | AUTH-009 |
| Staff invitation lifetime | 7 days | 1B | AUTH-011 |
| Pending booking lifetime (`PendingExpiresAt`) | 15 minutes | 1E | GST-002, GST-009 |
| One-time code length | 6 digits | 1E | GST-008 |
| One-time code lifetime | 10 minutes. A code sent late in a booking's pending lifetime can outlive it; the booking still expires (`GST-009`). | 1E | GST-008 |
| Wrong code attempts before lock | 5 | 1E | GST-008 |
| Code sends per email | 3 per 15 minutes, by any business | 1E | GST-010 |
| Code sends per IP address | 10 per 15 minutes, at any business | 1E | GST-010 |
| Requests to endpoints that don't need sign-in | 120 a minute per IP address (`RateLimiting:Public`) | 3A | LIM-001 |
| Signing in and creating accounts | 10 a minute per IP address (`RateLimiting:Accounts`) | 3A | LIM-002 |
| Manage link secret | 256 random bits, stored as a SHA-256 hash; it doesn't expire | 1E | GST-012 |
| Email retry delay | 10 seconds after the first failed send, doubling with each failure, at most 15 minutes | 2A | NTF-003 |
| Email retry limit | A code email until its code expires; a confirmation email until the appointment starts, and at most 24 hours | 2A | NTF-003 |
| Sent and given-up emails kept | 7 days, without their content | 2A | NTF-003 |
| Event retry limit | 7 days, with the email retry delays | 2B | HIS-002 |
| Reminder | 24 hours before the appointment starts | 2C | NTF-002 |
| Currency | PHP | 1B | SVC-001 |

### 9.2 Configuration

Settings Rendivo operators give the API, in `appsettings.json` or as environment variables with `__` for `:`
(for example `Customers__AccountLinking`). Development has its own values in `appsettings.Development.json`.

| Setting | Default | Allowed values | Rule |
|---|---|---|---|
| `ConnectionStrings:Rendivo` | — (required) | A SQL Server connection string | — |
| `Jwt:SigningKey` | — (required outside Development) | At least 32 bytes | AUTH-008 |
| `Jwt:Issuer`, `Jwt:Audience` | `rendivo`, `rendivo-api` | Any text | AUTH-008 |
| `Jwt:AccessTokenLifetime` | `01:00:00` | A positive duration | AUTH-008 |
| `Email:SmtpHost` | — (emails are logged instead) | A host name | NTF-001 |
| `Email:SmtpPort` | `25` | A port number | NTF-001 |
| `Email:SmtpUserName`, `Email:SmtpPassword` | — (no sign-in) | Text | NTF-001 |
| `Email:From` | `Rendivo <no-reply@rendivo.local>` | An email address, with an optional name | NTF-001 |
| `Email:LogBodies` | `false` | `true` in development only: logged emails include their codes and links | NTF-005 |
| `Email:ManageAppointmentUrl` | The API's own appointment endpoint | A URL with `{slug}`, `{appointmentId}`, and `{token}` | GST-012 |
| `Outbox:PayloadKey` | — (required outside Development) | 32 random bytes in base64 | NTF-003 |
| `Outbox:PollInterval` | `00:00:05` | A positive duration | NTF-003 |
| `Outbox:RetryDelay` | `00:00:10` | A positive duration | NTF-003 |
| `Customers:AccountLinking` | `PerBusiness` | `PerBusiness` or `AllBusinesses` | GST-011 |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | — (telemetry isn't exported); `http://localhost:4317` in Development | The URL of an OTLP receiver, such as an OpenTelemetry Collector or the Aspire dashboard | OBS-001 |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` | `grpc` or `http/protobuf` | OBS-001 |
| `OTEL_EXPORTER_OTLP_HEADERS` | — | Headers for the receiver, such as an API key: `key1=value1,key2=value2` | OBS-001 |
| `OTEL_SERVICE_NAME` | `rendivo-api` | Any text | OBS-001 |
| `OTEL_RESOURCE_ATTRIBUTES` | — | Attributes for all telemetry, such as `service.instance.id=api-1` | OBS-001 |
| `RateLimiting:Public:PermitLimit`, `RateLimiting:Public:Window` | `120`, `00:01:00` | A positive number; a duration of at least a second | LIM-001 |
| `RateLimiting:Accounts:PermitLimit`, `RateLimiting:Accounts:Window` | `10`, `00:01:00` | A positive number; a duration of at least a second | LIM-002 |
| `Availability:CacheDuration` | `00:01:00` | A duration; `00:00:00` turns caching off | AVL-008 |
| `Payments:Provider` | `Fake` | `Fake`, the only provider so far | DEP-006 |
| `Payments:WebhookSecret` | — (required outside Development) | At least 32 characters; the provider signs notifications with it | DEP-004 |
| `Payments:FakeCheckoutUrl` | `http://localhost:5005/payments/fake/{reference}` | A URL with `{reference}` | DEP-006 |
| `ForwardedHeaders:Enabled` | `false` | `true` when every request comes through a reverse proxy that adds `X-Forwarded-For`, such as Azure Container Apps' ingress: the client's address is then read from it | LIM-001, GST-010 |

The `OTEL_` settings are OpenTelemetry's standard environment variables and keep their names; the exporter reads the
other standard `OTEL_EXPORTER_OTLP_*` variables too.

---

## 10. Out of scope and known limitations

- Shifts that cross midnight (`SCH-003`).
- Appointments with more than one staff member or more than one service.
- Recurring appointments.
- Resources other than staff (rooms, chairs, equipment).
- Guest limits across different businesses (decided: same business only).
- The guest limit is a policy, not a security control: a person can use a different email address.
- Multiple currencies.
- Refresh tokens. A session lasts one access token (§ 9); then the user signs in again. A change to someone's
  memberships or role takes effect when they next sign in or switch tenant.
- Changing a tenant's slug after registration (Phase 1).
- Deleting services or staff members; they are deactivated instead (`SVC-004`).
- Removing a staff member's account link, or a membership, through the API.
- Confirmation emails for owners' bookings (`NTF-004`).
- Choosing when reminders are sent: it's 24 hours before for every business (`NTF-002`).
- Sending each email exactly once: rarely, an email is sent twice (`NTF-003`).
- Changing the outbox's encryption key while emails or events wait: they can't be read, and are given up.
- History before milestone 2B: appointments booked earlier have no entries for their earlier changes (`HIS-001`).
- Appointments confirmed before milestone 2C have no reminder scheduled, and bookings still pending when it was
  deployed stay `Pending` after they expire, though they're no longer active (`GST-009`). Bookings already past their
  expiry then were marked `Expired`.
- Revoking or renewing a manage link (`GST-012`). It works as long as the booking exists.
- With `AllBusinesses` linking, an account sees its bookings at businesses where it never registered, since its email
  is the customer's. A customer an owner adds at another business after the account's email is verified is linked only
  when they verify their email there, or register there (`GST-011`).
- Acting on no-shows, such as limiting customers with many: owners see the counts and decide (`CUS-001`).
- Behind a reverse proxy, the per-IP code limit and the rate limits need `ForwardedHeaders:Enabled` (§ 9.2);
  otherwise every request seems to come from the proxy. With it on, a client that reaches the API without the proxy
  can claim any address, so turn it on only when every request comes through the proxy.
- Rate limits are counted by each API instance on its own, so several instances allow that many times the limit
  (`LIM-001`, `LIM-002`). Endpoints that need sign-in aren't rate-limited, and many addresses, such as an IPv6 range,
  each get their own limit.
- Availability is cached by each API instance on its own: after a change saved by one instance, another can show the
  old slots until its copy expires, a minute by default (`AVL-008`). Booking still refuses a time that's taken.
- Real payments: deposits go through a fake provider that charges nothing, and anyone can pay at its checkout
  (`DEP-006`, Q-14). Owners can't refund a deposit kept for a late cancellation or a no-show, or take one for their own
  bookings, and customers aren't emailed about refunds (`DEP-005`).
- Sampling traces: every request is traced and exported (`OBS-001`). Dashboards and alerts belong to the tool that
  receives the telemetry.
- Error messages from other systems, such as a mail server's reply, are logged as they come and may name an email
  address (`OBS-004`). In development, `Email:LogBodies` logs emails' text, codes and links included, and exports it
  with the other logs.

---

## 11. Open questions

Each question names the milestone where it must be answered. When resolved, record the answer in the rule and mark it Resolved here.

| ID | Question | Proposed answer | Decide by | Status |
|---|---|---|---|---|
| Q-01 | What is the slot interval, and is it set per tenant or per service? | Per tenant, default 15 minutes | 1C | Resolved as proposed: per tenant, 15 minutes by default, 5 to 120 minutes (§ 4) |
| Q-02 | May buffer time extend past the end of working hours? | Yes; only the service itself must fit | 1C | Resolved as proposed (`AVL-002`) |
| Q-03 | Does the cancellation deadline also restrict rescheduling? | Allowed but flagged late, like cancellation | 1D | Resolved as proposed (`BKG-013`) |
| Q-04 | How do guests, who have no login, view, reschedule, or cancel a booking? | A signed link in the confirmation email | 1E | Resolved as proposed, with a random secret stored as a hash rather than a signature, so it can be checked against the booking (`GST-012`) |
| Q-05 | Can staff cancel or reschedule their own appointments, or only owners? | Owners only in Phase 1 | 1D | Resolved as proposed (§ 3.2) |
| Q-06 | Can owners or staff book on behalf of a customer (walk-ins, phone bookings)? | Owners yes, without email verification; staff no | 1D | Resolved as proposed (§ 3.2, F-048) |
| Q-07 | Can staff edit their own working hours, or only time off? | Time off only; owners set working hours | 1B | Resolved: staff manage their own time off and read their own working hours; only owners set working hours (§ 3.2, `SCH-001`) |
| Q-08 | What happens to future appointments when a staff member or service is deactivated? | Deactivation is blocked while future active appointments exist | 1B | Resolved as proposed (`SVC-008`, built with appointments in 1D) |
| Q-09 | Can Completed or No-show be set before the appointment starts? | No: Completed and No-show only after `StartUtc` | 1D | Resolved as proposed (`STS-003`) |
| Q-10 | Do registered customers' bookings start as `Confirmed` or `Pending`? | `Confirmed`, since their email is already verified | 1D | Resolved as proposed (`STS-005`, built in 1E: confirmed once the account's email is verified) |
| Q-11 | Is there a *Manager* role between Owner and Staff (for example, manages schedules but not settings or prices)? | Not in Phase 1; revisit after Phase 1 | 1A | Resolved: no Manager role in Phase 1 (§ 3.1) |
| Q-12 | Must an account's email be verified, and when? Accounts aren't verified in 1A, yet Q-10's proposed answer and `GST-011` rely on verified emails. | Verify with a one-time code, reusing the 1E guest mechanism; required before a registered customer's booking is `Confirmed` and before `GST-011` links bookings | 1D | Resolved as proposed; built in 1E (`AUTH-013`) |
| Q-13 | How does a customer create an account at a business? | On the business's pages (`/t/{slug}/…`): create the account, or prove an existing account's password as in `TEN-001`, and add a Customer membership | 1D | Resolved as proposed; built in 1E (`AUTH-012`) |
| Q-14 | Which payment provider takes deposits (F-046)? | PayMongo in test mode, since businesses are in the Philippines and charge in PHP (GCash, cards), behind an interface that another provider, such as Stripe, could implement | Before deposits take real money | Open: the interface and a fake provider are built (`DEP-006`); the real provider is still to choose |
| Q-15 | How much is a deposit, and when is it refunded? | Set per service: a fixed amount, or none. Refunded when the booking is cancelled on time; kept for a late cancellation or a no-show. An unpaid booking stays `Pending` and expires like a guest's | 3D | Resolved as proposed (`DEP-001`, `DEP-002`, `DEP-005`) |

---

## 12. Change log

Newest first. One line per change, naming the rule, feature, or question IDs.

| Date | Change |
|---|---|
| 2026-10-10 | Milestone 3E: the API can be deployed to Azure ([deployment.md](deployment.md)). New § 9.2 setting `ForwardedHeaders:Enabled`, so limits count per client behind a proxy (LIM-001, GST-010); § 10 limitation for proxies refined. No rules changed. |
| 2026-10-10 | Milestone 3D implemented: F-046 (deposits) and new DEP-001 to DEP-006 and CON-009, with a fake payment provider; error codes `Payment.NoDepositDue`, `Payment.WebhookInvalid`, and `Payment.ProviderUnavailable`; § 9.2 `Payments` settings; § 3.2 permissions; § 10 limitations. Q-15 resolved as proposed; Q-14 stays open for the real provider. Refined: SVC-001, GST-007, GST-012, STS-005, and the Pending to Confirmed transition (a deposit due keeps a booking pending). |
| 2026-10-10 | Milestone 3C implemented: F-025 (dashboard statistics) and new DSH-001 to DSH-003; § 3.2 permission to view the statistics. |
| 2026-10-10 | Milestone 3B implemented: new AVL-008 (availability is cached for up to a minute and cleared by every change it depends on), added to F-040; § 9.2 `Availability:CacheDuration`; § 10 limitation for several instances. |
| 2026-10-10 | Milestone 3A implemented, starting Phase 3: new F-061 and LIM-001 to LIM-003 (rate limits per IP address on endpoints that don't need sign-in, tighter for signing in and creating accounts); § 8 `RateLimited` for rate limits; § 9.1 and § 9.2 the limits and their settings; § 10 limitations for several instances and signed-in endpoints, replacing the one for sign-in. Opened Q-14 (payment provider) and Q-15 (deposit amounts and refunds) for 3D. |
| 2026-10-10 | Milestone 2E implemented, completing Phase 2: new F-060 and OBS-001 to OBS-005 (traces, metrics, and logs through OpenTelemetry, with outbox messages linked to the requests that saved them, no personal data, and `traceId` in error responses); new glossary term *Trace*; § 9.2 `OTEL_` settings; § 8 notes `traceId`; § 10 limitations for sampling and other systems' error messages. |
| 2026-10-08 | Milestone 2D implemented: F-045 and GST-011 (linking customers to accounts, per business by default or at every business), new F-028 and CUS-001 (owners see customers with their completed appointments and no-shows); error code `Customer.NotFound`; new § 9.2 listing the API's configuration, with `Customers:AccountLinking`; § 3.2 permission to view customers; § 10 limitations for linking and no-shows. |
| 2026-10-08 | Milestone 2C implemented: F-051 and NTF-002 (reminders 24 hours before), and new STS-006 (pending bookings that aren't confirmed in time become `Expired`); § 9 reminder timing; § 10 limitations for reminder timing and bookings from before 2C. Refined: GST-009 and STS-002 (`Expired`), HIS-001 (expiry is recorded), NTF-004 (owners' bookings get reminders). |
| 2026-10-08 | Milestone 2B implemented: new F-027 (an appointment's history) and rules HIS-001 to HIS-003, built on domain events through the outbox; § 3.2 permission to view an appointment's history; § 9 event retry limit; § 10 limitations for earlier history and expired bookings. Refined: CON-008 (covers events). |
| 2026-10-08 | Milestone 2A implemented, starting Phase 2: NTF-003 (emails through an outbox, retried until sent or no longer useful) and new CON-008 (senders never take the same email); § 9 email retry delay, retry limit, and how long sent emails are kept; § 10 limitations for duplicate emails and changing the outbox key. Refined: NTF-005 (failed sends are retried). |
| 2026-10-07 | Milestone 1E implemented, completing Phase 1: F-041 (customers book for themselves), F-042 and F-043 for customers and guests, F-044, F-050, and new F-049 (customer accounts) and F-052 (confirmation email); rules GST-001 to GST-010, STS-005, AUTH-010, NTF-001, CON-002, and new AUTH-012, AUTH-013, GST-012, NTF-004, NTF-005, and CON-007. Q-04 resolved: a manage link with a random secret, stored as a hash. The § 9 values for codes and pending bookings confirmed as proposed. Error codes `Guest.CodeInvalid`, `Guest.CodeExpired`, `Guest.TooManyAttempts`, and `Guest.BookingExpired` renamed to `Verification.CodeInvalid`, `Verification.CodeExpired`, `Verification.TooManyAttempts`, and `Booking.PendingExpired`, since customers with accounts use them too; added `Auth.WrongTenant`, `Customer.AlreadyRegistered`, `Customer.EmailNotVerified`, and `Customer.EmailAlreadyVerified`. Refined: GST-003, GST-006, GST-008, GST-010, CON-003. |
| 2026-10-07 | Milestone 1D implemented, for owners and staff: F-024, F-031, F-032, F-042 and F-043 (owners), and new F-048 (book for a customer); rules BKG-001 to BKG-013, STS-001 to STS-004, SVC-003, SVC-008, SCH-005, AVL-007, CON-001, CON-003, and CON-004; error codes `Service.HasUpcomingAppointments` and `Staff.HasUpcomingAppointments`. Q-03, Q-05, Q-06, and Q-09 resolved as proposed. Q-10, Q-12, and Q-13 resolved as proposed and moved with customer self-booking to 1E, since they need the email code mechanism: F-041, STS-005, and AUTH-010 are now 1E. Refined: BKG-009 (order of checks), CON-001 (lock every local date an appointment touches). |
| 2026-10-07 | Milestone 1C implemented: F-040 and new F-047 (public lists of services and staff); rules AVL-001 to AVL-006, SVC-002, SVC-006, SVC-007, SCH-004, TIME-002, and TIME-003. Q-01 resolved (`SlotInterval` per tenant: 15 minutes by default, 5 to 120) and Q-02 resolved (the buffer may extend past working hours) as proposed. Refined: AVL-001 (which errors), AVL-004 (local time), TIME-003 (ranges ending in skipped time). AVL-007 moved to 1D, since it concerns booking. `Booking.ServiceNotOffered` also applies to availability. |
| 2026-10-07 | Milestone 1B implemented: F-021, F-022, F-023, F-030, and new F-026 (staff invitations); rules SVC-001, SVC-004, SVC-005, SCH-001 to SCH-003, AUTH-005, new AUTH-011, and new CON-006; error codes `Service.NotFound`, `Staff.NotFound`, `TimeOff.NotFound`, `Staff.InvitationInvalid`, `Staff.AlreadyHasAccount`, `Staff.AccountInUse`; § 9 staff invitation lifetime; currency PHP confirmed. Refined: SVC-001 (limits), SVC-004 (staff members aren't deleted either), SVC-006 (only the business's own services), SCH-001 (owners set hours), SCH-002 (ranges are half-open). |
| 2026-10-07 | Q-07 resolved (staff manage their own time off, owners set working hours) and Q-08 resolved as proposed (new SVC-008, Planned for 1D). Moved rules that describe availability or booking to the milestone that builds them: SVC-002, SVC-006, SVC-007, SCH-004, and TIME-002 to 1C; SVC-003 and SCH-005 to 1D. SCH-005 confirmed without its (proposed) marker. |
| 2026-10-07 | Milestone 1A implemented: F-001, F-002, F-010, F-011, F-020; rules TEN-001 to TEN-006, AUTH-001 to AUTH-004, AUTH-006, TIME-001. Rules refined while implementing: TEN-001 (an existing account adds a business with its password), TEN-002 (slug made from the name, can't change in Phase 1), TEN-003 (indexes start with `TenantId`), TEN-004 (members can still sign in), AUTH-002 (a token names no tenant when the user has no memberships; the oldest membership is the default), AUTH-004 (slugs match in any letter case), TIME-001 (JSON format). |
| 2026-10-07 | Added F-003 (public profile), AUTH-007 to AUTH-009 (Implemented), AUTH-010 (Planned, 1D), CON-005 (Implemented); error codes `Tenant.SlugTaken`, `Auth.InvalidCredentials`, `Auth.Unauthenticated`, `Auth.NotAMember`, `Auth.Forbidden`, `BadRequest`, `Conflict`, `NotFound`, `ServerError`, and a general code for every other error status; § 9 access token lifetime and password length; § 10 limitations for sessions, slugs, email verification, and rate limiting. |
| 2026-10-07 | Confirmed the proposed § 4 values for 1A: `Name` length, default `TimeZoneId`, and the ranges of `LeadTime`, `BookingWindow`, `CancellationDeadline`, and `MaxGuestBookingsPerDay`, with the `CancellationDeadline` default; added that `BookingWindow` must be longer than `LeadTime`. Q-11 resolved: no Manager role in Phase 1. Opened Q-12 (account email verification) and Q-13 (customer accounts). |
| 2026-09-28 | Phase 0 fix: in Development, the API creates its database at startup if it is missing (until EF Core migrations in 1A), so `/health/ready` is healthy against a fresh SQL Server. No rules, features, settings, or error codes changed status. |
| 2026-09-28 | Phase 0: API foundation added (Problem Details for errors, `/health/live` and `/health/ready`, OpenAPI with Scalar). No rules, features, settings, or error codes changed status. |
| 2026-09-28 | Document created from the planning thread. All features and rules are Planned. Open questions Q-01 to Q-11 recorded. |
