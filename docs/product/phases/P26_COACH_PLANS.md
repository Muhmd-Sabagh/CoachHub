# P26 — Coach accounts, plans and subscriptions

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P26 · **Status:** Delivered 2026-12-31.
**Covers:** D8, D6, §47, §48.

Coaches pay the platform for a plan. The Administrator invites a coach, gives them a plan and records what they pay by hand. This is separate from what clients pay their coach.

## What a coach's status means

| Status | When | The coach | Their clients |
|---|---|---|---|
| No plan | No plan was given | Works without limits | Work as their own subscription allows |
| Trial, Active | Before the end date | Works | Same |
| Payment due | The end date and the 6 days after it | Works, with a notice on every page | Same |
| Ended | From the 7th day after the end date | Can read, not write | Can read, not write |
| Switched off | The Administrator deactivated the coach | Cannot sign in | Can read, not write |

The end date is the first day without the plan, as with client subscriptions. Nothing is ever deleted, and paying opens everything again.

## What changed

**Invitations.** Adding a coach takes a name, an email and, if wanted, a plan with trial days. The coach gets an email with a 7-day link and chooses their own password; the Administrator never types one. "Send invitation again" works until a password exists. The link and its page are shared with client invitations (`InvitationLinks`).

**Plans** (`PlatformPlan`, `/admin/plans`). A name in English and Arabic, price, currency, billing period, and two optional limits: active clients and storage. A plan isn't deleted, only no longer sold.

**A coach's subscription** (`CoachSubscription`, one per coach). It copies the plan's name, price and limits, so changing a plan never changes what was sold, and one coach can have their own price.

**Payments** (`CoachPayment`). A payment records the amount, date, reference and the months it adds. Voiding needs a reason, keeps the row, and restores the end date when the payment was the latest.

**Limits** (`IWorkspaceLimits`). At the client limit nobody is added, reactivated or moved in; at the storage limit no file is added, by the coach or a client. Existing clients and files keep working.

**Read-only.** `WorkspaceAccessRequirement` is part of the `CoachOnly` and `CoachOrAdmin` policies and refuses a coach's writes with `access.workspaceReadOnly`. `SubscriptionAccessService` caps the clients' access at read-only with `access.coachReadOnly`. A coach's own account, notifications and "My plan" always work.

**Notices.** The coach is told 7 days before the end, when payment is due and when the workspace becomes read-only, in the app and by email. Clients of a read-only coach get no check-in reminders.

**Screens.** Administrator: "Coach plans", the plan dialog in the coach list, a status filter, and plan counts and platform revenue on the dashboard. Coach: "My plan" under Settings and a notice above every page. All in English and Arabic.

## Decisions

- **Grace also follows a trial**, and a plan given without trial days is due at once: the coach has 7 days to pay.
- **A late payment.** During the grace it continues from the old end date. After it, the new period starts on the day the payment is recorded, so nobody pays for read-only days.
- **Coaches without a plan** keep working without limits. Existing coaches are not cut off by this release.
- **Rows about a coach's plan** implement `IPlatformManaged`: the Administrator writes them, the coach reads their own, clients see nothing.
- **Platform revenue** is the payments that aren't voided, by payment date, per currency.
- **Email without a mail server.** In development, emails are written to `src/CoachHub.API/.coachhub-mail` as `.eml` files (`Communications:PickupFolder`). It is used only when no SMTP host is set.

## Known limits

- Payments are recorded by hand; there is no online payment.
- Two clients added at the same moment can pass the client limit by one. The same goes for two files and the storage limit.
- A coach who is switched off keeps their plan's end date; the days don't pause.

## Verification

- `CoachSubscriptionTests`: each status, the last day of the grace, payments, voiding and copied terms.
- `CoachPlanEndpointTests` on SQL Server: invitation to first sign-in, payments and revenue, statuses equal in code and SQL, read-only coach and clients on the first day after the grace, a switched-off coach's clients, both limits, notices sent once, four payments at the same time, and isolation between coaches.
- Browser smoke test in English and Arabic, on phone and desktop. Coaches now sign up through real invitation emails.

Migration: `CoachPlans` (three new tables).
