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

## Decisions

- **The plan editor doesn't close on Escape**, because it can hold a lot of unsaved work.
- **A former client** (transferred away) stays filterable in the audit trail by clicking one of their rows.
- **Images for coaches** wait for `POST /media/library`, after the release.
- **The invoice currency** on the client's home appears once the API sends `currencyCode`.

## Verification

- Vitest, knip, the translation check and the production build.
- The smoke test against a real API and SQL Server, every role, English and Arabic, phone and desktop: the only findings are the expected 404s when one coach opens another coach's client.
- By hand in Chromium: each flow above.
