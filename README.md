# planning-poker

Planning poker web app for Agile teams: Angular front end, .NET API, database-backed results.

**Status:** chunk 2 of 12 (data model and EF Core). The solution builds, lints, and tests clean and has a
migrated database schema, but there are no product features yet. The design, data model, hosting estimates, and the chunk list are in
[`docs/plan.md`](docs/plan.md).

## Stack

| Piece            | Version (pinned)                                                         |
| ---------------- | ------------------------------------------------------------------------ |
| .NET SDK         | 10.0.404 (LTS), pinned in `global.json`                                  |
| Angular          | 22.3.x (`web/`), Vitest unit tests, ESLint (`angular-eslint`)            |
| Node.js          | 26.14.0 LTS (`.nvmrc`)                                                   |
| Test runner      | xUnit v3 4.0.3 on Microsoft.Testing.Platform                             |
| EF Core          | 10.0.15 (`Microsoft.EntityFrameworkCore.SqlServer`), `dotnet-ef` 10.0.15 |
| Database         | Azure SQL Database in production; SQL Server 2025 CU11 container locally |
| Integration test | Testcontainers.MsSql 4.17.0 (real SQL Server in Docker)                  |

## Prerequisites (Windows)

1. [.NET SDK 10.0.404](https://dotnet.microsoft.com/download/dotnet/10.0)
2. [Node.js 26.14.0 LTS](https://nodejs.org/) (includes npm)
3. Git
4. [Docker Desktop](https://www.docker.com/products/docker-desktop/), **running**. `dotnet test` starts a
   SQL Server 2025 container (Testcontainers), and the local database uses Docker Compose. The first run
   pulls the image (about 1.5 GB).

Check with `dotnet --version` (expect `10.0.404`) and `node --version` (expect `v26.14.0`).

## Build, lint, and test

Run these from PowerShell or Command Prompt at the repository root. Every command is cross-platform;
nothing here depends on bash.

```powershell
# .NET: restore, build (warnings are errors), format/analyzer check, tests (Docker must be running)
dotnet restore
dotnet build --no-restore
dotnet format PlanningPoker.sln --verify-no-changes --no-restore
dotnet test --no-build

# Angular
cd web
npm ci
npm run lint
npm run format:check
npm run test:ci
npm run build
cd ..
```

To fix formatting automatically: `dotnet format PlanningPoker.sln` and `npm run format` (in `web`).

## Run locally

Both servers listen on `localhost` only. Use two terminals.

```powershell
# Terminal 1: API on http://localhost:5080 (health check: http://localhost:5080/api/health)
dotnet run --project src/PlanningPoker.Api --launch-profile http

# Terminal 2: Angular dev server on http://localhost:4200
cd web
npm start
```

For the HTTPS profile (`https://localhost:7080`), trust the ASP.NET Core dev certificate once with
`dotnet dev-certs https --trust`, then pass `--launch-profile https`.

## Database

The schema lives in `src/PlanningPoker.Infrastructure` (EF Core migrations). Nothing in the app creates or
migrates a database on its own; you apply migrations explicitly. Run from the repository root in PowerShell:

```powershell
# 1. One-time: restore the pinned EF tool
dotnet tool restore

# 2. Start local SQL Server 2025 (loopback only). Put a strong password of your choice in .env first:
#    copy .env.example .env   (then edit .env and set MSSQL_SA_PASSWORD)
docker compose up -d --wait

# 3. One-time: give the API its connection string via user secrets (stored outside the repo).
#    Use the same password you put in .env.
dotnet user-secrets set "ConnectionStrings:PlanningPoker" "Server=127.0.0.1,1433;Database=PlanningPoker;User ID=sa;Password=<your MSSQL_SA_PASSWORD>;TrustServerCertificate=True;Encrypt=True" --project src/PlanningPoker.Api

# 4. Create or update the database
dotnet ef database update --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api
```

Changing the model? Add a migration (and commit it), then update the database as above:

```powershell
dotnet ef migrations add <Name> --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api --output-dir Persistence/Migrations
dotnet ef migrations has-pending-model-changes --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api
```

Stop the database with `docker compose down` (add `-v` to also delete its data). In production the API reads
`ConnectionStrings__PlanningPoker` from the environment (or Key Vault) and targets Azure SQL Database.

## Secrets and configuration

Never commit secrets, passwords, or connection strings.

- API secrets (such as the database connection string) go in
  [.NET user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) for the API project
  (`dotnet user-secrets --project src/PlanningPoker.Api ...`), or in environment variables.
  `appsettings*.json` may only contain non-secret defaults.
- The local SQL Server container reads its `sa` password from a gitignored `.env` file. Copy
  `.env.example` to `.env` and set `MSSQL_SA_PASSWORD`; then `docker compose up -d --wait`. The container
  publishes port 1433 on `127.0.0.1` only. The Testcontainers tests do not use `.env` or this container;
  they start their own container with a random password.

## Layout

```text
docs/plan.md                        design and chunk plan
global.json                         pins the .NET SDK
Directory.Build.props               warnings-as-errors, nullable, analyzers (all .NET projects)
Directory.Packages.props            central NuGet package versions
.editorconfig / .gitattributes      code style and line endings (LF; .sln stays CRLF)
docker-compose.yml                  local SQL Server 2025 (loopback only)
src/PlanningPoker.Api               ASP.NET Core API (minimal host + /api/health for now)
src/PlanningPoker.Domain            entities and enums (Room, Participant, Story, Vote)
src/PlanningPoker.Infrastructure    EF Core DbContext, configurations, migrations
tests/PlanningPoker.Domain.Tests    xUnit v3 unit tests
tests/PlanningPoker.Api.Tests       xUnit v3: WebApplicationFactory and Testcontainers SQL Server tests
.config/dotnet-tools.json           pins the dotnet-ef tool
web/                                Angular 22 app
```

## Continuous integration

A GitHub Actions workflow (build, format/lint, and tests for .NET and Angular) is written and
ready, but is not in the repository yet. It will be added once the GitHub token has the
`workflow` scope required to push workflow files.
