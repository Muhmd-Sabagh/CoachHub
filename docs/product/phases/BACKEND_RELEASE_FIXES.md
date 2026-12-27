# Backend release fixes

Backend work that the production review of 2026-12-26 asked for, after P23. No change to D1–D6.

## Links survive a redeploy

- **Problem.** Nothing stored the ASP.NET Core Data Protection keys that sign invitation and password-reset links. Each new host or folder made its own keys, so a redeploy broke every link already emailed.
- **Change.** `KeyProtection` (Infrastructure/Security) keeps the keys in the `DataProtectionKeys` table under the fixed application name `CoachHub`. The migration `DataProtectionKeys` only adds that table.
- **Encryption** with a certificate is optional (`DataProtection:CertificatePath`, `DataProtection:CertificatePassword`). Without one the API warns at start-up outside Development and Testing. The owner decides in the sign-off.
- **Audit.** The keys never reach the audit trail.
- **Later.** Moving to a key vault changes only `KeyProtection`.
- **Tests.** `KeyProtectionTests`: a new host reads what the previous one protected, the certificate encrypts the stored key, an unreadable certificate stops start-up.

## Invitation and reset emails in both languages

- **Problem.** Both emails were written in English in the code (P19 asks for both languages).
- **Change.** The texts are in the message catalog (`notice.invitation.*`, `notice.passwordReset.*`). The language is the account's saved one, otherwise the language of the request: the inviting coach's interface, or the page the reset was asked from.
- **Layout.** Every email writes the direction and alignment of each text, so Arabic emails read from right to left, also when the brand's header or footer is in English.

## Wrong settings are caught at start-up

- **Problem.** The shipped reset address (`https://coachhub.example/reset-password`) was accepted anywhere, so every invitation could carry a dead link. The runbook called SMTP optional.
- **Change.** `DeploymentSettings` stops start-up outside Development and Testing when the address is missing, relative, not HTTPS, local, the placeholder, or has a query string. Missing SMTP logs an error but does not stop the API: the rest works, and an outage of the mail settings should not take the site down.
- The development address now uses the port of the Angular development server (65194).

## Readiness

- **Problem.** `/health` always answered healthy, even without a database.
- **Change.** `/health/ready` answers `200` only when the database responds and has every migration of the build; otherwise `503`. It is anonymous like `/health`, says one status word, and has its own rate limit. `/health` stays the liveness probe.
- **Time limit.** The probe answers within 5 seconds. The SQL Server driver doesn't stop at once when it is cancelled: with the server stopped the probe took 15 seconds, and with it frozen it gave no answer in 35. The check now runs on its own and the probe stops waiting. Probes share a running check, so a frozen server collects only one. After an outage, the probe can report the recovery a little later, when that check has ended.

## The upgrade script

- **Problem.** The documented way to upgrade, the idempotent script, failed on every database, also an empty one: `Invalid column name 'RevisionId'`. The script puts each migration step in one batch, and SQL Server compiles a batch before its new columns exist. Tests and CI migrate through EF Core, which doesn't have that problem.
- **Change.** The data steps of six migrations run through `DeferredSql`, which wraps them in `EXEC`. Their effect is the same, and databases that already have them are not affected.
- The script also needs `sqlcmd -I` (quoted identifiers); the runbook now says so.
- **Tests.** `DeploymentScriptTests` runs the script twice on an empty database, and upgrades a database from the previous release with invoices and failed notifications: amounts are unchanged, every invoice gets its row version, only the last day's failed or stranded emails are scheduled again, and the second run changes nothing.

## Errors found by QA and by review

- **Sign-in.** Two sign-ins of one account at the same moment answered 500 for one of them. Recording a sign-in now retries.
- **Money.** Totals, payments, refunds and subscription prices accept at most two decimals (`Money`); a fraction of a cent used to be rounded silently, so a payment could leave an invoice that never settled. An unknown currency answers 400. A refunded invoice can no longer be voided.
- **Clients.** Creating a client and its login, or changing both, succeeds or fails as a whole. An email that is already used answers a field error.
- **Deletes.** A client with delivered plans and a subscription with invoices cannot be deleted (409): both are history that must stay.
- **Conflicts.** A save that meets a taken unique value, a row changed in the meantime or a deadlock answers 409 instead of 500 (`DatabaseConflicts`). Foreign keys are not covered: services check references and deletes themselves.
- **Notifications.** An empty subject or body, or one that is too long, answers a field error. A plan's delivery message is written in the plan's language and saved together with the delivery.
- **Dates.** Calendar and report ranges need both `from` and `to`; leaving one out used to read from the year 1.
- **Calendar.** Arabic requests get the Arabic plan, day and form names.
- **Dashboard.** The count of expired subscriptions follows the same rule as the client list.
- **Arabic CSV.** The workouts file had two columns with the same heading. A test now compares the headings of every file.
- **Invoices** carry `currencyCode`, so a client sees "EGP" and not an ID.

## A renewal nobody paid for

- **Problem.** The payment status compared only the invoices that existed. A subscription renewed without an invoice stayed Paid, so the coach never chased that money.
- **Rule.** A subscription consists of periods: the original sale (number 0) and each recorded renewal (its sequence number). While a period with a price has no invoice, the status is Partially paid when something was paid, else Unpaid. A subscription without any invoice stays No invoice. Revenue is unchanged (D6), and invoices are never raised automatically.
- **One invoice per period.** `Invoice.BilledPeriod` names the period, and a unique index guards it. Instalments are payments on that invoice. Voiding frees the period. A fully refunded invoice keeps its period billed, so a client who left is not shown as unbilled, but the period may be billed again; the refunded invoice then stops counting. An invoice may be lower than the price (a discount).
- **API.** `POST /billing/invoices` takes an optional `billedPeriod`. Without it, the oldest period without an invoice is billed, else the oldest refunded one, and the response says which. It answers 409 when that period, or every period, has an invoice that is neither voided nor refunded. Subscriptions list their `unbilledPeriods` and `refundedPeriods`.
- **Older invoices.** The migration `InvoiceBilledPeriod` names the period only where it is certain. The others stay empty and count for every period that existed when they were issued, so nobody who paid turns unpaid. An invoice that looks paid ahead stays empty too (at least twice the sale's price, or above it with a renewal nobody invoiced), and covers further periods until their prices reach its total.
  - **Please check.** An older invoice above the sale's price but below twice of it, with no renewal yet at the upgrade, is taken as the sale's invoice. A client who paid part of the next period with it turns Partially paid at that renewal, and the renewal is listed as not invoiced. Leaving it empty would show a renewal nobody invoiced as Paid.
- **Suspension.** A period without an invoice never suspends a subscription; only an overdue invoice does (P22).
- **Tests.** `SubscriptionAccessTests`, `BillingConcurrencyTests.Each_period_of_a_subscription_has_one_invoice`, `SubscriptionAccessTests.A_refunded_invoice_counts_until_its_period_is_billed_again`, and fifteen cases of older data through the deployment script in `DeploymentScriptTests`.

## Copied plans start as a draft

- **Problem.** A copy kept the client, the dates and the Active status. Copying a client's plan to reuse it replaced that client's plan at once and notified them.
- **Change.** `POST /diet-plans/{id}/copies` and `POST /workout-plans/{id}/copies` create a draft. They take `startDate` and `endDate` beside `clientId`, all optional, and never take the source's dates. A draft isn't shown to the client and notifies nobody; activating it does both.

## Variants are never added up

The plan's own totals and the saved-plans list added a diet's variants together, so a plan with a training day and a rest day showed the calories of both. They now show the first variant, which the food diary also starts with. The list's filters and sorting use the same figure.

## Swaps in the food diary

- **Problem.** Swapping a food after logging the meal added the alternative to the planned food, and a single swapped food made the whole meal count as eaten.
- **A planned food is eaten once.** Logging a planned food, as planned or swapped, takes the place of what was logged for it that day, also under an earlier version of the plan: there it matches by the planned food within the same meal and option.
- **A meal is logged** when every food of its chosen option has an entry. An entry made under an earlier version of the plan can't be matched to a food, so for such a meal one entry is still enough.
- **Log meal** adds only the foods that are missing and keeps swaps. It answers 409 when nothing is missing.
- **Options.** Choosing another option deletes nothing. Logging it removes the entries of the meal's other options.

## The plan in force on a day

- **Problem.** Saving a new version archives the earlier one, so a draft's first version no longer looked like a draft and counted for the days before. The client saw an unfinished plan. An active plan without a start date counted for all of the past, so a new client owed workouts from before the plan existed.
- **Rule** (`PlanRevisions.InForce`, diets and workouts). A version counts only once it was activated (`PlanRevision.ActivatedAt`); one archived as a draft never does. Without a start date it counts from the day it was activated and the client had the plan (`AssignedAt`). A start date the coach set counts, even in the past.
- **Older plans.** The migration `PlanActivation` takes the creation date for both. Whether an archived version was a draft is unknown, so it is taken as active: no client loses the history of a plan they followed.
- **Where it shows.** The client's day, the calendar, analytics, reports and adherence all use this rule.

## Accounts created at the same moment

- **Problem.** Coaches who invited clients at the same moment refused each other with 409, for two reasons. The first account of a role also created the role, and only one could. And a database created by hand lacks `READ_COMMITTED_SNAPSHOT`, which EF Core sets on the ones it creates, so saving accounts deadlocked.
- **Fix.** The migration `SimultaneousAccounts` adds the three roles and turns the setting on. The deployment guide names the permission it needs.

## Plans saved at the same moment

- **Problem.** Coaches who saved their own plans in place at the same moment refused each other with 409 (34 of 40 saves with eight coaches), and reloading, as the message says, lost what they typed. Deleting the old rows cascades, and SQL Server locks ranges that reach into other plans.
- **Fix.** `PlanContentLock`: saves that delete plan content take turns, separately for diets and workouts. Saves that only add content still run together.

## Arabic search

- **Problem.** "أرز" did not find "ارز", so clients and coaches missed foods that exist.
- **Fix.** `SearchText.Fold` treats أ إ آ ٱ as ا, ى as ي and ة as ه, and ignores diacritics and the tatweel, in the stored and the typed text. ؤ, ئ and a standalone ء stay as they are. It covers the names of foods, exercises, tests, clients (also in check-ins, chat and submissions), forms and saved plans. The web client's pickers use the same rules.

## An expired client can write in the chat

The default access rule for chat with an Expired subscription is now Full, so a client can ask about renewing. Suspended and every other feature are unchanged, and the Administrator can still restrict it. A cell saved as read-only before this change was the default then and was never stored, so it opens too; set it again if it should stay read-only.

## Plan and report PDFs

- **Brand.** Plans show the coach's name and colour (they always showed CoachHub's). Text on a light brand colour is dark, and brand-coloured text is darkened until it reads well.
- **Arabic** pages run right to left: tables, tiles and headings. Signed numbers and ranges keep their written order.
- **Figures.** Calories and macros are whole numbers. The total "weight" of a plan is gone, because it adds up unlike foods.
- **Several variants.** The summary added up every variant of a plan, including hidden ones. It now shows only when the plan has one visible variant; otherwise each variant shows its own calories and macros.

## Figures the coach reads

- **Adherence.** Steps, water and sleep counted the days before the client joined as missed days. They now count from the join date.
- **Since the start.** The change in weight and body fat counts from the profile's starting value when the coach has one, otherwise from the first entry as before. The PDF reports use the same figure.
- **Check-in answers** come in the order of the form, not of the alphabet.
- **Imported exercises** get their primary muscle when the legacy category names a muscle group: Back, Chest, Shoulders, Biceps, Triceps, Glutes and Forearms, 110 of the 156. The 46 in Lower Body, Core and Cardio stay without one, because the category doesn't say which muscle; an administrator sets it. Exercises that were imported before are not changed.

## Known limits

- After a transfer, a client who is signed in keeps the previous token until it renews (15 minutes at most) and gets 404 meanwhile. This is the P2 session window.
- A password reset does not lift a lockout that is still running.
