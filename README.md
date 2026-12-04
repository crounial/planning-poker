# planning-poker

Planning poker web app for Agile teams: Angular front end, .NET API, database-backed results.

**Status:** chunk 2 of 12 (data model and EF Core). The solution builds, lints, and tests clean and has a
migrated database schema, but there are no product features yet. The design, data model, hosting estimates, and the chunk list are in
[`docs/plan.md`](docs/plan.md).

## Stack

| Piece            | Version (pinned)                                                              |
| ---------------- | ----------------------------------------------------------------------------- |
| .NET SDK         | 10.0.404 (LTS), pinned in `global.json`                                       |
| Angular          | 22.3.x (`web/`), Vitest unit tests, ESLint (`angular-eslint`)                 |
| Node.js          | 26.14.0 LTS (`.nvmrc`)                                                        |
| Test runner      | xUnit v3 4.0.3 on Microsoft.Testing.Platform                                  |
| EF Core          | 10.0.15 (`Microsoft.EntityFrameworkCore.SqlServer`), `dotnet-ef` 10.0.15      |
| Database         | Azure SQL Database in production; SQL Server 2025 CU11 container locally      |
| Integration test | Testcontainers.MsSql 4.17.0 (real SQL Server in a Podman or Docker container) |

## Prerequisites (Windows)

1. [.NET SDK 10.0.404](https://dotnet.microsoft.com/download/dotnet/10.0)
2. [Node.js 26.14.0 LTS](https://nodejs.org/) (includes npm)
3. Git
4. [Podman](https://podman.io/) (Podman Desktop, or the Podman CLI) with a **running** Podman machine, plus a
   Compose provider. `dotnet test` starts a SQL Server 2025 container (Testcontainers), and the local database
   uses `podman compose`. The first run pulls the image (about 1.5 GB). Setup is in
   [Containers with Podman](#containers-with-podman). Docker also works with the same files.

Check with `dotnet --version` (expect `10.0.404`) and `node --version` (expect `v26.14.0`).

## Build, lint, and test

Run these from PowerShell or Command Prompt at the repository root. Every command is cross-platform;
nothing here depends on bash.

```powershell
# .NET: restore, build (warnings are errors), format/analyzer check, tests (the Podman machine must be running)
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

## Containers with Podman

The project uses [Podman](https://podman.io/), not Docker. Containers are used in two places: the local
database (`compose.yaml`) and the integration tests (Testcontainers starts its own SQL Server 2025
container per test run). Everything uses the fully qualified image
`mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04`, so Podman never has to guess a registry.

### One-time setup on Windows

Podman on Windows runs containers in a small Linux VM (a "Podman machine"). Windows 11 with WSL 2
(v2.5.1 or later) or Hyper-V is required; see the
[official Podman for Windows guide](https://github.com/containers/podman/blob/main/docs/tutorials/podman-for-windows.md).

```powershell
# 1. Install Podman Desktop (https://podman-desktop.io/) or the Podman CLI installer, then:
podman machine init
podman machine start
podman info                      # must print server details, not a connection error

# 2. Install a Compose provider (needed by "podman compose"). Either let Podman Desktop install it
#    (Settings > Resources > Compose), or: pip install podman-compose
podman compose version
```

`podman machine start` prints `API forwarding listening on: npipe:////./pipe/docker_engine`. Docker API
clients, including Testcontainers, use that named pipe by default, so **you normally do not need to set
`DOCKER_HOST`**. If another program already owns that pipe (for example Docker Desktop), Podman listens on a
different pipe instead; point Testcontainers at it for the current terminal:

```powershell
$Env:DOCKER_HOST = 'npipe:////./pipe/podman-machine-default'
```

The machine publishes container ports on `127.0.0.1`, which is where `compose.yaml` binds SQL Server.
Rootless (the default) is enough; `podman machine set --rootful` is only needed for ports below 1024.

### Running the tests with Podman

```powershell
podman machine start             # if it is not already running
dotnet test --no-build
```

Testcontainers reads `DOCKER_HOST` (or the default pipe above) and starts SQL Server through the Podman API.
It also starts a small cleanup helper container ("Ryuk") that removes leftovers if a test run is killed.
Testcontainers documents Podman as a best-effort runtime, and Ryuk is the usual friction point, especially
for rootless Podman. If the test run fails or hangs while starting that helper, turn it off; the tests still
remove their own container when they finish normally:

```powershell
$Env:TESTCONTAINERS_RYUK_DISABLED = 'true'
dotnet test --no-build
```

See the Testcontainers for .NET
[custom configuration](https://dotnet.testcontainers.org/custom_configuration/) page for all settings.

On Linux, start the API socket first and point `DOCKER_HOST` at it:

```bash
podman system service --time=0 unix://$XDG_RUNTIME_DIR/podman/podman.sock &
export DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock
```

## Database

The schema lives in `src/PlanningPoker.Infrastructure` (EF Core migrations). Nothing in the app creates or
migrates a database on its own; you apply migrations explicitly. Run from the repository root in PowerShell:

```powershell
# 1. One-time: restore the pinned EF tool
dotnet tool restore

# 2. Start local SQL Server 2025 (loopback only). Put a strong password of your choice in .env first:
#    copy .env.example .env   (then edit .env and set MSSQL_SA_PASSWORD)
podman compose up -d
#    Wait until `podman ps` shows the container as (healthy); that takes about 30 seconds.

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

Stop the database with `podman compose down` (add `-v` to also delete its data). In production the API reads
`ConnectionStrings__PlanningPoker` from the environment (or Key Vault) and targets Azure SQL Database.

## Secrets and configuration

Never commit secrets, passwords, or connection strings.

- API secrets (such as the database connection string) go in
  [.NET user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) for the API project
  (`dotnet user-secrets --project src/PlanningPoker.Api ...`), or in environment variables.
  `appsettings*.json` may only contain non-secret defaults.
- The local SQL Server container reads its `sa` password from a gitignored `.env` file. Copy
  `.env.example` to `.env` and set `MSSQL_SA_PASSWORD`; then `podman compose up -d`. The container
  publishes port 1433 on `127.0.0.1` only. The Testcontainers tests do not use `.env` or this container;
  they start their own container with a random password.

## Layout

```text
docs/plan.md                        design and chunk plan
global.json                         pins the .NET SDK
Directory.Build.props               warnings-as-errors, nullable, analyzers (all .NET projects)
Directory.Packages.props            central NuGet package versions
.editorconfig / .gitattributes      code style and line endings (LF; .sln stays CRLF)
compose.yaml                         local SQL Server 2025 (loopback only; Podman or Docker)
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
