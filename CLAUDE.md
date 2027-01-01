# CoachHub — Project Guidelines

CoachHub is a multi-coach online coaching platform: a .NET 10 modular monolith API plus an Angular 22 web client. It succeeds the legacy GYM-System.

## Source of truth

**[docs/product/REQUIREMENTS.md](docs/product/REQUIREMENTS.md) is the product source of truth.** Its decisions D1–D8 override every other document.

| Decision | Rule |
|---|---|
| **D1** | Multi-coach. Each **coach is a tenant** with their own branding. |
| **D2** | Audit records entity, affected client, user, operation, **previous value**, and UTC time. |
| **D3** | Measured or analysed data uses **structured typed fields**, not free text. |
| **D4** | Plans are **versioned**. On save, the coach chooses "save in place" or "save as new version". |
| **D5** | Clients log in. **Code-based public forms are retired.** |
| **D6** | Dashboards report **revenue** (per currency, with a defined recognition rule). |
| **D8** | The Administrator runs the **platform** (coaches, their plans, defaults) and never sees a coach's clients: counts only. |

**[docs/product/ROADMAP.md](docs/product/ROADMAP.md)** sets the approved phase order (P0–P18, then P18A, P19–P24, P25–P30 and P31–P33; P27 is postponed) and per-phase scope. Work one phase at a time on a `phase/pNN-<slug>` branch and record each phase in `docs/product/phases/PNN_<NAME>.md`.

The owner settled these on 2026-10-12, in addition to D1–D6:

- No data needs preserving, so migrations are re-baselined in P1.
- The `Staff` role is removed; the roles are Administrator, Coach and Client.
- Nutrition is built first after the foundation phases.
- The client UI is a mobile-first area inside the same Angular app.

And on 2026-10-22:

- The roles stay fixed (Administrator, Coach, Client) for this release; there are no configurable roles or permissions.
- No cross-coach access: a coach never sees another coach's clients or data, and the Administrator cannot grant it. This replaces the §62 clause "unless the Admin grants permission"; moving a client becomes a handover between coaches (P29).
- Arabic is part of every phase from P19 on, with Western digits.

And on 2026-11-02:

- Units are metric only: no inches, feet, pounds or fluid ounces, and no units setting. Abbreviations are kg, g, cm, m, ml in English and كجم, جم, سم, م, مل in Arabic.

And on 2026-12-31 (D8; the plan is P25–P30 in the roadmap):

- One platform Administrator, and the coaches are the tenants. Nothing about clients reaches the Administrator.
- Coaches pay for a platform plan, recorded by hand (P26). Coaches change default foods and exercises for themselves without copies (P28). Module permissions per coach are postponed (P27).

`docs/archive/` holds the legacy migration-phase docs and the first conventions (P18A). They are history; where they conflict with REQUIREMENTS.md, the roadmap or this file, the current documents win.

When a requirement is ambiguous, or a change would contradict D1–D8, stop and ask. Don't pick an interpretation silently.

## Commands

```powershell
dotnet build CoachHub.slnx                       # warnings are errors (Directory.Build.props)
dotnet test CoachHub.slnx
dotnet test tests/<Project> --filter "FullyQualifiedName~<Name>"
dotnet run --project src/CoachHub.API --launch-profile https   # https://localhost:7131, needs SQL Server on localhost; also starts the web app (SpaProxy, development only)
dotnet run --project src/CoachHub.API --launch-profile api     # the API alone, http://localhost:5197 (`npm run start:api` from the root)
dotnet ef migrations add <Name> --project src/CoachHub.Infrastructure   # requires global dotnet-ef
dotnet ef database update --project src/CoachHub.Infrastructure        # never auto-applied at startup
./scripts/Verify-Release.ps1 [-SkipRestore]       # full gate, identical to CI; Windows PowerShell 5.1 and PowerShell 7
./scripts/Build-DeployPackage.ps1                 # artifacts/deploy: the site (API + web app) and the database script
```

Angular commands, run from `client/coachhub-web`:

```powershell
npm ci
npm start                    # port 65194, proxies /api
npm test -- --watch=false    # Vitest
npm run build
npm run knip                 # dead code: unused files, exports, dependencies (P18A)
npm run check:translations   # every translation key used and present in both languages (P18A)
```

Dead code fails the gate on both sides: the .NET build treats unused usings, private members, parameters and assignments as errors (`.editorconfig`), and `Verify-Release.ps1` runs the two npm checks above.

Running locally needs these values, supplied through user secrets (`dotnet user-secrets --project src/CoachHub.API`) or environment variables, never committed:

- `ConnectionStrings__CoachHubDatabase`. The default is the local SQL Server instance, `Server=localhost;Database=CoachHub;Trusted_Connection=True`. It is used both by `appsettings.json` and by the design-time factory through `DatabaseOptions.DevelopmentConnectionString`. `dotnet ef` reads the environment variable only, not user secrets or `appsettings.json`. Do not use LocalDB;
- a JWT signing key of at least 32 characters (Development has one in `appsettings.Development.json`);
- `Authentication__BootstrapAdmin__*` for the first admin.

## Architecture

Dependency direction: `Domain ← Application ← Infrastructure`. `API` composes Application and Infrastructure only.

Modules are **folders repeated in each layer** (Clients, DietPlanning, WorkoutPlanning, Assessments, …), never new projects. When adding a module, create its folder in every layer that needs it.

- **Domain**
  - Entities derive from `Entity` (`Guid Id`).
  - Use a private constructor, a static `Create(...)` factory, and private setters.
  - Expose read-only collections over private lists.
  - Invariants throw `ArgumentException`.
  - No EF or ASP.NET references.
- **Application**
  - Concrete `*Service` classes, `I*Repository` ports, and record DTOs.
  - Throw `ValidationException` (field-keyed), `ForbiddenException`, `NotFoundException`, or `ConflictException`. `GlobalExceptionHandler` maps them to 400/403/404/409 and hides the details of unexpected exceptions.
  - Options are bound from configuration and validated at startup.
- **Infrastructure**
  - One `CoachHubDbContext`, with no `DbSet` properties: use `Set<T>()`.
  - Every entity gets an `IEntityTypeConfiguration<T>` in its module folder; these are auto-discovered.
  - Store enums as strings and money as `decimal(18,2)`.
  - Migrations live in `Persistence/Migrations`.
- **API**
  - Thin controllers with policy authorization.
  - Routes are versioned: `[Route(ApiRoutes.V1 + "/resource")]` (`src/CoachHub.API/Common/Routing/ApiRoutes.cs`). `ApiRouteVersioningTests` fails any route outside `api/v1/`. Only `/health` and `/health/ready` are unversioned.
  - Every async call accepts and forwards `CancellationToken`.
- **DI is explicit.** Register services in `src/CoachHub.Application/DependencyInjection.cs` and repositories/adapters in `src/CoachHub.Infrastructure/DependencyInjection.cs`.
- **Lists** use `PagedRequest`/`PagedResult<T>` with server-side filtering, sorting and paging. Search is explicit, not as-you-type.
- **Bilingual fields:** `NameEn` is required and `NameAr` is optional. The UI supports EN and AR (RTL).
- **External providers** sit behind Application interfaces: `IMediaStorage` (S3 / FileSystem), `INotificationSender` (Email / WhatsApp), `IPlanPdfRenderer` (QuestPDF). Keep future integrations (health APIs, payments, AI) behind ports the same way.

## Rules for new work (from D1–D8)

- **Platform boundary (D8)** — implemented in P25; see `docs/product/phases/P25_PLATFORM_BOUNDARY.md`.
  - An administrator's scope is `TenantScope.Platform`: the query filters match only rows without a coach and a client. Numbers across coaches (dashboard, coach list) use a commented, standalone `IgnoreQueryFilters()` query and return counts, never names or rows.
  - Anything about clients is `CoachOnly`. `CoachOrAdmin` is only for the areas both use (default foods, exercises, fitness tests, reference data, audit); the list is pinned in `AdministratorSurfaceTests`, which also calls every client address as an administrator and expects a refusal.
  - Never add a coach picker or a `coachId` input for the Administrator to act inside a coach's workspace. Coach web addresses are the one exception (`admin/coaches`).

- **Coach plans (D8)** — implemented in P26; see `docs/product/phases/P26_COACH_PLANS.md`.
  - What coaches pay the platform (`CoachPlans` folders: `PlatformPlan`, `CoachSubscription`, `CoachPayment`) is separate from client billing. These coach rows are `IPlatformManaged`: the Administrator writes them, the coach reads their own, clients see nothing.
  - `CoachSubscription.StatusOn` has an SQL twin, `CoachPlanQueries.WithPlanStatus`; keep them identical. The end date is the first day without the plan, then `GraceDays` (7) of full use, then read-only for the coach and their clients.
  - Read-only is enforced by the `CoachOnly`/`CoachOrAdmin` policies (`WorkspaceAccessRequirement`) and, for clients, by `SubscriptionAccessService`. A coach or client POST that changes nothing, such as marking messages read, declares `[AllowedWhenReadOnly]`.
  - Anything that adds an active client or a file asks `IWorkspaceLimits` first; files go through `MediaService`, which does.
  - Coaches and clients get their login from an invitation (`InvitationLinks`); nobody types another person's password. The exception is administrators' accounts.

- **Client rules and handover (D7, D8)** — implemented in P29; see `docs/product/phases/P29_COACH_RULES_HANDOVER.md`.
  - Never read access rules, duration presets or overdue days from `PlatformSettings` directly: `ClientRules` applies the coach's own over the default. Only differences are stored.
  - A client moves between coaches only through `HandoverService`: the client agrees first, then the new coach. Before the client agrees, the new coach learns nothing.
  - `ISystemWork.RunAsync` lifts the tenant scope for the receiving side of a handover only, and the code inside checks the coach itself. Don't use it to get around a query filter elsewhere. `RunAsCoachAsync` narrows background work to one coach (P31).

- **Automatic steps (§64)** — implemented in P31; see `docs/product/phases/P31_AUTOMATIC_STEPS.md`.
  - `Automation` is the coach's list, `AutomationRun` one client's copy of it. Changing a list never changes a run.
  - `AutomationStepWork` runs each step in its own scope as its coach, marks it done first in the same transaction, and calls the services the coach's screens use. A new kind of step does the same and never writes another module's rows itself.
  - Runs belong to the coach who started them: a handover deletes them, deactivating the client stops them, and nothing runs while the workspace is read-only.

- **Habits (§65)** — implemented in P32; see `docs/product/phases/P32_HABITS.md`.
  - Streaks and badges are calculated by `HabitProgress`, never stored. A habit's target and weekdays live in dated `HabitTerms`: read them with `TermsOn(day)`, never the latest ones for a past day.
  - Steps, water and sleep habits read the P11 entries; only the other kinds have `HabitLog` rows. Habits are not part of the adherence score.

- **One message to many clients (§66)** — implemented in P33; see `docs/product/phases/P33_GROUP_MESSAGES.md`.
  - `GroupMessage` is the coach's record; each client gets an ordinary `ChatMessage` through `ChatService`, sent by `GroupMessageSender` in the background. Never send to many clients inside a request.
  - A client never learns that others got the message. Recipient rows belong to the coach: a handover deletes them.

- **Tenancy (D1, D7)** — implemented in P1; see `docs/product/phases/P01_TENANCY.md`.
  - A coach-owned entity implements `ITenantOwned` (or `IOptionalTenantOwned`) from `Domain/Common/TenantOwnership.cs` and takes `coachId` in its `Create` factory. `TenantModel` then adds its `Coach` foreign key and global query filter automatically; never filter by coach by hand.
  - `ICurrentUser.Scope` (Application) drives the filters: system work is `Unrestricted`, an administrator sees platform rows only (`Platform`, D8), a coach sees their tenant, a client sees only their own rows, anonymous callers see nothing. `CoachHubDbContext` also rejects cross-tenant writes on save.
  - New records: use `CoachOwnership.ForNewRecord` (the signed-in coach; nobody else may) or `ForNewCatalogEntry` (a platform row for the Administrator). Records derived from another record take that record's `CoachId`, and references must stay within one coach (`CoachOwnership.EnsureSameCoach`).
  - Use `IgnoreQueryFilters()` only for deliberate cross-tenant reads (global uniqueness checks, transfer, identity lookups) and comment why. It lifts the filters of the **whole query**, so only use it in a standalone query, never on a join or subquery of a query that reads tenant data (P7 fixed a leak caused by this).
  - Catalog entries (`ICatalogEntry`, P7: foods; P9: exercises): platform rows (no coach) are visible to every signed-in user; a coach's rows to that coach and their clients. A plan may keep the previous coach's entries after a transfer (`FindReferenced*Async`).
  - A coach's version of a default food or exercise (P28; `docs/product/phases/P28_SHARED_CATALOGUE.md`): `FoodItemChange` / `ExerciseChange` hold only the changed fields, one row per coach and entry, and `FoodUnit` rows with a `CoachId` the coach's units. Every query that shows or calculates with a `FoodItem` or `Exercise` passes its rows through `CoachCatalog.AsSeenAsync`; SQL that filters or sums on them joins the change. The result is a copy: never save it. A new field on either entity goes into its change class too.
  - Commercial records keep the selling coach forever; coaching records follow the client on transfer (D7).
  - Tenant-isolation tests run on SQL Server (`CoachHubSqlApiFactory`); see `tests/CoachHub.IntegrationTests/Tenancy`.
  - Query plans (P18): the parameterised filter (`@unrestricted = 1 OR CoachId = @coach …`) makes SQL Server scan coach-wide lists. For lists that grow with the tenant (audit trail, dashboard counts, the check-in list since P23), add `SeekCoach`/`SeekOptionalCoach` (`Persistence/TenantSeek.cs`), which repeats the coach's key as a plain predicate; it only narrows. Give such a list an index on `(CoachId, <sort column>)` that includes `ClientId`, which the tenant filter reads. Queries that already name a client seek on their own.
- **Ownership (§62):** every endpoint verifies the caller may access the specific client's data, files and photos, not only that they hold a permission.
- **Structured data (D3):** use typed numeric or enum fields for prescriptions (sets, rep min/max, load, RIR, RPE, tempo, rest, duration, set grouping, block type), profile data, and all tracking time-series. Free-text notes go alongside, never instead.
- **Versioning (D4)** — implemented in P6; see `docs/product/phases/P06_PLAN_VERSIONS.md`.
  - Plan content (diet variants, meals, meal options, foods, alternatives, notes; workout days, set groups, exercises, prescribed sets, notes) belongs to a version (`DietPlanRevision` / `WorkoutPlanRevision`, base `PlanRevision`). Every content row implements `IPlanRevisionContent` and carries its `RevisionId`; new content types must too.
  - Saves are explicit: `PUT …/revisions/current` (in place) or `POST …/revisions` (new version, fresh row IDs). Never add a plain `PUT` that replaces plan content.
  - Archived versions are read-only: `CoachHubDbContext` rejects any change to them or their rows (409). Only deleting the whole plan removes them.
  - Deliveries record the version (and diet variant) sent; delivered-plan snapshots stay immutable.
- **Client access (D5):**
  - Do not add anonymous endpoints.
  - The only approved anonymous surface is authentication: login, session refresh, password reset, and the login page's branding (`/branding/public` and `/branding/assets/{id}`, which serves brand images only).
  - `/health` and `/health/ready` are platform probes, not part of the API contract; they answer a status word only.
  - The code-based public forms are retired (P5), and so are client codes and the Google Forms / Excel import (P18A). Clients submit at `/api/v1/me/forms` (ClientOnly); the client always comes from the token. The client area's home is `/api/v1/me/home`.
  - Client logins come from invitations: a 7-day set-password link through the password-reset page. Deactivating a client disables the login and ends its sessions.
- **Audit (D2)** — implemented in P3; see `docs/product/phases/P03_AUDIT.md`.
  - `CoachHubDbContext` captures every tracked change automatically (`Infrastructure/Auditing/AuditCapture.cs`): real actor role, coach, affected client, and previous/new values. Do not write audit rows by hand except for operations that bypass change tracking (`ExecuteUpdate`/`ExecuteDelete`): record those with `CoachHubDbContext.RecordAudit`.
  - Mark secrets and pure bookkeeping fields `[AuditIgnore]` (`Domain/Common`). Never let password hashes, tokens, access codes or one-time links reach the trail.
  - Coaches read their own tenant's trail; administrators read what administrators changed, except entries about a client (D8); clients never.
- **Food tracking (§7–§11)** — implemented in P8; see `docs/product/phases/P08_FOOD_TRACKING.md`.
  - The diary (`FoodLogEntry`) is written by the client only, under `/api/v1/me/nutrition`; coaches read it under `/clients/{id}/nutrition`. Entries keep their own name, unit label and nutrients (actual nutrition stays apart from the plan, §9); plan rows are referenced by ID only, without foreign keys.
  - The plan for a day is the version in force that day (`NutritionAdherence.InForce`), the variant and meal options the client chose (`NutritionDay`), and `DietPlanFigures` for planned totals. Use `DietPlanFigures` for any planned value so the editor, diary and analytics agree.
  - Variants, meals and meal options carry a `LineageId` kept across versions (P22). Stored choices and diary entries keep row IDs; match them to the day's version through the lineage (`PlannedDay.ChosenOption`, `Logged`), never by ID alone.
- **Workout tracking (§18–§23)** — implemented in P10; see `docs/product/phases/P10_WORKOUT_TRACKING.md`.
  - Workouts (`WorkoutSession` → `LoggedExercise` → `LoggedSet`) are written by the client only, under `/api/v1/me/training`; coaches read them under `/clients/{id}/training`. Plan rows are referenced by ID only, without foreign keys; the catalog exercise is a real key.
  - The schedule is a **weekly rotation**: each ISO week expects every day of the version in force once (`WorkoutSchedule`). The version in force uses the shared `PlanRevisions.InForce`.
  - Warm-up sets count for nothing; drop sets count toward volume but not set records. Use `TrainingSets`, `TrainingAnalytics` and `PersonalRecordDetector` for any training figure.
  - `PersonalRecord` rows are derived: rebuild them (`WorkoutTrackingService`) after any change to a completed workout, never patch them. e1RM goes through `IOneRepMaxFormula` with the coach's `OneRepMaxFormula`; changing it raises `OneRepMaxFormulaChanged`, which rebuilds the coach's records (P22).
- **Body and lifestyle tracking (§24–§27, §31–§33, §37)** — implemented in P11; see `docs/product/phases/P11_PROGRESS_TRACKING.md`.
  - Entries derive from `ProgressEntry` (client row, `Source` + `ExternalId` for future `IHealthDataProvider` imports) and are written by the client only, under `/api/v1/me/progress`; coaches read under `/clients/{id}/progress` and set `LifestyleTargets` (falling back to `CoachSettings` defaults).
  - Progress photos are the client's own media (P2), opened through `/media/{id}`. Delete a `ProgressPhoto` before its media.
  - Use `ProgressStatistics` for start/current/change/weekly figures and goal completion. The dashboard reuses the nutrition and training services; never recompute their figures.
  - The nutrition engine uses the latest weigh-in, else the profile's starting weight.
- **Check-ins and adherence (§28–§30, §39)** — implemented in P12; see `docs/product/phases/P12_CHECK_INS.md`.
  - Check-ins are `CheckIn`-type forms scheduled per client (`CheckInSchedule`). Clients submit through `/me/forms`; `CheckInService` places each submission on a due date. Questions with a `QuestionMetric` also write the client's typed entries via `ProgressService`, in the same transaction (`ITransactionRunner`, P22).
  - Schedules are effective-dated (P22): a change, stop or transfer closes the old terms into a `CheckInSchedulePeriod`, and the current schedule counts from `InForceFrom`. Adherence counts each day under the terms then in force; never compute due dates from the current schedule alone for past days.
  - `Client.CheckInDueOn` and `Client.CheckInAwaitingReview` feed `GetStatus` and the SQL status filter. Only the check-in workflow and transfer change them; keep both status paths identical.
  - `CheckIn.PrivateNotes` is coach-only: never map it into `/me` responses.
  - Adherence goes through `AdherenceService`/`AdherenceScore` with the coach's `AdherenceWeights`; the dashboard is `ProgressDashboardService`.
- **Mobility, strength and endurance tests (§34–§36)** — implemented in P13; see `docs/product/phases/P13_FITNESS_TESTS.md`.
  - `TestDefinition` is a catalog entry (platform starter tests seeded in `TestDefinitionSeed`, plus coach tests). The coach assigns tests (`TestAssignment`); the client records only assigned tests under `/me/fitness-tests`, the coach any of their tests under `/clients/{id}/fitness-tests`. A client changes only results it recorded.
  - `TestResult` copies the test's name, unit, direction and cut-offs when recorded; classification comes from `TestCutOffs` unless the coach overrides it. Progress uses `TestProgressCalculator`.
  - On transfer, results move and keep their test; assignments of the previous coach's custom tests end. A test that any client uses cannot be deleted (checked across tenants), only deactivated.
- **Chat, notifications and files (§41–§43)** — implemented in P14; see `docs/product/phases/P14_CHAT_NOTIFICATIONS_FILES.md`.
  - Domain events: entities `Raise` an `IDomainEvent`; `CoachHubDbContext` dispatches them after a successful `SaveChangesAsync` to `IDomainEventHandler<T>` registrations (`IDomainEventDispatcher`). Handlers are side effects: a failure is logged, never fails the save.
  - Event notifications go through `NotificationCenter`: an `InApp` `Notification` per recipient account (pushed live), plus an email copy through the outbox when the account's `NotificationPreference` wants it. `EventKey` makes an occurrence notify once. Time-based events come from `EventNotificationScanner` (hourly worker).
  - Outbox attempts and retries are planned by `Notification` (`Start`, `MarkFailed`, `NextAttemptAt`); a row left in `Processing` by a restart is retried when its lease ends. Keep any send timeout below `Notification.AttemptLease`.
  - Chat: one open `Conversation` per client; on transfer it is archived (client-only, read-only) and the new coach starts a new one. Coach endpoints never return archived conversations; administrators have no access to chats (D8).
  - Live delivery is the SignalR `RealtimeHub` at `/api/v1/realtime` (AnyRole), behind `IRealtimePublisher`. It only pushes; all writes stay on REST endpoints. Only that path accepts the access token from the query string.
  - Shared files (`ClientFile`) and chat attachments use `MediaUploadPolicy.Shared` (also video, Office documents, text; 50 MB). Other uploads keep images and PDF at 20 MB. Delete chats and shared files before a client's media.
- **Calendars and dashboards (§38, §45, §46, §48, D6)** — implemented in P15; see `docs/product/phases/P15_CALENDARS_DASHBOARDS.md`.
  - Calendar entries are derived on read (`CalendarService`): the workout rotation on the coach's `TrainingDays` (`TrainingCalendar`, pure), check-in due dates from `CheckInSchedule`, plan start and end dates, plus `CalendarEvent`s. Only coaches create events; clients never see follow-ups or events not shared with them.
  - Revenue (D6) is settled payments minus refunds recorded in the period, per currency (`RevenueQuery` rows, `RevenueCalculator`). Every dashboard and report uses it; never report subscription prices as revenue.
  - The coach dashboard's status counts reuse `ClientRepository.WithStatus`, so they match the client list filter.
- **Subscriptions and access control (§47, §57)** — implemented in P16; see `docs/product/phases/P16_SUBSCRIPTION_ACCESS.md`.
  - `Subscription.StatusOn` and `Client.GetSubscriptionStatus` (Active, Suspended, Pending, Expired, else Inactive) have an SQL twin, `ClientRepository.WithSubscriptionStatus`; keep them identical. Payment status comes from the subscription's periods and invoices (`SubscriptionPayments`): a period has one invoice that isn't voided (`Invoice.BilledPeriod`), and a period without one is not paid.
  - Every client controller declares its `[ClientFeature]`. The `ClientOnly` policy carries `SubscriptionAccessRequirement`: reads need Full or Read-only access, writes need Full, from the coach's rules (`SettingsService.ClientRulesAsync`: the coach's `CoachClientRules` over the Administrator's `PlatformSettings`, P29) (defaults in `SubscriptionAccessDefaults`). New client endpoints must declare a feature unless they must never be restricted (account, notifications, access summary).
  - Access rules restrict; they never delete or hide data permanently. `/media/{id}` applies the rule of the feature that holds a client's file (P22).
  - Suspensions may carry a `ResumesOn` date; the selling coach's `OverdueSuspensionDays` rule (the Administrator's by default, which is off) suspends subscriptions with overdue invoices. Both are applied by the hourly `SubscriptionScheduleWorker` (P22).
- **Billing concurrency** — `Invoice` carries a `rowversion` that guards its payments and refunds too, and invoice numbers are unique per coach. Anything that changes an invoice, or numbers a new one, runs inside `IBillingRepository.RetryOnConflictAsync` and loads what it changes inside the operation. Amounts have at most two decimals (`Domain/Common/Money.cs`).
- **Reports and data export (§44, §51)** — implemented in P17; see `docs/product/phases/P17_REPORTS_EXPORT.md`.
  - Reports are the progress dashboard (`ProgressDashboardService`) for a Monday–Sunday week or a calendar month (`ReportPeriods`) plus the period's check-ins, never private notes; PDF through `IReportPdfRenderer` (QuestPDF, `PdfFonts`) with the coach's brand.
  - CSV goes through `Csv` (UTF-8 BOM, RFC 4180 quoting, formula-injection guard). Exports run under the tenant filters and are recorded in the audit trail (`DataExport`). The Administrator's only export is the list of coaches (`admin/coaches/export`).
- **PDFs** carry the coach's brand (`PdfBrand`, colours through `PdfColors`) and lay Arabic pages out right to left (`PdfLayout`); write signed numbers and ranges through `PdfLayout.Figure`.
- **Concurrent saves:** a taken unique value, a stale row or a deadlock answers 409 (`DatabaseConflicts`), never 500. A foreign key that refuses a save is still a 500, so check references and deletes in the service first.
- **Calculations** belong in Application or Domain as pure, unit-tested code. That covers BMR/TDEE, macro modes, volume, e1RM and adherence. Formulas that must be swappable sit behind a strategy (for example, e1RM uses Epley by default). Coefficients come from coach or platform settings, not constants.
- **Today:** use `timeProvider.Today()` (`ReaderDay`), the day where the reader is, and `DayOf`/`StartOf` to group stored moments by day; the web app sends its UTC offset with each request (`ReaderTimeProvider`). `UtcToday()` is only for background work and for limits on what may be written. In the web app never take a day from `toISOString()`. See `docs/product/phases/BROWSER_TEST_FIXES.md`.
- **Mobile first:** client-facing Angular screens must work at phone width first.
- **Media and videos (P20)** — see `docs/product/phases/P20_COMPLETION.md`.
  - Every JPEG, PNG and WebP upload goes through `IImageProcessor` (`SkiaImageProcessor`): metadata stripped, orientation applied, longest side capped. Never store an image around `MediaService`.
  - Exercise and test videos use `CatalogVideos` and the `Video` upload policy: platform entries get platform media, a coach's entries the coach's library. Remove the old file when replacing or deleting; `MediaRepository` refuses to delete a video in use.
  - Every action that takes a file declares `[UploadLimit(...)]`, never `RequestSizeLimit`: it leaves room for the form and answers in the reader's language.
  - Uploaded media plays through `app-media-video` (fetched with the session; `/media` needs the token).
  - Check-in lists search by client name, form and dates on the server (`CheckInQuery`); the progress dashboard and reports include `Training.Tests` from `FitnessTestService.SummaryAsync`.
- **Localisation (P19)** — see `docs/product/phases/P19_LOCALISATION.md` and the terms in `docs/design/ARABIC_GLOSSARY.md`.
  - **Bilingual delivery.** Every screen, message, notification, email, PDF and CSV header ships in English and Arabic; all screens are translated (P19 client area, P21 staff). A new screen or message ships both languages in the same change.
  - **Angular.**
    - Texts are keys in `core/i18n/translations/<area>.ts` (`defineTranslations`), so a missing or misspelt key fails the build.
    - Templates use the standalone `I18N_PIPES`: `translate` (parameters and Arabic plural forms), `localDate`, `localNumber`, `localName` (`nameAr` in Arabic), `localUnitLabel` and `enumLabel`.
    - Add new enum values to `core/i18n/enum-labels.ts` and `translations/enums.ts`.
    - Never show enum names or English literals.
    - Mark names and user text `translate="no"`; the smoke test flags any other English on an Arabic page, for every role since P21.
  - **Server.**
    - `Accept-Language` (sent by `languageInterceptor`) sets the request's UI culture only.
    - Messages people read live in `Application/Common/Localization/messages.json` (code, English, Arabic). Thrown messages are matched there, so keep the English text and the catalog in step (`MessagesTests` fails on a stale entry). Add an entry for every new user-facing message; only configuration and internal errors stay English.
    - CSV column names go through `CsvHeaders.Localize`; values stay machine-readable.
    - Text the code builds itself (notifications, access refusals, calendar titles) uses `Messages.Text(code, language, …)`.
    - Pass a domain `ArgumentException` on through `DomainValidation` (`Run` or `MessageOf`), never `exception.Message`: .NET adds the parameter name to it.
    - Notifications are written in each recipient's language (`NoticeText`).
  - **Formats.** Arabic uses Western digits and the Gregorian calendar (`UiCulture.Formatting`, Angular's `ar` locale). Write Arabic counts as "label: number" unless a plural entry covers them.

## Current state vs target

The codebase implements phases 0–21 of the legacy migration, reworked by product phases P0–P18. Known gaps against REQUIREMENTS.md:

- product phases P0–P18, P10A, P18A (cleanup), P19 (localisation; the client area in Arabic) P20 (photo privacy, check-in search, uploaded videos, tests in the dashboard and reports, metric units), P21 (every staff screen, server message, PDF label and CSV header in Arabic) and P22 (tracking correctness and subscription operations) are delivered. P23's repository work is done (dependencies, runtime requirement, re-review, query plans, runbook; `docs/product/phases/P23_RELEASE_READINESS.md`). P24 (the coach trial's six features, `docs/product/phases/P24_COACH_TRIAL_FEATURES.md`), P25 (platform boundary), P26 (coach plans), P28 (default foods and exercises per coach) and P29 (coach's client rules, handover) are delivered too. P30's full test passed (`docs/product/phases/P30_FULL_TEST.md`), and P31 (automatic steps), P32 (habits, streaks and badges) and P33 (one message to many clients) are delivered. What remains is staging and the owner's production sign-off (`docs/deployment/PRODUCTION_SIGNOFF.md`).
- Scale-out (more than one API instance) is backlog: SignalR has no backplane.

Treat these as planned rework, not conventions to preserve.

## Security invariants (keep)

- `tests/CoachHub.IntegrationTests/Security/ControllerAuthorizationTests.cs` pins the anonymous API surface (every anonymous action must be rate-limited) and requires every `[Authorize]` to use an `AuthPolicies` role policy: `AdminOnly`, `CoachOnly`, `CoachOrAdmin`, `ClientOnly` or `AnyRole` (self-service).
- Platform catalogs (foods, exercises, currencies, categories, equipment, muscle groups) and `/media` writes are `AdminOnly`; coaches read them. Coaches also write their own custom foods (P7) and exercises (P9), and their own version of a default one (P28); `FoodService` and `ExerciseService` check ownership.
- Branding (P4): brands are read across tenants on purpose (public data); writes pass the save guard. Subdomains and custom domains are Administrator-only. Brand images are coach-library or platform media.
- Settings (P4): calculations read coach defaults from `SettingsService.CoachAsync`, never constants. The nutrition engine (P7) is `EnergyCalculator` with one `IMacroStrategy` per macro mode.
- Enums cross the API as names: every public enum carries `[JsonConverter(typeof(JsonStringEnumConverter<T>))]` (guarded by `EnumContractTests`). A `[Flags]` set is exposed as a list of names instead.
- Media has an owner (P2, `MediaOwner`): platform media is visible to every signed-in user, a coach's library to the coach and their clients, client media to the client and their coach. Catalog entries may reference platform images only.
- Sessions (P2): access tokens last 15 minutes; the refresh token is a rotating, hashed, HttpOnly `SameSite=Strict` cookie scoped to `/api/v1/auth`. Self-service endpoints act on the account in the token, never on an ID from the request. When an account loses access, end its sessions with `SessionService.RevokeAllAsync`.
- Append-only rows: `SubscriptionRenewal`, `Refund`, `DeliveredPlan` and `AuditEntry` cannot be modified or deleted, and archived plan versions are read-only (enforced in `CoachHubDbContext`).
- Tracked `appsettings.json` keeps an empty JWT `SigningKey`, `BootstrapAdmin.Enabled=false` and `Media.Provider=S3`. `Verify-Release.ps1` fails otherwise.
- FileSystem media is allowed in production (owner decision, 2026-12-27: MonsterASP's `private` folder), but only when `Media__Provider` names it; the tracked default stays `S3`. `MediaFolder` stops the start when the folder is inside the content root, which deployments empty, or can't be written to. Write files only through `IMediaStorage`: it writes to `.temp` first and moves the finished file, and a failed write throws `FileNotSavedException` (507 when the disk is full). Never use the system's temporary folder.
- Media is served only through authorized endpoints.
- Static files: the API serves the built web app from one folder, `webapp/` under the content root (`WebAppHosting`), and nothing else; never point it at another folder or put anything but the Angular browser build there. `scripts/Build-DeployPackage.ps1` fills it; without it (development) nothing is served. App pages have their own content security policy, API answers keep the strict one, and unknown `/api` and `/health` addresses stay 404 (`WebAppHostingTests`). No inline scripts in `index.html`: the policy blocks them.
- Link-signing keys: Data Protection keys (invitation and reset tokens) are stored in SQL through `KeyProtection` (Infrastructure/Security) under a fixed application name, optionally encrypted with a certificate. Never change the name, and never let the keys reach the audit trail.
- Start-up checks: `DeploymentSettings` stops the API outside Development and Testing when the password-reset address is missing, not HTTPS, local or the placeholder, and logs an error without SMTP.
- Hosting (P18): every API response is `Cache-Control: no-store` unless the endpoint sets its own (only public brand images). Forwarded headers are trusted only from `ReverseProxy` known proxies/networks (`Common/Hosting/ReverseProxy.cs`); per-address rate limits depend on it. Version 1 runs as one API instance (SignalR has no backplane).
- Background workers run each pass through `WorkerPass`, which holds a SQL lock on its own connection and skips the pass when another process has it, because IIS overlaps two processes when it recycles. A new worker must do the same (`WorkerPassTests`).
- Hosting (MonsterASP, 512 MB; `docs/deployment/MONSTERASP.md`): the tracked `web.config` caps the .NET heap and never holds a secret. Keep large files out of memory (`SpooledContent`), and decode images one at a time within `SkiaImageProcessor`'s limits.
- Never commit secrets or connection strings.
- Runtime (P23): ASP.NET Core 10.0.13 or later (CVE-2026-70159). `RuntimeRequirement` stops the API outside Development and Testing on an older runtime, and `Verify-Release.ps1` checks the machine. The Angular packages are pinned to one exact version; update them together, to releases at least two weeks old.

## Testing

- xUnit. Domain and Application tests are pure unit tests.
- Integration tests come in two flavours:
  - `CoachHubApiFactory`: `WebApplicationFactory` with EF InMemory and bootstrap admin `admin@coachhub.test`. Fast, but it does not prove SQL Server behaviour such as filtered indexes, raw migration SQL, cascades or global query filters.
  - `CoachHubSqlApiFactory` / `SqlServerTestDatabase` (`tests/CoachHub.IntegrationTests/Persistence`): a migrated, uniquely named SQL Server database per fixture, dropped afterwards. It uses `COACHHUB_TEST_SQL` when set (CI sets it to a service container), otherwise the local SQL Server. **Tenant-isolation, query-filter and constraint tests must use this.**
- Data steps in a migration use `migrationBuilder.DeferredSql`, not `Sql`: the deployment script compiles each step in one batch, so plain SQL that touches a new column fails (`DeploymentScriptTests`).
- `SqlServerMigrationTests` fails when the EF model has changes with no migration. Always add a migration with model changes.
- Every behavior change ships with tests. When adding entities, update `tests/CoachHub.IntegrationTests/Persistence/CoachHubDbContextTests.cs`.
- Angular: service specs next to services (`*.service.spec.ts`).

## Frontend

- NgModule-based app. Feature folders live under `src/app/features`, each with a `*.service.ts` per API area.
- Visual language comes from TailAdmin through CSS custom properties; see `docs/design/TAILADMIN_ANGULAR_ADAPTATION.md`. Per-coach branding (D1) must override these tokens at runtime, so never hard-code colors in features.
- **Theme tokens, icons and lists (UI review)** — see `docs/product/phases/UI_REVIEW.md`. Colours come from the tokens in `styles.css`, set once for light and once for dark: never add a `.dark` rule for one element. `--brand` fills, `--on-brand` is text on it, `--brand-ink` is brand-coloured text; `ThemeService` keeps both readable for any coach's colour. Icons come from `app-icon`, never emoji or letters. Staff lists with a status or actions use `.list-table` with `data-label` cells, so phones show blocks instead of a sideways scroll.
- Charts use ApexCharts (pinned exactly, P8), imported lazily inside the chart component. Series colors come from the theme tokens at render time, one y-axis per chart, and a table carries the same numbers.
- **Change detection (P10A, P18A):** the app is zoneless and every component is OnPush (Angular 22's default). Keep asynchronous state in signals: a value set in an HTTP callback, timer or subscription must be a signal, and a record changed there must be replaced (`update(x => ({ ...x, … }))`), never mutated. Plain fields are fine only for values changed by the user's own events (form models). Never declare `ChangeDetectionStrategy.Eager`; P18A moved the last such screens to signals and removed the refresh interceptor.
- **Browser smoke test (P10A, P18):** `scripts/smoke` (Playwright, outside the app build) signs in as every role at phone and desktop widths, in English and Arabic (RTL), and flags screens stuck on "Loading", horizontal scrolling, client tables that scroll sideways on a phone, accessibility gaps (unlabelled controls, unnamed buttons, images without alt, wrong `lang`/`dir`), console errors and API failures. Run it after UI changes; see its README.
- **Phone tables (P18):** tables default to 760 px and scroll inside `.table-scroll`; short tables on client screens use `.compact-table`. Checkboxes and radios keep their own size; use logical properties (`margin-inline-*`) so RTL works.
- **Shared form and dialog pieces** — see `docs/product/phases/FRONTEND_FIXES.md`.
  - Never ask people to type an ID. Use a select, or `app-search-select` for long lists, and load the whole list with `allPages`: one page holds 100 rows.
  - Every `.modal-card` has `role="dialog"`, which attaches `DialogDirective` (focus, Tab, Escape). Show a dialog's errors inside the dialog, and clear them when it opens.
  - Money inputs carry `appMoney`, which refuses more than two decimals.
  - Open a protected file with `app-media-link`, or fetch it and call `openFile` with its name; never use a plain link: `/media` needs the token. Phones often have no PDF viewer, so `openFile` saves the file there.
  - Send a `datetime-local` value through `localDateTimeToIso`. Tables of three or more short columns on client phones use `.stacked-table`.
- The access token lives in `sessionStorage`; the refresh token is an HttpOnly cookie that scripts never see. `AuthService` refreshes silently (interceptor, guards, app initializer). The API is the authorization boundary; route guards are UX only.

## Workflow

- Work on a branch per phase or feature, never directly on `master`. CI (`.github/workflows/release-readiness.yml`) runs `Verify-Release.ps1` on pull requests.
- Each delivered phase adds or updates a doc under `docs/` covering scope, decisions and verification, consistent with REQUIREMENTS.md.
- Legacy data: only foods and exercises are importable (`data/legacy-catalog`). Never copy legacy `GymDbContext` migrations or schema.
