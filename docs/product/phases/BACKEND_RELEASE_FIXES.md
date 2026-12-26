# Backend release fixes

Backend work that the production review of 2026-12-26 asked for, after P23. No change to D1–D6.

## Links survive a redeploy

- **Problem.** Nothing stored the ASP.NET Core Data Protection keys that sign invitation and password-reset links. Each new host or folder made its own keys, so a redeploy broke every link already emailed.
- **Change.** `KeyProtection` (Infrastructure/Security) keeps the keys in the `DataProtectionKeys` table under the fixed application name `CoachHub`. The migration `DataProtectionKeys` only adds that table.
- **Encryption** with a certificate is optional (`DataProtection:CertificatePath`, `DataProtection:CertificatePassword`). Without one the API warns at start-up outside Development and Testing. The owner decides in the sign-off.
- **Audit.** The keys never reach the audit trail.
- **Later.** Moving to a key vault changes only `KeyProtection`.
- **Tests.** `KeyProtectionTests`: a new host reads what the previous one protected, the certificate encrypts the stored key, an unreadable certificate stops start-up.

## Invitation and reset emails in both languages

- **Problem.** Both emails were written in English in the code (P19 asks for both languages).
- **Change.** The texts are in the message catalog (`notice.invitation.*`, `notice.passwordReset.*`). The language is the account's saved one, otherwise the language of the request: the inviting coach's interface, or the page the reset was asked from.

## Wrong settings are caught at start-up

- **Problem.** The shipped reset address (`https://coachhub.example/reset-password`) was accepted anywhere, so every invitation could carry a dead link. The runbook called SMTP optional.
- **Change.** `DeploymentSettings` stops start-up outside Development and Testing when the address is missing, relative, not HTTPS, local, the placeholder, or has a query string. Missing SMTP logs an error but does not stop the API: the rest works, and an outage of the mail settings should not take the site down.
- The development address now uses the port of the Angular development server (65194).

## Readiness

- **Problem.** `/health` always answered healthy, even without a database.
- **Change.** `/health/ready` answers `200` only when the database responds and has every migration of the build; otherwise `503`. It is anonymous like `/health`, says one status word, and has its own rate limit. `/health` stays the liveness probe.

## The upgrade script

- **Problem.** The documented way to upgrade, the idempotent script, failed on every database, also an empty one: `Invalid column name 'RevisionId'`. The script puts each migration step in one batch, and SQL Server compiles a batch before its new columns exist. Tests and CI migrate through EF Core, which doesn't have that problem.
- **Change.** The data steps of seven migrations run through `DeferredSql`, which wraps them in `EXEC`. Their effect is the same, and databases that already have them are not affected.
- The script also needs `sqlcmd -I` (quoted identifiers); the runbook now says so.
- **Tests.** `DeploymentScriptTests` runs the script twice on an empty database, and upgrades a database from the previous release with invoices and failed notifications: amounts are unchanged, every invoice gets its row version, only the last day's failed or stranded emails are scheduled again, and the second run changes nothing.
