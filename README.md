# planning-poker

Planning poker web app for Agile teams: Angular front end, .NET API, database-backed results.

**Status:** chunk 1 of 12 (repo foundation). The solution builds, lints, and tests clean, but there are
no product features yet. The design, data model, hosting estimates, and the chunk list are in
[`docs/plan.md`](docs/plan.md).

## Stack

| Piece            | Version (pinned)                                                          |
| ---------------- | ------------------------------------------------------------------------- |
| .NET SDK         | 10.0.404 (LTS), pinned in `global.json`                                   |
| Angular          | 22.3.x (`web/`), Vitest unit tests, ESLint (`angular-eslint`)             |
| Node.js          | 26.14.0 LTS (`.nvmrc`)                                                    |
| Test runner      | xUnit v3 4.0.3 on Microsoft.Testing.Platform                              |
| Database (later) | Azure SQL Database in production; SQL Server 2025 container for local dev |

## Prerequisites (Windows)

1. [.NET SDK 10.0.404](https://dotnet.microsoft.com/download/dotnet/10.0)
2. [Node.js 26.14.0 LTS](https://nodejs.org/) (includes npm)
3. Git
4. Docker Desktop (only needed from chunk 2 on, for the SQL Server container and Testcontainers)

Check with `dotnet --version` (expect `10.0.404`) and `node --version` (expect `v26.14.0`).

## Build, lint, and test

Run these from PowerShell or Command Prompt at the repository root. Every command is cross-platform;
nothing here depends on bash.

```powershell
# .NET: restore, build (warnings are errors), format/analyzer check, tests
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

## Secrets and configuration

Never commit secrets, passwords, or connection strings.

- API secrets (from chunk 2 on, such as the database connection string) go in
  [.NET user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) for the API project
  (`dotnet user-secrets --project src/PlanningPoker.Api ...`), or in environment variables.
  `appsettings*.json` may only contain non-secret defaults.
- The local SQL Server container reads its `sa` password from a gitignored `.env` file. Copy
  `.env.example` to `.env` and set `MSSQL_SA_PASSWORD`; then `docker compose up -d`. The container
  publishes port 1433 on `127.0.0.1` only. The application does not use it yet (chunk 2).

## Layout

```text
docs/plan.md                        design and chunk plan
global.json                         pins the .NET SDK
Directory.Build.props               warnings-as-errors, nullable, analyzers (all .NET projects)
Directory.Packages.props            central NuGet package versions
.editorconfig / .gitattributes      code style and line endings (LF; .sln stays CRLF)
docker-compose.yml                  local SQL Server (used from chunk 2)
src/PlanningPoker.Api               ASP.NET Core API (minimal host + /api/health for now)
src/PlanningPoker.Domain            domain model (empty until later chunks)
src/PlanningPoker.Infrastructure    EF Core data access (empty until chunk 2)
tests/PlanningPoker.Domain.Tests    xUnit v3 scaffold tests
tests/PlanningPoker.Api.Tests       xUnit v3 + WebApplicationFactory tests
web/                                Angular 22 app
```

## Continuous integration

A GitHub Actions workflow (build, format/lint, and tests for .NET and Angular) is written and
ready, but is not in the repository yet. It will be added once the GitHub token has the
`workflow` scope required to push workflow files.
