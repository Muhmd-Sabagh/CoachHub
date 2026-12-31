# P29 — Coach's rules and client handover

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P29 · **Status:** Delivered 2026-12-31.
**Covers:** D7, D8, §47, §56, §57.

Each coach decides what clients without an active subscription may do. A coach can hand a client over to another coach, and the client and the new coach both have to agree.

## The coach's rules

- Under Settings, a coach sets the access for each part of the client area and subscription status, automatic suspension for overdue invoices, and the usual subscription lengths.
- **Only what differs from the Administrator's default is stored.** The rest keeps following the default, also when it changes later. "Never suspend" is a choice of its own.
- The screen marks the coach's own access choices. "Use the platform defaults" removes them all.
- A client follows the rules of their present coach. An overdue subscription follows the coach who sold it.

## The handover

1. The coach opens the client's file, chooses **Hand over to another coach**, and enters the other coach's sign-in email and a note.
2. **The client answers first**, on their home page, which says what the new coach will see and what stays.
3. Only then does the new coach hear about it: the client's name, the offering coach and the note. They accept or decline on their Clients page.
4. On acceptance the client moves at once (§56). Everybody is notified in their own language.

- An offer lapses after 14 days. A client has one open offer at a time, and the offering coach can cancel it.
- The client must be active and have a working sign-in, because they have to agree.
- The new coach's client limit is checked on acceptance. If they are full, nothing moves and the offer stays open.
- The Administrator takes no part, and sees none of it.

## Decisions

- **The new coach is named by email.** Coaches never see a list of each other. The message for an unknown address says that no active coach uses it.
- **The client's answer is never restricted** by the access rules: a client without a subscription also decides about their coach.
- **The books don't move (D7).** Subscriptions, invoices and payments stay with the selling coach, and the new coach sells a new subscription.

## What changed

- `CoachClientRules` with `CoachAccessRule`. `SettingsService.ClientRulesAsync(coachId)` returns the rules in force (`ClientRules`). `GET`/`PUT /settings/subscriptions` serve the Administrator (default) and the coach (own); `DELETE` goes back to the default.
- `ClientHandover`, owned by the offering coach. `GET /handovers`, `POST`/`DELETE /clients/{id}/handover`, `POST /handovers/{id}/accept|decline`; for the client `GET /me/handovers` and `POST /me/handovers/{id}/accept|decline`.
- `ISystemWork` runs one piece of work across tenants while the audit trail keeps the real person. Only the receiving side of a handover uses it, and it checks the coach itself.
- A `ClientHandover` notification with an email preference.

## Known limits

- After the move the previous coach can't open the client's page, and what remains of the commercial history is only in their billing lists. The dialog advises settling open invoices and refunds first.
- Cancelling an offer sends the client no notice; the card disappears from their home page.

## Fixed on the way

- "Add a new client" on the coach's dashboard opened the list without the form.
- Buttons in a row at the end of a card touched each other.

## Verification

- `CoachClientRulesTests` (domain and SQL Server): two coaches with different rules, neither affecting the other's clients; the default's later changes; suspension by the selling coach's rule.
- `ClientHandoverTests` (domain and SQL Server): the order of the answers and what each side sees; declining, cancelling and lapsing; a full workspace; accepting and cancelling at the same moment.
- Web specs for both screens, and the browser smoke test as coach and client in both languages on phone and desktop.
- One handover by hand in the browser, from the offer to the client's first page with the new coach.

Migration: `CoachClientRulesAndHandover` (three tables).
