# P24 — Coach trial features

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P24 · **Status:** Delivered; approved by the owner on 2026-12-26 for the first release. The screens are described in [P24_FRONTEND.md](P24_FRONTEND.md).
**Covers:** §28, §38, §39, §42, §46, §47.

A one-week trial as a gym coach found six things missing. The owner chose to add all six before launch. The defaults and rules below are the team lead's; the owner can change any of them.

## Order

Bug fixes from the trial and from QA come first. Then the features go in this order, each in its own pull request, with the API before the screen: 1, 2, 3, 6, 4, 5. The response shapes are agreed between backend and frontend before either starts a feature.

## 1. Subscriptions that end soon

- **Rule.** A client's subscription ends soon when it is Active and its end date is within the coach's *ending-soon days* (default 7, 1–60, in coach settings), and no other subscription from the same coach continues after it.
- **Coach.**
  - The subscription list and the client list show the end date.
  - The client list can be filtered by "ends soon".
  - The dashboard shows the count, which links to that filter and uses the same query.
- **Notifications.** A new `NotificationEvent`, sent once per end date to the coach and to the client by `EventNotificationScanner`. The existing preferences decide whether an email copy goes out. Renewing before the notice stops it; a new end date can notify again.
- **Client.** Home shows the end date, with a note when it is near.

## 2. Clients who go quiet

- **Rule.** An active client is quiet when nothing was recorded by the client for the coach's *quiet days* (default 5, 2–60, in coach settings). Counted: food entries, workouts, progress entries and photos, check-ins and fitness tests the client entered. Chat and signing in do not count.
- A client who joined, or whose first subscription started, within that time is not quiet. Neither is one whose subscription is not Active, when the coach sells subscriptions.
- **It is a flag, not a new status.** The §39 statuses and their order stay as they are, so "On Track" keeps its meaning and the flag stands beside it.
- **Coach.** The client list shows the last activity date and the flag, with a filter. The dashboard shows the count, which links to the filter. No notification.
- The list and the count share one query, and it needs a query-plan check at volume (`SeekCoach`, P18).

## 3. Package price and duration

- A package can carry a default price, currency and duration in months (1, 3, 6 or 12, or another whole number up to 36). All are optional; price and currency go together.
- Choosing the package on a new sale or a renewal fills in the price, currency and end date. The coach can change them.
- The sale keeps its own copy. Changing a package never changes an existing subscription, renewal or invoice.

## 4. Today on the client's Home

- Home starts with today: the workout due next in the rotation, the planned meals with what is logged, and the check-in that is due or overdue. Each opens its screen.
- It reuses the training, nutrition and check-in services, so Home never shows different figures from those screens.
- It respects the subscription access rules: a blocked feature is left out, and a read-only one shows no action.
- Phone width first. With no plan, it says so in one line.

## 5. Context when reviewing a check-in

- Beside the answers, the coach sees the weight trend since the previous check-in and over the last 8 weeks, adherence for the days since the previous check-in, and the previous check-in's answer to each question.
- Questions are matched by their identity across form versions, never by their text. A question without an earlier answer shows none.
- It reuses `ProgressStatistics` and `AdherenceService`.
- **Photos.** A photo question that measures front, side or back already writes a progress photo (P12). Check why the trial's photos did not reach the Photos tab. If the form's question had no measure, make that choice clear in the form builder; don't guess a pose.

## 6. Dashboard: messages, overdue invoices and activity

- The coach dashboard shows the unread message count, which opens the chat, and overdue invoices: the count, and the amount per currency (never added across currencies), which open billing filtered to them.
- An invoice is overdue when it is Issued or Partially paid and its due date has passed. The automatic suspension rule (P22) uses the same definition.
- Recent activity groups one client's entries of the same kind on the same day ("Mona logged 6 foods"). The audit trail itself is unchanged.

## Rules for every feature

- English and Arabic together, right-to-left checked, and phone width first on client screens.
- Tenant isolation tests on SQL Server for each new list, count and filter.
- New migrations are tested through the idempotent script on a database with data.

## Done when

The six features work for a coach and a client in both languages, the browser smoke test is clean, and the gym coach trial repeats its week without needing a workaround for any of them.
