# Hosting on MonsterASP

The owner chose [MonsterASP](https://help.monsterasp.net/) on 2026-12-27: shared Windows hosting on IIS. This guide covers what is specific to it. [PRODUCTION_DEPLOYMENT.md](PRODUCTION_DEPLOYMENT.md) still applies, and [PRODUCTION_SIGNOFF.md](PRODUCTION_SIGNOFF.md) is still signed before launch.

Facts about the host come from its help pages, read on 2026-12-27. Items marked **confirm on staging** could not be checked without an account.

## What to have ready

| Item | Detail |
| --- | --- |
| Premium plan | Needed for custom domains, the SMTP relay, daily database backups and "always running". 512 MB of memory per site; each extra 512 MB costs $1 a month. |
| One website | It serves the web app and the API together, so they share one origin. |
| One MSSQL database | 2 GB, can be extended to 50 GB. |
| Space for photos and files | The site's own `private` folder (owner decision, 2026-12-27). It is outside `wwwroot`, has no web address, and deployments don't touch it. The plan has 25 GB for the whole site. An S3-compatible bucket from another provider stays possible (PRODUCTION_DEPLOYMENT.md). |
| A domain | Needed for HTTPS on your own name, and the SMTP relay refuses the host's shared names as senders. |

Create a **staging** website and database first, with their own secrets. Two websites can't share a folder, so staging has its own `private` folder too.

## 1. Build the package

On a machine with the .NET SDK, Node.js and `dotnet-ef`, from the commit that passed `Verify-Release.ps1`:

```powershell
./scripts/Build-DeployPackage.ps1
```

It writes to `artifacts/deploy`:

- `site.zip`: the content of the site's `wwwroot`. The API, `web.config`, and `webapp/` with the built web app.
- `database.sql`: the database script for this version.

The package holds no secrets. The API serves files from `webapp/` only; settings and assemblies beside it are never served (`WebAppHostingTests`).

The API refuses to start on an ASP.NET Core runtime older than 10.0.13. If the host's is older (**confirm on staging**), build with `-SelfContained`, which brings its own runtime. You then rebuild and redeploy for every .NET security update.

## 2. Database

**Two users.** The database's main user is `db_owner`; use it only for the script and for administration. On the database's **Users** page add a second user with **Read+Write** and use that one for the app. That user can't sign in with SQL Server Management Studio (SSMS), which is fine.

**Run the script before each new version:**

1. Stop the website (see step 5).
2. Take a backup: **Backups → Create BAK file**, and wait until it finishes.
3. Turn on **Remote access** on the Users page, and run the script as the main user from your own machine:
   ```powershell
   sqlcmd -S dbXXXX.public.databaseasp.net -d dbXXXX -U dbXXXX -I -b -i artifacts/deploy/database.sql
   ```
   It asks for the password. Check that it ends without an error; `-b` stops at the first one.
4. Turn remote access off again. It is open to any address while on.

Don't use the control panel's **Import SQL file** for this: its page doesn't say that it stops at the first error, and a step that fails halfway could be recorded as done.

The script needs no server permissions. It was run twice as a `db_owner` with nothing else on SQL Server 2025. It also turns on `READ_COMMITTED_SNAPSHOT`, which the app needs (**confirm on staging**). As the main user, this must answer `1`:

```sql
SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID();
```

If it doesn't, ask support to turn it on for the database.

**Protect the audit trail.** The app itself never changes audit rows. To make the database refuse it too, run once as the main user, with the app user's name:

```sql
DENY UPDATE, DELETE ON dbo.AuditEntries TO [the app user];
```

**Backups.** Premium databases are backed up once a day. There is no point-in-time recovery, so a failure can lose up to a day of clients' entries. Take a manual backup before every release, download one regularly to another place, and test a restore on staging. The owner accepts this in the sign-off.

## 3. Settings

Set these under **Websites → the site → Scripting → Environment variables**. Never put them in `web.config` or `appsettings.json`. They apply after **Restart application**. The full list is in PRODUCTION_DEPLOYMENT.md.

| Name | Value |
| --- | --- |
| `ConnectionStrings__CoachHubDatabase` | The **local** connection string from the control panel, with the read+write user. Use `Encrypt=True;TrustServerCertificate=False`: the host's SQL Servers have valid certificates |
| `Authentication__Jwt__SigningKey` | A random secret of at least 32 characters |
| `Authentication__Experience__PasswordResetUrl` | `https://<your domain>/reset-password`. The API does not start without it |
| `Media__Provider` | `FileSystem`. Without it the app expects an S3 bucket and does not start |
| `Media__StorageRoot` | `../private/media`. It starts at `wwwroot`. Don't use a full path: it changes when the host moves the site |
| `Media__CapacityGigabytes` | `25`, the space of the plan. The app warns from 90% on (step 6) |
| `Communications__SmtpHost`, `__SmtpPort`, `__SmtpUser`, `__SmtpPassword`, `__FromEmail` | See step 4 |
| `Branding__PlatformDomain` | Your domain, if coaches get subdomains |
| `DataProtection__CertificatePath`, `DataProtection__CertificatePassword` | Recommended. Put the PFX file in the site's `private` folder, never in `wwwroot`, and give its full path. If the host ever moves the site, that path changes and the app does not start until it is corrected |
| `Authentication__BootstrapAdmin__Enabled`, `__Email`, `__Password` | For the first start only. Remove them after the first sign-in: while they are set, the API needs the database to start |

Leave `ASPNETCORE_ENVIRONMENT` unset, which means Production.

## 4. Site settings

- **Always running.** Ask for it with a support ticket (Premium, free). Without it the site stops after 3 hours without visitors, and with it emails, reminders and scheduled resumes.
- **Domain and HTTPS.** Add the domain under **Domains**, then **Enable HTTPS** for it. When `https://` works, turn on **HTTPS Redirect**.
- **Coach domains.** Each coach's own domain, and each coach subdomain, is added by hand: a DNS record, **Add domain** as an alias of this website, **Enable HTTPS**, then the host name on the coach's brand in CoachHub.
  - The control panel can't add a wildcard (`*.your-domain.com`). The help pages say support can on request. The host then issues a wildcard certificate if your domain uses its name servers; otherwise you bring your own certificate. Ask support first if you expect many coach subdomains.
- **Email.** Generate the SMTP login for the site. Use `siteXXXX.siteasp.net`, port **587**, and `Communications__SmtpUseSsl` = `true` (the default). Don't use port 465: the app speaks STARTTLS only.
  - `FromEmail` must be on your domain. Add the DKIM and SPF records the page shows.
  - The relay has an hourly limit, shown only in the control panel (**confirm on staging**), and doesn't allow bulk mail. CoachHub sends invitations, resets and notifications only; messages over the limit are retried.
- **Firewall.** Leave the defaults on.

## 5. Deploy a version

1. Press **Stop** on the site's Overview page, or upload an `app_offline.htm`. The site must be fully stopped while the database changes.
2. Run the database script (step 2).
3. In the file manager, delete everything in `wwwroot` except `app_offline.htm`. Old web app files would otherwise pile up.
4. Upload `site.zip` and unzip it directly into `/wwwroot`.
5. Start the site (delete `app_offline.htm`).
6. `https://<your domain>/health/ready` must answer `{"status":"ready"}`. Then run the checks in PRODUCTION_DEPLOYMENT.md, steps 6 to 10.

Ask people who had the app open to reload the page.

**Rollback:** the same steps with the previous package. Restore the database only if the script itself went wrong.

**Never delete the `private` folder.** It holds every client's photos and files. A deployment replaces `wwwroot` only.

**When the site doesn't start** (HTTP 500.30): **Logs → ASP.NET Core debug → Enabled** shows the reason, usually a missing setting. A failed start is not retried, so press **Restart application** after fixing it. Turn the log off afterwards; it slows the site down and fills its disk space.

## 6. Photos and files

They are in `private/media`, one file each under a random name. The database knows whose they are, and the app serves them only to people who may see them.

- **Start-up checks.** The app creates the folder. It does not start when the folder is inside `wwwroot` or can't be written to.
- **Space.** `https://<your domain>/health/ready` answers `{"status":"degraded"}` instead of `{"status":"ready"}` when the files use more than 90% of `Media__CapacityGigabytes`, or less than 1 GB is free on the disk. The app keeps working. Let an uptime monitor look for the word `ready` in that address every few minutes, so that somebody is told. The first answer after a start is always `ready`; the files are counted once an hour.
- **When the space is used up,** uploads are refused with a clear message, nothing half-written stays behind, and everything else keeps working.
- **Temporary files** are in `private/media/.temp`. The app empties what a crash left there.

**Backups.** The host backs up the site's files once a day, the `private` folder included, and keeps 14 days. Restoring them needs a **support ticket** that says what and from which day. The database you restore yourself.

- Up to a day of new photos and files can be lost, as with the database.
- Now and then, copy `private/media` to another place by SFTP, on the same day as a database backup. The files are health data: keep the copy encrypted.

**After a restore, check that files and database belong together.** They can come from different times:

- A record without its file: the app answers "The file is no longer available."
- A file without its record: nobody can open it. It only takes space.

To find both, save the names the database knows, as the main user:

```powershell
sqlcmd -S dbXXXX.public.databaseasp.net -d dbXXXX -U dbXXXX -h -1 -W -Q "SET NOCOUNT ON; SELECT StorageKey FROM dbo.Media" -o records.txt
```

Then compare them with a copy of `private/media` in the folder `media`:

```powershell
$records = @(Get-Content records.txt | Where-Object { $_ })
$files = @(Get-ChildItem media -File | ForEach-Object { $_.Name })
Compare-Object $records $files | Sort-Object SideIndicator
```

`<=` is a record without its file. Ask support for the files of a later day, or tell the people concerned to upload again. `=>` is a file without its record. **Keep these until you are sure the database is the right one:** they may be photos added after its backup. If everything matches, nothing is listed.

## How the app fits this host

- **Two processes for a moment.** When the host recycles the site, the new process starts before the old one ends. Every pass of a background worker takes a database lock (`WorkerPass`), so the two don't send the same email twice. The site still runs as **one** instance: live chat has no backplane.
- **Uploads.** `web.config` allows 55 MB a request, for files of up to 50 MB. IIS's own limit is about 30 MB.
- **Large files** pass through temporary files on disk, not memory. They stay inside the site (`private/media/.temp`), as the host asks. While a file uploads it needs up to twice its size in free space.
- **Memory.** The site restarts when it reaches 512 MB. `web.config` therefore caps the .NET heap at 256 MB, and images are processed one at a time, up to 50 megapixels (25 for progressive JPEG).

  | Load, on the published package | Peak private memory |
  | --- | --- |
  | 30 people browsing at once | 138 MB |
  | and PDF reports, and photo uploads (12 MP) | 248 MB |
  | and four people downloading a 50 MB video | 274 MB |
  | and the largest image (50 MP PNG) | 444 MB |

  Measured on Linux with SQL Server 2025, 2026-12-27. Without the changes, the largest image (100 MP PNG) alone needed 784 MB. In a second test, by QA, eight 50 MP images sent at once peaked at 320 MB of private memory, but at 636 MB of **total** memory: about 180 MB of the total is program files mapped from disk.

  The host's help calls its limit "private bytes", which is the lower figure. **Confirm on staging** which one it counts: send eight 50 MP PNG images at once and compare the **Resource** page with these figures. If it counts the total, or if normal use passes 400 MB, take the 1 GB option ($1 a month more) and raise `DOTNET_GCHeapHardLimit` in `web.config`.

## Confirm on staging

- [ ] The database script ran as the main user, and `READ_COMMITTED_SNAPSHOT` answers `1`.
- [ ] The host's ASP.NET Core runtime is 10.0.13 or later (the site starts without `-SelfContained`).
- [ ] Photos: upload one and open it. It is in `private/media`, and it is still there after a new version was deployed.
- [ ] While a file of almost 50 MB uploads, a temporary file shows in `private/media/.temp` and disappears afterwards.
- [ ] Ask support what happens when the site reaches 25 GB: whether writing fails, or the site is stopped. Answer: ______.
- [ ] The uptime monitor watches `/health/ready` for the word `ready`, and its alert reaches: ______.
- [ ] A shared file of almost 50 MB uploads and downloads again.
- [ ] Sign-in limits count per visitor. Try 11 wrong passwords within a minute on one network; the eleventh answers "too many requests". A phone on mobile data can still sign in. If it can't, the API sees one address for everyone: set `ReverseProxy__KnownProxies__0` (PRODUCTION_DEPLOYMENT.md).
- [ ] Chat messages arrive without a reload (WebSockets).
- [ ] An invitation and a password reset arrive by email, from your domain and not in spam. Hourly email limit: ______.
- [ ] A plan and a report open as PDF, in English and Arabic.
- [ ] `https://<site>/appsettings.json` and `https://<site>/web.config` answer 404.
- [ ] "Always running" is confirmed by support: a scheduled email goes out after a night without visitors.
- [ ] Memory: the host counts private or total memory: ______. Peak with eight 50 MP images at once: ______ MB, and the site did not restart. Peak during the manual pass: ______ MB.
- [ ] A database backup was restored on staging, a file was restored through a support ticket, and the comparison in step 6 was run.

## Sources

[How a website runs](https://help.monsterasp.net/websites/configuration/how-your-website-runs) ·
[Memory](https://help.monsterasp.net/websites/configuration/memory-limit) ·
[Always running](https://help.monsterasp.net/websites/configuration/always-running) ·
[Environment variables](https://help.monsterasp.net/websites/configuration/environment-variables) ·
[ZIP upload](https://help.monsterasp.net/websites/deploy/zip-file) ·
[app_offline](https://help.monsterasp.net/websites/deploy/app-offline) ·
[Failed starts](https://help.monsterasp.net/troubleshooting/common-errors/application-does-not-recover) ·
[Debug log](https://help.monsterasp.net/troubleshooting/logs/aspnet-core-debug-logging) ·
[SQL Server limits](https://help.monsterasp.net/databases/mssql/shared-server-limits) ·
[Database users](https://help.monsterasp.net/databases/mssql/users) ·
[Remote access](https://help.monsterasp.net/databases/mssql/remote-access) ·
[Backups](https://help.monsterasp.net/databases/mssql/backup) ·
[Private folder](https://help.monsterasp.net/websites/manage/private-folder) ·
[Site backups](https://help.monsterasp.net/websites/manage/backups) ·
[Subdomains and wildcards](https://help.monsterasp.net/domains-https/domains/subdomains) ·
[SMTP relay](https://help.monsterasp.net/emails/sending-from-applications/smtp-server)
