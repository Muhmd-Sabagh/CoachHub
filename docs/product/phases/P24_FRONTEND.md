# P24 screens

How the web client shows the features of [P24](P24_COACH_TRIAL_FEATURES.md). The rules and figures are the server's; the screens never recompute them.

## 1 and 2. Subscriptions that end soon, and quiet clients

- **Client list.** It shows the subscription's end date, the last activity, and the "Ends soon" and "Quiet" flags. Two checkboxes filter by them, together with the other filters.
- **Dashboard.** Two counts link to that list, already filtered (`/clients?endsSoon=true`, `/clients?quiet=true`).
- **Settings.** The coach sets both numbers of days with the other coaching defaults.
- **Client.** Home shows the end date, and a note to ask the coach about renewing when it is near. A client never sees the quiet flag.
- **Notifications.** "Subscription ends soon" can be chosen for email copies like the other events.

## 3. Package price and duration

- Settings > Packages takes a usual price, currency and duration. The form refuses a price without a currency, and the other way round.
- Choosing the package on a new sale fills them in, and so does opening a renewal. Changing the package of an existing sale leaves its price alone.

## 4. Today on the client's Home

- `MyTodayComponent` reads the training day, the nutrition day and the check-ins from the same services as their screens.
- A check-in shows only when it is due, overdue or sent back for changes, and comes first.
- A blocked feature isn't requested at all; a read-only one opens its screen but offers no action. A part that fails to load is left out, because Home must not claim there is no plan.
- Today comes before the welcome card, so it is the first thing on a phone.

## 5. Context when reviewing a check-in

- Above the answers, the review shows the weight change and the adherence since the previous check-in, and the weight over the last 8 weeks as a chart with its numbers.
- A "Previous check-in" column stands beside each answer. Questions are matched on `questionStableKey`, never on their text; one without an earlier answer shows "–". A first check-in has no such column and says why.
- The context loads after the answers, so a failure there never blocks the review.
- **Photos.** A photo reaches the client's Photos only when its question records the front, side or back. The form builder starts a question with "Nothing (answer only)", which is easy to miss. It now says what that means under the choice, and marks such photo questions in the list. No pose is guessed.

## 6. Dashboard: messages, overdue invoices and activity

- "Unread messages" opens the chat. "Overdue invoices" shows the amount still to pay per currency and opens billing with "Overdue only" ticked (`/operations?overdue=true`).
- An activity line shows its count in brackets when it stands for several changes.

## File sizes

- Every upload checks the file's size before sending it (`shared/utilities/file-size.ts`), so a client doesn't spend phone data on a file the server refuses: 50 MB for videos, chat and shared files, 20 MB for photos and form answers, 5 MB for the profile picture, 1 MB for brand images. The limits repeat the API's; change both together.
- A form shows an upload's error at its question, because the top of a long form is off the screen.
