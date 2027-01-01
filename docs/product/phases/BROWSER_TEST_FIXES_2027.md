# Fixes from the browser test of P25–P33 (2027-01-01)

**Status:** delivered. QA ran master `0e6e30f` in the browser on the owner's computer. No P1 or P2. These are the six P3s in the features of P25–P33; the other findings are handled separately.

| Finding | Fix |
|---|---|
| Invitation and password-reset emails showed the address as plain text | `BrandedEmail` turns `http` and `https` addresses into links. The text is still HTML-encoded, and punctuation after an address stays outside the link. |
| The Administrator's audit filter had no coach plans | Coach plan, Plan of a coach and Payment by a coach are in the filter. Coaches get the last two, for their own plan. |
| Deactivating a coach took one click | It asks first and says what happens. Activating doesn't ask. |
| A plan's price read "500.5" | Plan prices show two decimals, like payments. |
| Long sign-in emails were cut off on a phone | Cells of `.list-table` break long words, on every staff list. |
| A read-only chat kept its message box, and opening it didn't count as read | The box gives way to a line that says why. Marking messages read declares `[AllowedWhenReadOnly]`, which the client access rules now respect too; a blocked chat still refuses it. |

## Verification

- New cases in `BrandedEmailTests`, `SubscriptionAccessEndpointTests`, and the chat and coaches component tests.
- Each fix checked in the release build on an empty database: 390 px, English and Arabic.
- Not covered by QA's test: a plan that has ended (the app takes no end date in the past). `CoachPlans` integration tests cover it.
