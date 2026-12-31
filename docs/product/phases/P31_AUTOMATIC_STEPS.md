# P31 — Automatic steps

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P31 · **Status:** Delivered 2026-12-31.
**Covers:** §64, with §3, §12, §20, §28, §41, §42.

A coach decides once what happens on each day after a client starts, and CoachHub does it: a welcome message, the first form, the starter plans and the check-ins.

## What the coach gets

- **Automatic steps** in the menu: named lists of steps. Each step has a day (1–365) and one of five actions:

| Step | What happens |
|---|---|
| Send a message | A chat message from the coach; `{name}` becomes the client's name |
| Ask for a form | The client is notified and opens the form from the notice. An initial assessment that they already sent is skipped |
| Give a diet plan / workout plan | The client gets their own active copy of a template (a plan without a client), from that day, with the template's length |
| Start check-ins | A check-in form every 1, 2 or 4 weeks on a weekday; replaces the current schedule |

- A list can start by itself for every client the coach adds, or by hand from the client's file.
- **Day 1** is the day the client sets their password. A client who already signs in starts at once.
- The client's file has an **Automatic steps** tab: what ran and when, what comes next, and buttons to skip a step, try a failed one again, or stop the list.
- When a step can't run, for example because its form was archived, the coach is notified and the other steps go on.

## Decisions

- **A client keeps the steps they started with.** Changing or deleting a list affects only clients who start later.
- **The time of day is the coach's**, taken from their browser's offset when they save the list. After a clock change, steps run an hour off until the list is saved again.
- **Steps run up to ten minutes late.** Those of a list started by hand, if due, have run when the screen answers.
- **Late steps.** Nothing runs while the coach is switched off or read-only (P26). Steps that are more than 7 days late afterwards are skipped, so clients don't receive old messages in a burst.
- **Who leaves.** Deactivating a client stops their lists. A handover (P29) removes them: they belong to the previous coach. Clients who arrive by handover don't start the new coach's lists by themselves.
- **Limits.** 50 lists per coach, 50 steps per list.

## What changed

- `Automation` with its steps (the list) and `AutomationRun` with its steps (one client's copy). `GET`/`POST /automations`, `PUT`/`DELETE /automations/{id}`, `GET`/`POST /clients/{id}/automations`, and `stop`, `skip` and `retry` below a run. All `CoachOnly`.
- `AutomationWorker` runs every ten minutes under `WorkerPass`. Each step has a scope and transaction of its own and is marked done inside it, so it happens once also when two processes overlap.
- `ISystemWork.RunAsCoachAsync`: a step runs in its coach's tenant with the coach's rights, never wider. The audit trail names the system as the one who did it.
- Steps use the services the coach's own screens use (chat, plan copies, check-in schedules), so the same rules and notices apply.
- Notifications `FormRequested` (client) and `AutomationProblem` (coach), each with an email preference.
- The client's file accepts `?tab=`, so a notice opens the right tab.

## Fixed on the way

- Following a notification about one client from another client's file left the first client on the screen. A screen now opens afresh when the address names another record (`RecordRouteReuse`); the client's forms had the same fault.

## Verification

- Domain tests: the coach's day and time, the end of a run, retry, and the fields each kind of step needs.
- `AutomationTests` on SQL Server: every kind of step for a new client who joins; start, skip and stop; a failed step and its retry; late steps; a switched-off coach; two passes at the same moment; a deactivated client; a handover; isolation between coaches.
- Web specs for the three screens and for opening another record.
- By hand on the Release build with an empty database: a coach built a list and started it for a client, who received the message, the form and the plan. A new client waited, joined and was started by the timed worker.
- The browser smoke test includes the new page and tab, in both languages on phone and desktop.

Migration: `AutomaticSteps` (four tables).
