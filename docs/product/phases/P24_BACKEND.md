# P24 backend notes

How the API delivers the features of P24 (Coach trial features), and the choices made where the rules left room.

## 1 and 2. Subscriptions that end soon, and clients who go quiet

- **One query each.** `ClientAttentionQuery.EndsSoon` and `.Quiet` serve the client list's flags and filters, the dashboard's counts and the notification. Never repeat the rule elsewhere.
- **API.**
  - `GET /api/v1/clients` takes `endsSoon=true` and `quiet=true`, and combines them with the other filters.
  - Each client carries `subscriptionEndsOn` (the latest end date with their coach), `endsSoon`, `lastActivityOn` and `isQuiet`.
  - `GET /api/v1/dashboard/coach` carries `endingSoonCount` and `quietCount`.
  - Coach settings carry `endingSoonDays` (1–60, by default 7) and `quietDays` (2–60, by default 5: on a monthly package a week is late to notice). A request that leaves one out keeps its value.
- **What the client sees.** `/api/v1/me/home` gives the end date and `endsSoon`. `lastActivityOn` and `isQuiet` are the coach's view, so they are null there.
- **The end date is the first day without a subscription**, as in P16, so a subscription that ends today is Expired and no longer "ends soon".
- **Activity** is when the client recorded something, not the day it is about: catching up on last week today counts as today. Editing an entry counts too.
- **Dates** follow UTC, like every other status.
- **Notice.** `SubscriptionEndingSoon`, once per client and end date, to the coach and the client. A client who was told and then renews is told again near the new end date.
- **Speed.** Measured on 2,820 clients with 634,500 diary entries, for a coach with 500 clients: the quiet count took 2.5 s, and 0.15 s with `IX_FoodLogEntries_ClientId_UpdatedAt`. A page of 20 clients takes under 0.1 s and the ending-soon count a few milliseconds.

## 3. Package price and duration

- **API.** `PackageInput` and `PackageResponse` carry `defaultPrice`, `defaultCurrencyId` and `defaultDurationMonths` (1–36). All are optional; price and currency go together. The response also names the currency in `defaultCurrencyCode`. A `PUT` that leaves one out clears it, like the other fields of a package.
- **The screen fills in the sale.** Sales and renewals keep their own input and their own copy, so nothing reads the package's defaults afterwards.
- **Currencies.** One that a package or an invoice uses can't be deleted, only deactivated (409). An invoice without a subscription was not checked before and answered 500.

## 6. Dashboard: messages, overdue invoices and activity

- **API.** `GET /api/v1/dashboard/coach` also carries:
  - `unreadMessageCount`: messages in open chats that the coach has not read, the same number the chat list adds up to;
  - `overdueInvoiceCount`, and `overdueInvoices` with the count and the balance still to pay per currency;
  - a `count` on each item of `recentActivity`.
- **Overdue** is one query, `OverdueInvoices.Overdue`, used by the dashboard, by `GET /api/v1/billing/invoices?overdue=true` and by the automatic suspension (P22): Issued or Partially paid, with a due time that has passed.
- **Activity.** Changes of the same kind that one person made to one client on one day (UTC) are one item, with the time of the last one. Changes that concern no client, such as the meals and foods of a saved plan, are grouped the same way. It is built from the latest 500 changes, so for a very busy coach the oldest item shown may count too few. The audit trail is unchanged.

## 5. Context when reviewing a check-in

- **API.** `GET /api/v1/check-ins/{id}/context` gives the previous check-in and its date, the weigh-ins of the last 8 weeks with the change since the previous check-in, adherence for the days since it (`AdherenceService`, the shape of the progress dashboard), and the previous answers. On a first check-in there are only weigh-ins.
- **As of the check-in.** An older check-in shows what the coach would have seen then, not today's figures.
- **Previous answers** carry `questionStableKey`, the question's identity across form versions, as the check-in's own answers do. A reworded or moved question still matches; a new one has no previous answer.
- **Weight change** compares the last weigh-in up to each check-in. It is null when nothing was weighed in between.
- **Order.** The answers of a submission now come in the order of the form; they were sorted by the question's text.
- **Photos.** A photo question that measures front, side or back writes a progress photo; the check-in test covers it. The trial's question had no measure, so its photo stayed with the answer. The form builder should make that choice clear.
