# Production deployment

This runbook defines the minimum production configuration and release evidence for CoachHub. It does not authorize a deployment by itself. Updated in P18 for multi-coach tenancy, branding, SignalR, reverse proxies and the product phases P0–P17, and in P23 for P19–P22 (Arabic, metric units, uploaded videos, subscription scheduling) and the runtime requirement, and in P30 for P25–P29 (platform boundary, coach plans, handover).

**The chosen host is MonsterASP (2026-12-27).** [MONSTERASP.md](MONSTERASP.md) has its steps and limits; this runbook holds the rules that apply on any host.

## Topology (version 1)

- **One API instance.** It serves the REST API, the SignalR hub (`/api/v1/realtime`) and four background workers: the notification outbox (`NotificationDispatcher`), the hourly event scanner (`EventNotificationWorker`), the automatic steps every ten minutes (`AutomationWorker`, P31) and the hourly subscription pass (`SubscriptionScheduleWorker`, P22: scheduled resume dates and the optional overdue-invoice suspension).
  - Run **exactly one instance**.
  - SignalR has no backplane, so a second instance would miss live messages for users connected elsewhere.
  - A host may overlap two processes for a moment while it recycles the site. Each worker pass takes a database lock (`WorkerPass`), so nothing is sent twice.
  - Scaling out needs a SignalR backplane (Redis or Azure SignalR) first. That is a planned change, not a configuration switch.
- **Angular** is built once (`npm run build`) and served as static files on the **same origin** as the API, which answers under `/api`. The API can serve it itself from its `webapp/` folder (`scripts/Build-DeployPackage.ps1`), or a separate web server can.
  - The refresh cookie is `SameSite=Strict` and scoped to `/api/v1/auth`, so a different origin would need an explicit narrow CORS policy and a cookie review.
  - Never use wildcard origins with credentials.
- **SQL Server**, and private storage for photos and files: a folder on the server or an S3-compatible bucket.

## Runtime

- **ASP.NET Core 10.0.13 or later** (P23). SignalR in 10.0.0–10.0.12 has a denial-of-service advisory (CVE-2026-70159). Install the latest 10.0 runtime on every server.
  - The API refuses to start on an older runtime outside Development and Testing, and logs the version it found.
  - `Verify-Release.ps1` fails when the machine running it has no 10.0.13+ runtime.
- **Node.js** is needed only to build the Angular app; nothing runs on Node in production.

## Production media provider

`Media__Provider` chooses where photos and files go. Record the choice, encryption, retention, deletion, backup and restore in the signed release record. In both cases the API serves the files through its authorized endpoints; none has a public address.

**`FileSystem`: a folder on the server.** Allowed in production since 2026-12-27 (owner decision, for MonsterASP); before, it was limited to development. It must be named explicitly: the shipped default stays `S3`, so forgetting the setting stops the start instead of writing files somewhere unexpected.

- `Media__StorageRoot` is absolute, or relative to the API's content root. The API does not start when the folder is inside its own folder, which deployments empty, or can't be written to.
- `Media__CapacityGigabytes` is the space available, for hosts that don't show the app its quota. From 90% on, or with less than 1 GB free on the disk, `/health/ready` answers `degraded`.
- The folder needs its own backup, with the database's. [MONSTERASP.md](MONSTERASP.md), step 6, shows how to check that both belong together after a restore.
- Files are not encrypted by the app. Use a host that encrypts its disks and backups, or accept it in the sign-off.
- Uploads are buffered in the folder's `.temp`, unless the host sets `ASPNETCORE_TEMP`.

**`S3`: AWS S3, Cloudflare R2, MinIO and compatible private endpoints.** The API does not start without the bucket, access key and secret key.

- Keep the bucket private, encrypted, access logged, and scoped to the configured key prefix.
- The key needs to read, write and delete objects, and to list the bucket. Without the list permission AWS reports a missing file as "access denied", and the API answers 500 instead of 404. A missing file is logged as an error with its storage key.

Shared files and chat attachments may be up to **50 MB** (video, Office documents, text; P14). Size the gateway's request-body limit for that (plus multipart overhead), and the storage's space and cost estimates too.

Changing the provider later means moving the files and their names by hand: the database keeps each file's name in the storage.

## Required environment values

Use the platform secret store and ASP.NET Core double-underscore configuration keys. Never commit these values.

| Setting | Environment key | Requirement |
| --- | --- | --- |
| SQL Server connection | `ConnectionStrings__CoachHubDatabase` | Encrypted connection, least-privileged application identity, backups enabled |
| JWT issuer | `Authentication__Jwt__Issuer` | Stable HTTPS application identity |
| JWT audience | `Authentication__Jwt__Audience` | Stable CoachHub web audience |
| JWT signing key | `Authentication__Jwt__SigningKey` | Random secret of at least 32 characters; rotate through the secret store (rotation signs everyone out within 15 minutes) |
| Access-token lifetime | `Authentication__Jwt__AccessTokenMinutes` | 5–60 minutes (default 15); sessions stay signed in through refresh tokens |
| Session lifetimes | `Authentication__Sessions__IdleDays`, `__AbsoluteDays`, `__RotationGraceSeconds` | Defaults 14 idle days, 30 absolute days, 30-second rotation grace. The refresh cookie is `Secure`, so the site must be served over HTTPS |
| Bootstrap enabled | `Authentication__BootstrapAdmin__Enabled` | `false` after the first controlled bootstrap |
| Bootstrap credentials | matching bootstrap keys | Supply only during a supervised first start, then remove and rotate |
| Media storage | `Media__Provider`, then `Media__StorageRoot` and `Media__CapacityGigabytes`, or the bucket's name and keys | Private only; see "Production media provider" above |
| Link-signing key certificate | `DataProtection__CertificatePath`, `DataProtection__CertificatePassword` | Path and password of a PKCS #12 file with its private key. Recommended; see "Link-signing keys" below |
| Password reset URL | `Authentication__Experience__PasswordResetUrl` | Trusted HTTPS Angular reset route. Invitations (D5, P26) and links in notification emails use it too, so it must be the production origin. Start-up fails while it is missing, not HTTPS, local, or still the shipped placeholder |
| Platform domain | `Branding__PlatformDomain` | The platform's own domain (e.g. `coachhub.example`); a host `coacha.coachhub.example` then shows coach A's brand before sign-in. Optional; custom domains work without it |
| Trusted proxies | `ReverseProxy__KnownProxies__0`, `ReverseProxy__KnownNetworks__0`, `ReverseProxy__ForwardLimit` | The addresses or CIDR ranges of the load balancer/gateway in front of the API, and the number of proxy hops (default 1). See below |
| SMTP | `Communications__FromEmail`, host/user/password keys | **Required.** Invitations and password resets are emails, so without SMTP no coach or client can get in and nobody can reset a password. The API starts without it but logs an error |
| WhatsApp | phone-number ID/access-token keys | Required only when WhatsApp delivery is enabled |

## Link-signing keys

Invitation links (7 days) and password-reset links (1 day) are signed with ASP.NET Core Data Protection keys. The API keeps them in the `DataProtectionKeys` table, so links keep working after a redeploy, a new server or a restart. The application identity needs read and insert access to that table.

- **Encryption.** Without a certificate the keys are readable in the database and in **every backup of it**, and the API logs a warning at start-up. Someone who holds such a copy could forge a reset link. Set the certificate to encrypt new keys; a certificate that can't be read stops start-up.
- **Set the certificate before the first start.** Keys that were already stored unencrypted stay that way until they are deleted.
- **Keep the certificate safe and unchanged.** Losing or replacing it makes the stored keys unreadable: the API creates a new key, and every invitation or reset link still pending stops working. Invite those people again.
- **Restores.** A restored backup keeps its links working only with the same certificate.

## Reverse proxy, TLS and WebSockets

- **TLS.** Terminate TLS 1.2 or later and redirect HTTP to HTTPS. The API sends HSTS outside Development.
- **Forwarded headers (P18).** The API takes the client address and scheme from `X-Forwarded-For` and `X-Forwarded-Proto` only when the request comes from a configured `ReverseProxy` address or network (loopback is always trusted). Invalid entries stop start-up.
  - Without this setting, every request appears to come from the proxy. The per-address limits (sign-in 10/min, session refresh 30/min, branding 120/min) would then be shared by all users, so one attacker could lock everyone out of sign-in.
  - The proxy must **overwrite**, not append to, `X-Forwarded-For` from the internet.
- **SignalR (P14).** `/api/v1/realtime` needs WebSockets through the proxy: allow the `Upgrade`/`Connection` headers, and keep idle timeouts above 30 seconds (SignalR's keep-alive is 15 s). Server-sent events and long polling are fallbacks, not a target.
  - The hub takes the access token from the `access_token` query parameter on that path only, because browsers can't set headers on WebSockets. **Disable query-string logging for `/api/v1/realtime`** at the proxy, gateway, WAF and APM, or redact `access_token`. The token lives 15 minutes.
- **Custom domains and subdomains (D1, P4).** Each coach host (`coacha.coachhub.example`, `coach-a.com`) needs DNS and a TLS certificate at the proxy, usually a wildcard for the platform domain plus one per custom domain. Administrators assign hosts in the app; DNS and TLS remain a deployment task. Every host routes to the same API and web app.
- **Request limits.** Allow request bodies up to ~55 MB on the media and file upload routes and keep a smaller limit elsewhere.

## Platform controls

- Enable request/body size limits, WAF or gateway throttling, centralized structured logs, alerting, and time synchronization.
- Allow the application identity only the database and media operations it needs. Do not grant schema-owner or storage-account-owner rights at runtime.
- Keep SQL backups and private media backups encrypted. Test restore procedures and deletion propagation.
- Do not expose `.coachhub-media`, data exports, migration artifacts, test results, smoke-test output, or source directories through the web server.
- Restrict `/health` and `/health/ready` to the load balancer or private network. Their payloads are deliberately minimal and contain no dependency or version details.
  - `/health` (liveness) only says that the process answers. Use it to decide on a restart.
  - `/health/ready` (readiness) answers `200` when the database responds within 5 seconds and has every migration this build needs, otherwise `503`; the log says why. `{"status":"degraded"}`, also `200`, means that the space for uploaded files runs low: keep sending traffic, but alert someone. Use it to decide whether to send traffic, and as the first check after a deployment. It allows 120 requests a minute per address. The application identity needs read access to `__EFMigrationsHistory`.
- Grant application identities append/read access to `AuditEntries`, but no routine update/delete permission. Approve retention, archive, legal-hold, and database-administrator access before go-live.
- Every API response is `Cache-Control: no-store` unless the endpoint opts in (only the public brand images, one hour). Don't let a CDN or proxy cache `/api` otherwise.

## Tenancy and data rules to verify in staging

- **Coaches are tenants (D1).** Coach A must get `404` for Coach B's clients, plans, files, photos and chats. Administrators get `403` for anything about clients (D8); clients see only their own data (D5).
- **Transfers (D7).** A client moves only through a handover: their coach offers, the client agrees, the new coach accepts (P29). Then coaching records follow the client to the new coach, commercial records stay with the selling coach, and the previous chat is archived for the client.
- **Revenue (D6).** The coach's dashboard reports settled payments minus refunds in the period, per currency, never subscription prices.
- **Audit (D2).** Every change records entity, client, user, operation, previous and new values, and UTC time; no secrets.
- **Subscription access (P16).** Expired and Suspended clients are read-only by default; each coach's rules apply, starting from the Administrator's default (P29).

## Release procedure

1. Merge only a pull request whose `Release readiness` workflow passed.
2. Run `./scripts/Verify-Release.ps1` against the exact commit being promoted and retain `artifacts/test-results` with the release record.
3. Build immutable API and Angular artifacts from that commit (`./scripts/Build-DeployPackage.ps1`, which also writes the database script); do not rebuild between environments.
4. Back up the database, verify the backup, and run EF Core migrations (`dotnet ef migrations script --idempotent`, reviewed) using a controlled migration identity. Migrations are never applied at start-up.
   - Apply the script with `sqlcmd -I -b -i <script>`. `-I` turns on quoted identifiers, which the filtered indexes need; without it the script fails on an empty database. `-b` stops at the first error.
   - The migration identity needs `ALTER` on the database: the script turns on `READ_COMMITTED_SNAPSHOT` where it is off (a database created by hand). This ends other connections once, so stop the API first. Without the setting, requests that create accounts at the same moment deadlock and answer 409.
   - The script can be run again: applied migrations are skipped. `DeploymentScriptTests` runs it twice on an empty database and on one with data.
   - Afterwards `/health/ready` must answer `200`.
5. Deploy to staging with production-equivalent identity, database permissions, proxy headers, WebSockets and private media settings.
   - **Legacy catalog (first deployment only).** Import foods and exercises as an Administrator: `./scripts/migration/Import-LegacyCatalog.ps1 -ApiBaseUrl https://<staging host> -MediaRoot <legacy media folder>` with `COACHHUB_ACCESS_TOKEN` set to an Administrator's access token. Expect 91 foods and 156 exercises with zero `Invalid` rows. Run it a second time: every row must report `AlreadyImported`. Keep the receipt (`artifacts/migration/legacy-catalog-receipt.json`) with the release record.
6. Run the browser smoke test (`scripts/smoke`, see its README) against staging with a throwaway administrator, two coaches and a client who accepted their invitations (`SMOKE_COACH_A_…`, `SMOKE_COACH_B_…` and `SMOKE_CLIENT_EMAIL`, `…_PASSWORD`), because staging sends real mail. It must report no stuck screens, no horizontal scrolling, no console errors, no API 5xx and no accessibility findings, in English and Arabic at phone and desktop widths. The only expected findings are Coach B's 404s on Coach A's client.
7. **Manual staging pass** (the smoke test only opens screens):
   - Administrator: create a coach plan, invite two coaches with it (one on a trial), record a payment for the other, give each a subdomain on the Coaches page, and confirm the dashboard shows counts and the menu has nothing about clients (D8). Each coach sets their brand, and the login page shows it on their host.
   - Coach A: create a client and invite them, build and deliver a diet and a workout plan (save in place and as a new version, D4), schedule a check-in, assign a test, add training days and an event.
   - Client (on a phone): set the password from the invitation, log food and a workout, record weight and a photo, submit the check-in, record the test, chat with a file attached, and open the calendar.
   - Coach A: review the check-in, see the live chat message arrive without reloading, and open the client's weekly report and its PDF in English and Arabic.
   - Coach B: confirm `404` on Coach A's client in the browser and through the API.
   - Billing: issue an invoice, settle it partly and then fully, refund part, and confirm the coach dashboard shows net revenue per currency. Suspend and resume the subscription, and confirm the client's banner and refused actions while it's suspended.
   - Subscription scheduling (P22): suspend with a resume date of tomorrow and confirm it runs again the next day. If the business wants automatic suspension for overdue invoices, the Administrator sets the default days under Settings, or a coach their own; confirm an overdue invoice suspends the subscription within an hour and paying it resumes it.
   - Plans (P22): while the client has logged a meal today, the coach saves the diet as a new version; the client's day keeps the chosen option and the logged meal.
   - Arabic: repeat the client's phone pass and the coach's review in Arabic. Units read كجم، جم، سم، مل (metric only, owner decision 2026-11-02).
   - Exports: download the coach's CSVs and the Administrator's list of coaches and open them in a spreadsheet app, including Arabic text.
   - Default library: Coach A changes the calories of a default food and hides a default exercise; Coach B still sees the defaults, and Coach A can go back to them.
   - Coach A sets one rule of their own for clients without a subscription; it applies to their client only.
   - Hand the client over: Coach A offers them to Coach B, the client agrees, and Coach B accepts. Confirm the archived chat and that the records moved per D7.
8. Confirm anonymous requests receive `401` on staff, client and media routes, login throttling returns `429` per client address (through the proxy), and responses carry `Cache-Control: no-store`.
9. In the audit trail, confirm the staging changes name the actor, client and previous values, and contain no passwords or tokens.
10. Dispatch test email/WhatsApp notifications and confirm bounded failures when a provider is intentionally disabled.
11. Complete and sign `docs/deployment/PRODUCTION_SIGNOFF.md`, then promote and monitor errors, latency, rate-limit events and WebSocket connection failures.

## Secret and legacy-data handling

The legacy export source configuration contained a legacy production database credential outside this repository. Rotate that database credential before deployment, remove it from local config files, and review database access logs. Treat `data/legacy-catalog` as controlled migration input: it contains business catalog data and media, must not be web-served, and should follow the approved retention policy. Only foods and exercises are imported; the owner settled on 2026-10-12 that no other legacy data needs preserving.

## Rollback

Rollback the immutable application artifact first. Only reverse a database migration when a tested down-migration and data-loss assessment exist; otherwise restore forward with a corrective migration. If sensitive media was accidentally exposed, revoke provider access immediately, rotate signing credentials, preserve audit logs, and start the incident response process.
