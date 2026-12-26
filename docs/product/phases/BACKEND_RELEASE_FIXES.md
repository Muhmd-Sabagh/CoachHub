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
