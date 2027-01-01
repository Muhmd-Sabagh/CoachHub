# UI/UX review (2026-12-28)

**Status:** delivered. The owner asked for a professional review of every page, a written list of findings, and the fixes.

## How it was reviewed

- Administrator pages: in the owner's browser on the local copy (read only).
- Coach and client pages: on a separate copy with sample data, because the local database holds only an administrator.
- Every page at 1366 px and 390 px wide, in English and Arabic, light and dark; dialogs and editors too.

## Findings and fixes

| # | Severity | Finding | Fix |
|---|---|---|---|
| 1 | High | Dark mode, which follows the device, left white cards with invisible numbers, a white client area with invisible headings and faint tabs. | One set of colour tokens per theme in `styles.css`; per-element dark patches removed. |
| 2 | High | Clients had no way to switch the theme. | Theme button in the client top bar. |
| 3 | High | On a laptop-height screen the staff menu did not scroll, so Audit trail and Settings could not be reached. | The menu scrolls, is grouped (Clients, Programs, Business) and is more compact. |
| 4 | High | On staff phones the notifications panel ran off the screen. | The panel spans the top bar. |
| 5 | High | On phones, staff lists hid the status and actions behind sideways scrolling. | `.list-table`: each row becomes a labelled block. |
| 6 | Medium | A coach's brand colour could make links and buttons unreadable. | `ThemeService` derives readable text colours from the brand, per theme. |
| 7 | Medium | Two page-header styles; the large one used about 250 px. | One compact header. |
| 8 | Medium | Uneven filter bars, wrapped buttons, misaligned checkboxes. | Shared filter row; two filters a row on phones. |
| 9 | Medium | Two-letter codes and emoji as icons, one of them broken. | One SVG set, `app-icon`. |
| 10 | Medium | Menu names differed from page titles (Nutrition opened Foods, Training opened Exercises, Assessments opened Forms). | The menu uses the page's name in both languages. |
| 11 | Medium | Every status except the good ones had the same grey pill. | Green, amber, red or grey (`statusTone`). |
| 12 | Medium | Arabic: letter spacing broke joined letters, and phone numbers showed the plus sign on the wrong side. | No letter spacing in RTL; phone numbers in `bdi.ltr`. |
| 13 | Medium | Client profile: the last tabs were out of sight; form groups and food chips were unstyled. | Tabs wrap; `.field-group`, `.choice-grid` and chip styles. |
| 14 | Low | Empty tables showed a scrollbar; plan editor rows broke over several lines; add dialogs were titled like edits; Save and Cancel changed places on the calendar. | Fixed one by one. |

## Rules for new screens

- Use the tokens in `styles.css`. `--brand` fills, `--on-brand` is text on that fill, `--brand-ink` is brand-coloured text. Never write a `.dark` rule for one element.
- Icons come from `app-icon`; an icon-only button needs an `aria-label` and a `title`.
- A staff list that has a status or actions uses `.list-table` with `data-label` on its cells.
- A new menu page goes in a group in `ShellComponent` and carries the page's title.

## Left as it was

- Check-ins, tests, audit and the progress tables still scroll sideways inside their card on staff phones.
- Date fields follow the browser's own language, so they can show mm/dd/yyyy on an Arabic page.
- A real phone was not used; phone sizes were emulated in Chromium.

## Follow-up: browser test on the owner's computer (2026-12-29)

- Leaving a half-filled form asks first (`unsentAnswersGuard`), and a refused answer is shown at its question. The API must keep the question ID as the error key.
- An open dialog shows its own errors only: `styles.css` hides the page's error and success messages behind it, and closing a dialog clears its error.
- Dates offered as a default use the reader's own day (`isoDate`), never `toISOString()`.
- A chart without values shows a sentence, not an empty axis.
- "Goal" percentages say what they are: the share of days on target.
- Saving private notes confirms, and keeps a message that is being written.
- Recent activity names a client once; prices always show two decimals; a list nobody can add to says who can.

## Follow-up: second browser test (2027-01-01)

- A dialog that creates something opens empty, never with the last entry's values.
- A search that finds nothing says so and what to do next.
- A link inside a sentence is underlined and in the brand's text colour (`p > a` without a class).
- Actions stand on their own row, not inside a detail tile (`.client-links`).
- Arabic dates use the Arabic comma: `I18nService.formatDate` replaces Angular's.

Evening round on the owner's computer:

- Text people typed follows its own language: `dir="auto"` on a chat message, `<bdi>` around notes, replies and reasons, and `unicode-bidi: plaintext` on every text box. Where such text is cut with "…", put the cut on the `<bdi>`, or the wrong end disappears.
- Times are 24-hour everywhere: use `HH:mm`, never Angular's `shortTime` or `medium`.
- On a phone an empty `.table-scroll` table shows only its sentence, at the width of the screen.

## Verification

- Unit tests (new: theme contrast, status tones, menu per role), production build, dead-code check and translation check.
- The browser smoke test for every role, both widths and both languages. Its only findings are the expected 404s when Coach B opens Coach A's client.
