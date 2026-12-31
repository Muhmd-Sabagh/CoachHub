# P25 — Platform boundary

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P25 · **Status:** Delivered 2026-12-31.
**Covers:** D8 (new), D1, D6, D7, §2, §47, §48, §52, §56, §58, §62.

The Administrator used to be a super-coach: every client, plan, chat and invoice was open to them. The owner decided on 2026-12-31 that the Administrator runs the platform and never sees a coach's clients. This phase puts that rule in the data layer, the API and the screens.

## What changed

**Data layer.**
- `TenantScope.Platform` is the administrator's scope. The global query filters match only rows with no coach and no client, so an endpoint that forgets its policy still returns nothing.
- `Unrestricted` is left for background workers and the sign-in endpoints.
- The save guard refuses an administrator's write to a coach's row. The exceptions are creating and switching coaches on or off, and a coach's web addresses.

**API.**

| Area | Before | Now |
|---|---|---|
| Clients, profiles, plans, tracking, check-ins, tests, chat, files, calendar, reports | Coach and Administrator | `CoachOnly` |
| Packages, payment accounts, subscriptions, invoices, payments | Coach and Administrator, who named a coach | `CoachOnly` |
| Default foods, exercises, fitness tests, reference data | Shared | Shared: the Administrator edits platform entries, a coach their own |
| Accounts (`/accounts`) | Any role, including client logins | Administrators' accounts only |
| Dashboard | Names, client revenue, exports | Counts, usage and storage |
| Audit | Everything | What administrators changed, never an entry about a client |
| Exports | Platform-wide client and billing files | The list of coaches (`GET /admin/coaches/export`), recorded in the audit trail |
| Client transfer | `POST /clients/{id}/transfer` | Removed; the service stays for the handover in P29 |

`coachId` is gone from the inputs: a new record belongs to the coach who is signed in.

**Screens.** The Administrator has their own menu (Dashboard, Coaches, Foods, Exercises, Tests, Administrators, Audit trail, Settings). The coaches list shows clients, storage, last sign-in and web addresses. Coach pickers, coach names and the transfer dialog are gone from the coach's screens. A coach's address opened by the Administrator leads to the dashboard. Everything is in English and Arabic.

## Decisions

- **Counts are allowed.** The dashboard and the coach list count across coaches with standalone `IgnoreQueryFilters()` queries that return numbers only.
- **No money on the Administrator's dashboard yet.** A coach's income from clients is the coach's business. Platform revenue comes with coach plans in P26.
- **Web addresses stay with the Administrator**, because a subdomain or custom domain needs DNS and a certificate. The rest of a coach's brand is the coach's.
- **Access rules for expired clients** stay a platform setting until P29. Coaches can read them.

## Known limits

- Until P29 nobody can move a client to another coach in the app.
- Switching a coach off ends the coach's sessions, but their clients could still sign in and write. Since P26 those clients can only read.
- A person with direct access to the database can still read everything. The boundary is in the application.

## Verification

- `AdministratorSurfaceTests` fails when an endpoint doesn't choose a policy, pins the controllers that the Administrator shares with coaches, and calls every coach and client address as an administrator, expecting `403`.
- `TenantIsolationTests` and `AuditTenancyTests` check the `Platform` scope on SQL Server: queries return no client rows, writes are refused, and the trail hides client entries.
- Browser smoke test (`scripts/smoke`) in English and Arabic, on phone and desktop. The Administrator's run also opens every coach address and must land on the dashboard. The test client now signs up through a real invitation email, since administrators no longer create client logins.

No database migration was needed.
