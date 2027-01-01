# Server fixes from the browser test (2026-12-29)

**Status:** delivered. QA ran every scenario in the browser on the owner's computer (master `e9ea31c`). These are the server findings; the screen findings are fixed separately.

## The reader's day

The server's "today" was the UTC day. Between midnight and 02:00 in Cairo (03:00 in summer) that is yesterday, so water, steps and sleep a client had just saved did not show, the day's food was left out of averages and reports, and a subscription sold that night was "not started yet".

- The web app sends its offset from UTC in minutes with every API request (`X-Utc-Offset`, `timeZoneInterceptor`). `ReaderTimeProvider` turns it into the request's local time zone, and services ask `timeProvider.Today()` (`ReaderDay`).
- Nothing is stored: there is no time zone setting and no migration. Coaches and clients in any country get their own day.
- Without a valid offset, and in background work, the day is the UTC day (`UtcToday()`). Limits on what may be written keep "up to tomorrow in UTC".
- Offsets outside −12:00 to +14:00 are ignored. A caller who invents an offset moves "today" by a day at most, which could give a client some hours of access around the start or end of a subscription. Accepted.

**Days of moments (2027-01-01).** The administrator's user activity and usage, the coach's recent activity, "Last activity" and the quiet-client rule also follow the reader's day (`DayOf`, `StartOf`).

**Left as it was.** Revenue periods start and end at midnight UTC, so a payment recorded at 00:30 in Cairo counts on the day before. PDF "submitted" dates and hourly reminders use UTC.

## Smaller fixes

| Finding | Fix |
|---|---|
| "(Parameter 'weightKg')" and "Actual value was -5" in messages | `DomainValidation.MessageOf` drops what .NET adds, so the message is also found in the catalog and translated. |
| A coach saw a choice's stored value, not the label the client picked | Answers carry `choiceLabels`; check-ins, forms and the CSV use them. |
| Food logging counted days before the client joined | Those days are left out of the nutrition analytics unless food was logged on them. |
| Any text up to 10 characters was a currency code | Three letters. The code of an existing currency is checked when it is next saved. |
| "same business key", record IDs in "was not found", "The input field is required." | Plain messages in both languages. A value of the wrong kind is reported at its field. |
| "Forgot password" accepted "bad" as an address | The address must be well formed, on the page and on the server. The answer still never tells whether an account exists. |

## Verification

- New tests: `ReaderDayTests` (SQL Server, with the clock at 22:50 UTC), `DomainValidationTests`, and cases in `LocalizationTests` and `CheckInWorkflowTests`.
- All unit and integration tests, the web app's tests, production build and dead-code check.
