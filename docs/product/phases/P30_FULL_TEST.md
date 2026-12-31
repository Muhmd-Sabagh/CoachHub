# P30 — Full test and release

**Roadmap:** [ROADMAP.md](../ROADMAP.md) § P30 · **Status:** Full test passed 2026-12-31 on commit `01ea79c`. Staging and the owner's sign-off are open.
**Covers:** §60 (release), and D1–D8 as delivered in P25–P29.

The hosting package was built with `Build-DeployPackage.ps1` and run as Production, with the site's own database user, on an empty database made by the package's script.

## Results

| Area | What ran | Result |
|---|---|---|
| Database script | Twice on an empty database | No errors; the second run changes nothing |
| Default library | 91 foods and 156 exercises, with stand-in pictures | All imported; the second run reports all as already there |
| Server flows | About 330 checks as the Administrator, two coaches and clients: joining, plans and versions, diary, workouts, progress, check-ins, tests, chat, files, calendar, billing, revenue, reports, exports, and one coach against another's data | Passed |
| Every page | 272 page visits as each role, in English and Arabic, on phone and desktop | Only the expected 404s of Coach B on Coach A's client |
| Browser flows | Invitations of a coach and a client, weak password and used link, billing, check-in photos, the plan's client limit, grace, read-only, payment, a coach's own rules, handover | Passed |
| Platform boundary | The Administrator's dashboard and lists; every client address refused | Counts only, no client names |
| Memory | After all of the above, on Linux | 218 MB private, 493 MB total at the highest |

Older test scripts still expected what P25, P28 and P29 changed on purpose (the Administrator opening clients, the platform export, the direct transfer). Those checks were changed or left out.

## Fixed

- **Running the import again stored every picture a second time**, unused. The runbook asks for a second run. The script now deletes a picture that the server didn't need.
- The import script found no pictures outside Windows.
- The browser smoke test couldn't run with accounts that were invited by hand, as staging needs.

## Security review of P25–P29

- `IgnoreQueryFilters`: the new uses return counts or yes/no, or read catalogue entries by the ids of a plan the caller may open. Each is a query of its own.
- `ISystemWork` has one user, the receiving side of a handover, which checks the coach itself.
- No anonymous endpoint and no raw SQL were added.
- NuGet: no known vulnerabilities. npm: one, see below.

## Open

- **`ws` 7.5.15 (npm, high).** SignalR's client uses it in Node only, so it isn't in the web app that browsers load. The fix, 7.5.16, is two weeks old on 2027-01-01, and the project waits that long before taking a package. Update it before the release commit.
- **Memory on the host.** The total comes close to 512 MB. MonsterASP says it counts private memory, which leaves room; [MONSTERASP.md](../../deployment/MONSTERASP.md) has the staging check.
- **Staging and sign-off** need the owner: the hosting plan, domain and email, then [PRODUCTION_SIGNOFF.md](../../deployment/PRODUCTION_SIGNOFF.md). Windows and IIS, real email, WhatsApp and real phones were not tested here.
