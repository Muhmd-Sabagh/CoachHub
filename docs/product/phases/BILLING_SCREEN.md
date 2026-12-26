# Billing screen

**Roadmap:** backlog item "Billing screens" (found in P18A) · **Status:** delivered; not a numbered phase.
**Covers:** §47 (invoices, payments, refunds), D7 (commercial records stay with the selling coach).

## Delivered

The invoice part of `/operations` is its own component (`client/coachhub-web/src/app/features/billing`). The API is unchanged.

- **Pickers instead of IDs.** Client, subscription, currency and payment account are chosen by name. Choosing a subscription offers its periods without an invoice; the period fills in the currency and price.
- **Invoice list.** Client names, amounts with their currency, due dates, and a client filter. The API returns the latest 200 invoices, so the filter is also how to reach a client's older ones.
- **Payments** are recorded from the invoice's row, with the balance filled in.
- **Refunds** are recorded from the payment they return, up to what is left of it, with a reason. They only record money already returned.
- **Voiding** is offered for unpaid invoices only, after a confirmation.

## Decisions

- **A client who moved to another coach** shows as "Former client": the invoice stays with the coach who sold it, who can no longer read the client.
- **A refunded invoice isn't voided** from the screen, although the API accepts it, because that would replace its "Refunded" status.
- **A due date is a day**, sent as the end of that day where the user is. "Today" is therefore accepted.
- **Administrators** see each client's and payment account's coach next to the name. The API still refuses an account of another coach.

## Not covered

The account and plan-delivery forms on `/operations` took raw IDs until [FRONTEND_FIXES.md](FRONTEND_FIXES.md).

## Verification

- Vitest: `billing.component.spec.ts`, `all-pages.spec.ts`.
- Browser (Chromium, with a mocked API): list, issue, refund and void in English and Arabic at 1366 px and 390 px. The smoke test against a real API has not been run for this change.
