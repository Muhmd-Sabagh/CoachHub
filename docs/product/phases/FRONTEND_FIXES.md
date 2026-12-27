# Frontend fixes before launch

**Roadmap:** backlog item "Raw IDs on `/operations`" (found in P18A), plus bugs from the QA round and the gym coach's trial of 2026-12-26 · **Status:** delivered; not a numbered phase.
**Covers:** §43, §47 and §58 screens, D5 invitations, and the mobile-first rule. The API is unchanged.

## Delivered

- **Operations.** Accounts, reminders and plan delivery use pickers. The account form lists clients without a login; delivery goes client, plan, version, diet variant, and shows what was sent before.
- **Plans.** "Assign" picks a client instead of asking for an ID. Food and exercise fields search the whole catalog, not its first 100 entries.
- **Audit.** Filter by client name; times are the user's local time.
- **Invitation and password reset.** The invitation page welcomes the client and signs them in afterwards. Refusals list every reason, and a dead link offers a new one.
- **Catalog pictures.** Administrators upload and preview them. Coaches see the current picture and can remove it.
- **Client uploads.** Coaches open check-in and assessment files, which a plain link could not do without the token.
- **Dialogs.** Focus moves in and returns, Tab stays inside, Escape closes, and errors show inside the dialog.
- **Money fields** refuse a third decimal with a message instead of rounding.
- **Training charts** draw again: ApexCharts failed on an undefined axis title.
- **Spacing and phones.** Card padding, a compact header, and the client's home tables as label and value lines, so Arabic words no longer break.

### Second round

- **Meal log.** Each planned food shows whether it was eaten or what replaced it, and a partly logged meal offers "Log the rest". After choosing another meal option, the screen says that logging it replaces the first. The rules are the server's (P8).
- **Plan editor.** Diet variants and workout days can be removed (one always stays). Variants, meals, meal options and workout days take an Arabic name.
- **Copying a plan** asks for the client and dates. The copy is a draft.
- **Suspending a subscription** uses a form with a date field, and an administrator confirms a transfer.
- **Invoices bill a period.** The form offers the subscription's sale and renewals that have no invoice yet, oldest first, with the price agreed for each. A period whose invoice was refunded in full comes after them, marked as refunded, and can be billed again (`refundedPeriods`). The list shows the period billed.
- **Arabic search.** Pickers compare names through `searchText`: hamza on alef, ta marbuta, alef maqsura, diacritics and tatweel make no difference. The server folds names the same way; keep the two in step.
- **Incomplete plans.** Saving names the row without a food, alternative or exercise (`plan-checks.ts`). Saving an active plan with an empty variant, meal, option or day asks first, because the client would see it empty.
- **Names in Arabic pages.** Catalog names sit in `<bdi>`, so "45 degree incline row" keeps its order.
- **Dates on charts.** A line chart's date axis is to scale and names the month in the interface language.
- **Read-only access.** Nutrition and Training offer no logging when the subscription doesn't allow it.
- **Labels.** Form questions are announced by screen readers, every audited record type has a name in both languages, and an English exercise name no longer moves the number beside it in Arabic.

## Decisions

- **The plan editor doesn't close on Escape**, because it can hold a lot of unsaved work.
- **A former client** (transferred away) stays filterable in the audit trail by clicking one of their rows.
- **Images for coaches** wait for `POST /media/library`, after the release.
- **The invoice currency** on the client's home appears once the API sends `currencyCode`.

## Verification

- Vitest, knip, the translation check and the production build.
- The smoke test against a real API and SQL Server, every role, English and Arabic, phone and desktop: the only findings are the expected 404s when one coach opens another coach's client.
- By hand in Chromium: each flow above.

## After the coach's last look (2026-12-27)

- **PDF files on phones.** Where the browser has no PDF viewer (`navigator.pdfViewerEnabled`), the plan preview offers a download instead of an empty frame, and elsewhere it can also be opened in a new tab. `openFile` saves a file the browser can't show under its own name.
- **Delivered plans on Home** open the client's plan screen. The link shows the current plan, which may be newer than the one that was sent, and is left out while the subscription blocks that screen.
- **Subscription texts.** A suspended client is told that the coach can resume, not to renew; a client whose subscription hasn't started, that everything opens then. An ended subscription says "Ended on", not "Ends".
- **After a transfer** the client's old token still names the previous coach, so every page was "not found" until it expired. A 404 on the client's own pages now fetches a new token and tries again, once per token.
