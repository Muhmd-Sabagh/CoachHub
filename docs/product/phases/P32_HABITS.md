# P32 — Habits, streaks and badges

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P32 · **Status:** Delivered 2027-01-01.
**Covers:** §65, with §30, §31–§33, §37, §40, §51, §57.

A coach gives a client small things to do regularly. The client marks them on Home each day, and sees a streak grow and badges appear.

## What the coach gets

The client's file has a **Habits** tab. A habit has a name, days of the week, a first and an optional last day, notes, and one of five ways to be done:

| Kind | The day is done when |
|---|---|
| Done or not done | the client marks it |
| An amount | the number the client enters reaches the target, in the coach's own unit, such as pages |
| Steps, water, sleep | the client's own entries in Progress reach the target; nothing is entered twice. The target starts from the client's daily target |

Each habit shows the current and best streak, the last four weeks day by day, their percentage, and the badges.

## What the client gets

- **Home** lists the habits planned for today. One tap marks a habit; an amount is typed in; steps, water and sleep lead to Progress.
- **Habits** (from Home or Progress) shows every habit with its streak, badges and the last seven days. A forgotten day can still be recorded there.
- A message says when a badge is earned, and the next badge is always named.

## Decisions

- **A streak counts planned days done in a row.** Days the habit doesn't ask for neither add to it nor break it. Today only adds: it isn't missed until it is over.
- **Badges** come at 3, 7, 14, 30, 60, 100, 200 and 365 days in a row, for each habit.
- **Streaks and badges are calculated, never stored**, so correcting a day corrects them. Clearing the day that earned a badge takes the badge back.
- **A change counts from the day it is made.** A new target or new days never turn a past day into a missed one (`HabitTerms`).
- **Seven days back.** Older days of a marked or typed habit can't be recorded. Steps, water and sleep follow the rules of their own entries.
- **Ending and deleting.** An ended habit keeps its streak and badges and can't be changed or restarted; the coach adds a new one. A habit the client has recorded days for is ended, not deleted.
- **Access** follows the coach's rule for *Progress* (P16). While a client can't record, planned days count as missed.
- **Adherence is unchanged**: habits are not part of the score (§30).
- **A handover** moves habits with their history to the new coach (D7).
- **Limits.** 20 current habits per client.
- **No reminders yet.** A daily reminder needs phone notifications, which are a later feature.

## What changed

- `Habit`, `HabitTerms` and `HabitLog`; `HabitProgress` does the calculation, pure and unit-tested. Steps, water and sleep are read from the P11 entries.
- `GET`/`POST /clients/{id}/habits` and `PUT`/`DELETE …/{habitId}` (`CoachOnly`); `GET /me/habits` and `PUT /me/habits/{id}/days/{date}` (`ClientOnly`).
- Recording a habit counts as activity for the "went quiet" list (P24) and for the platform's usage counts. The progress export includes habit days.
- `/app/progress?section=lifestyle` opens the daily entries directly.

## Verification

- Domain tests: streaks with today open, unplanned days, badges, changed terms, ended and future habits, limits.
- `HabitTests` on SQL Server: recording and clearing days, the coach's view and the export; steps, water and sleep; change, end and delete; isolation between coaches and clients; a handover.
- Web specs for Home, the client's page, and the coach's tab and dialog.
- By hand on the Release build with an empty database: a coach gave four habits, the client recorded days on a phone and earned badges, in English and Arabic.
- The browser smoke test includes the new page and tab, in both languages on phone and desktop.

Migration: `Habits` (three tables).
