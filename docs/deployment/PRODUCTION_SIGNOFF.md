# CoachHub Production Sign-off

Release commit: __________  Release owner: __________  Date: __________

Prepared in P18 for the multi-coach release (P0–P17, P10A) and updated in P23 for P18A–P22 and in P30 for P24–P29. Every box needs evidence attached or a named owner; items marked *owner* can't be completed from the repository. See [PRODUCTION_DEPLOYMENT.md](PRODUCTION_DEPLOYMENT.md).

## Security and governance

- [ ] Legacy SQL credential rotated; old credential rejected; access-log review attached.
- [ ] JWT, bootstrap, SQL, media, SMTP, and WhatsApp secrets exist only in the platform secret store.
- [ ] *Owner* decision, link-signing keys: encrypted with a certificate (recommended), or stored unencrypted in the database and all its backups and accepted here: ______. Certificate owner, storage and expiry: ______.
- [ ] First Administrator created through a supervised bootstrap; bootstrap then disabled and its password removed/rotated.
- [ ] Audit retention period approved: ______. Archive location: ______. Legal-hold owner: ______.
- [ ] Routine app identity cannot update/delete `AuditEntries`, refunds, renewal transactions, or delivered-plan snapshots outside application rules.
- [ ] DBA/support access, approval workflow, and quarterly review owner recorded.
- [ ] Arabic interface reviewed by the owner: every screen is translated (P19 client area, P21 staff). Glossary (`docs/design/ARABIC_GLOSSARY.md`) and review samples approved by: ______.
- [ ] P18 security review findings closed or accepted (see `docs/product/phases/P18_HARDENING_RELEASE.md`), and the P23 re-review of P19–P22 (see `docs/product/phases/P23_RELEASE_READINESS.md`) and P30's of P25–P29 (see `docs/product/phases/P30_FULL_TEST.md`).
- [ ] `npm audit` clean on the release commit, or each finding accepted here: ______.

## Infrastructure

- [ ] Host: MonsterASP. Every item under "Confirm on staging" in [MONSTERASP.md](MONSTERASP.md) is done.
- [ ] **Single API instance** (no SignalR backplane), or a recorded scale-out design.
- [ ] ASP.NET Core runtime 10.0.13 or later on every API server (version: ______); the API started without the runtime error.
- [ ] Photos and files: storage in use (folder on the host, or S3-compatible bucket): ______. Not reachable by web address; deletion, backup and restore tested; 50 MB uploads work; low space alerts: ______.
- [ ] *Owner* accepts, for the folder on MonsterASP: files backed up daily for 14 days, restored only through a support ticket, and possibly from another time than the database: ______. Disk and backup encryption confirmed by the host, or accepted without: ______.
- [ ] SQL identity is least privileged; verified backups and a restore tested. *Owner* accepts daily backups without point-in-time recovery (up to a day of entries can be lost): ______.
- [ ] TLS/HSTS, request limits, WAF/rate limits, structured logs, alerts, time sync, and private health checks verified.
- [ ] `ReverseProxy` known proxies/networks set; sign-in throttling verified per client address through the proxy.
- [ ] WebSockets pass through to `/api/v1/realtime`; query-string logging disabled or redacted on that path.
- [ ] DNS and TLS for the platform domain, coach subdomains and custom domains; each brand verified on its login page.
- [ ] SMTP configured (required for invitations and password resets), with sender/domain controls verified; an invitation and a reset email received in English and Arabic, and their links open the production site.
- [ ] WhatsApp Cloud API credentials/templates verified if that channel is enabled.
- [ ] The load balancer sends traffic by `/health/ready`; both health paths are closed to the internet. (MonsterASP has no load balancer and leaves them open; they answer a status word only.)

## Migration and staging

- [ ] Legacy catalog import (foods and exercises only): counts and zero validation errors recorded; second pass all-idempotent.
- [ ] Exact release commit passed `scripts/Verify-Release.ps1`; results attached.
- [ ] Migrations applied from a reviewed idempotent script by the migration identity with `sqlcmd -I -b`; backup taken first; `/health/ready` answers `200`.
- [ ] Browser smoke test (`scripts/smoke`) on staging in English and Arabic, phone and desktop: no findings other than the expected tenant-isolation 404s; output attached.
- [ ] Manual staging pass (runbook step 7) completed as Administrator, Coach A, Coach B and Client: plans and versions (including a mid-day new version), tracking, check-ins, tests, live chat and files, calendar, billing and revenue, coach plans (invitation, limit, grace, read-only, payment), each coach's changes to default foods and exercises, each coach's client rules, a client handover, subscription access and scheduling, reports and PDFs (EN/AR), CSV exports; the client and coach passes repeated in Arabic with metric units.
- [ ] *Owner*: coach plans created with their names, prices and limits: ______. The storage limits of all coaches together fit the host's space.
- [ ] Overdue-invoice suspension decided as the default for coaches: off, or on after ______ days.
- [ ] Anonymous `401`, `429` throttling, `no-store` responses and audit contents verified (runbook steps 8–9).
- [ ] Immutable artifacts, rollback artifact, database recovery procedure, and monitoring window recorded.

## Legacy retirement

- [ ] Legacy app made read-only at: ______.
- [ ] Encrypted archive owner/location/access list recorded: ______.
- [ ] Retention end date approved: ______.
- [ ] Destruction/archive transition executed only after retention approval; evidence attached.

Final go/no-go: __________  Security: __________  Business owner: __________  Operations: __________
