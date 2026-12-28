# CoachHub

CoachHub is a multi-coach online coaching platform, the .NET 10 and Angular successor to the legacy GYM-System. Each coach is a tenant with their own clients and branding. Coaches build versioned diet and workout plans. Clients sign in to a mobile-first area to log food, workouts and progress, send check-ins and chat with their coach.

- **Product requirements (source of truth):** [docs/product/REQUIREMENTS.md](docs/product/REQUIREMENTS.md)
- **Phase plan:** [docs/product/ROADMAP.md](docs/product/ROADMAP.md); phase records in [docs/product/phases/](docs/product/phases/)
- **Engineering conventions and commands:** [CLAUDE.md](CLAUDE.md)
- **Deployment:** [docs/deployment/PRODUCTION_DEPLOYMENT.md](docs/deployment/PRODUCTION_DEPLOYMENT.md)

## Structure

The backend is a layer-first modular monolith. Business modules are folders repeated in each project, not separate projects.

    CoachHub.Domain
            ^
            |
    CoachHub.Application
            ^
            |
    CoachHub.Infrastructure

    CoachHub.API -> Application + Infrastructure (composition only)

The Angular app in `client/coachhub-web` serves both the coach and administrator screens and the client area (`/app`).

## Run

Needs the .NET 10 SDK, Node.js and a local SQL Server. CLAUDE.md lists the settings.

Once, and again after pulling changes:

```powershell
npm ci --prefix client/coachhub-web
dotnet build CoachHub.slnx
dotnet ef database update --project src/CoachHub.Infrastructure   # creates the database, or adds new migrations
```

Then open `CoachHub.slnx` in Visual Studio and run `CoachHub.API`, or start it here. It starts the web app too:

```powershell
dotnet run --project src/CoachHub.API --launch-profile https
```

Open https://localhost:7131; it moves on to the web app at https://localhost:65194 when that is ready. Visual Studio opens it by itself. To start them apart, run `npm run start:api` and `npm start` from the root, in two windows.

A new database has no accounts. Create the first administrator with your own email and a password of at least 12 characters (upper and lower case, a digit and a symbol), then start the API:

```powershell
dotnet user-secrets --project src/CoachHub.API set "Authentication:BootstrapAdmin:Enabled" "true"
dotnet user-secrets --project src/CoachHub.API set "Authentication:BootstrapAdmin:Email" "<your email>"
dotnet user-secrets --project src/CoachHub.API set "Authentication:BootstrapAdmin:Password" "<password>"
```

They stay on your computer. Never put passwords in `appsettings.json`: Git tracks it.

"Cannot open database "CoachHub"" means the database step above has not been run.

Before a pull request, run the full gate, the same one CI runs: `./scripts/Verify-Release.ps1`.
