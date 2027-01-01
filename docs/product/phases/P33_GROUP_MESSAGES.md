# P33 — One message to many clients

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P33 · **Status:** Delivered 2027-01-01.
**Covers:** §66, with §41, §42, §62.

A coach writes one message and sends it to the clients they choose. Each client gets it in their own chat.

## What the coach gets

**Messages → Message many clients** (`/messages/many`):

- **The text**, up to 2,000 characters. `{name}` becomes each client's name.
- **The clients**, from all active ones. The list can be narrowed by name or group: on track, needs review, check-in overdue, subscription ended or ending soon, quiet. One tick takes everyone in the narrowed list, and the choice stays while the list changes.
- **What was sent before**, with how many got it and read it, and by name who did.

## What the client gets

An ordinary message from the coach in their chat, with the usual notification. They can answer it there. Nothing shows that others got it too.

## Decisions

- **Separate chats, not a group chat.** Clients never see each other (§62).
- **Clients are sent by ID, not by filter**, so the message goes to exactly the clients the coach ticked. If one was deactivated meanwhile, nothing is sent and the coach chooses again.
- **Sending runs in the background.** The clients are stored with the message, and a worker sends to each one on its own, normally within seconds. A restart continues where it stopped, and nobody gets the message twice.
- **Not sent** is shown when a client was deactivated before their turn, something failed, or the message waited for more than 24 hours.
- **It can't be taken back**, like any chat message, so the coach confirms the number of clients first.
- **Text only.** A chat file belongs to one client, so a file for many would need a copy for each.
- **A client without a login yet** finds the message when they join.
- **A handover** removes the client from the previous coach's record, like automatic steps (P31). The message stays in the client's archived chat.
- **Email copies** follow each client's own notification settings, so a message to many clients can send as many emails.
- **Limit:** 500 clients at once.

## What changed

- `GroupMessage` and `GroupMessageRecipient`; `GroupMessageSender` sends through `ChatService` as the coach, woken by `IGroupMessageSignal` and every minute by `GroupMessageWorker`.
- `GET`/`POST /group-messages` and `GET /group-messages/{id}/recipients` (`CoachOnly`).
- The dashboard's recent activity lists the message once. Chat messages the system sends for a coach, those of automatic steps included, no longer appear there; the audit trail keeps them.

## Verification

- Domain tests: text, limits, the client's name, each client handled once.
- `GroupMessageTests` on SQL Server: delivery through the worker, read status, notification and dashboard; only the coach's own active clients; two passes at the same time; late and deactivated clients; handover and deletion.
- Web spec: choosing across filters, confirmation, groups, read status, counts that refresh.
- By hand on the Release build, and the browser smoke test with the new page, in both languages on phone and desktop.

Migration: `GroupMessages` (two tables).
