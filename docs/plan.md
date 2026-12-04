# Planning Poker — Design and Implementation Plan

**Repo:** [crounial/planning-poker](https://github.com/crounial/planning-poker) (public, default branch `main`)  
**Audience:** crowndog (Windows, America/Chicago)  
**Status:** Originally the planning document, kept as the design history. The app is built: chunks 1 to 12 of section 13, then the GitHub sign-in and GitHub-issue stories (G1 to G7, see `docs/github-plan.md`). The text below is the original plan except where a note says it was replaced.  
**Versions and prices checked:** 3 December 2026, America/Chicago.  
**Decided by crowndog:** .NET 10 LTS, Azure SQL Database (not the previously proposed alternative), and indefinite storage of results (no automatic purge).

This document is the design and a chunked implementation plan for a planning poker web app for Agile teams. The stack is the current stable Angular front end, current .NET 10 LTS ASP.NET Core back end, and Azure SQL Database for sessions and estimate results.

---

## 1. Repository state

Inspected on 3 December 2026 with `gh` (authenticated as crounial). At the time the repository was private and the Cursor GitHub connector could not see it, so the tree, README, and issues were read with `gh` and a local clone.

`main` started as a single commit with only a short `README.md` (no application code, workflow, issues, or pull requests). This plan file is the only other document in the repo.

Working rules for later implementation (already agreed):

- Commits authored as `crounial <14062277+crounial@users.noreply.github.com>`.
- Fast-forward pushes only. No force-push, pull requests, or tags without approval.
- Zero build warnings, lint clean, tests for each chunk.
- Work chunk by chunk, with a progress report after each pushed chunk.
- Never commit secrets or connection strings.
- Never run a tunnel or public host from the agent box.

---

## 2. Verified current stable versions

Figures below were re-checked on 3 December 2026 from official registries and release metadata. Pins follow crowndog’s choice of .NET 10 LTS and the matching EF Core 10 line.

| Piece | Latest matching stable | Support | Source |
| --- | --- | --- | --- |
| Angular (`@angular/core`) | **22.3.2** (published 1 December 2026, 22:08 UTC) | Active until about June 2027, LTS until about June 2028 | [npm `@angular/core@22.3.2`](https://registry.npmjs.org/@angular/core/latest), [angular.dev releases](https://angular.dev/reference/releases) |
| Angular CLI | **22.3.0** (latest `latest` tag; CLI patch can lag core by a patch) | Same major as core | [npm `@angular/cli`](https://registry.npmjs.org/@angular/cli/latest) |
| Node.js (required by Angular 22) | Engines: Node 22.22.3+, 24.15.0+, or 26+ | Use current Active LTS | `@angular/core@22.3.2` `engines.node` on npm |
| Node.js LTS to install | **26.14.0** (codename Lithium, released 30 November 2026); 22.22.3+ and 24.15.0+ also supported and tested with 22.23.2 (December 2026) | Active LTS; `engines` is `^22.22.3 \|\| ^24.15.0 \|\| >=26.0.0` | [nodejs.org dist index](https://nodejs.org/dist/index.json), [Node.js releases](https://nodejs.org/en/about/previous-releases) |
| .NET / ASP.NET Core (chosen LTS) | **10.0.15** runtime, **SDK 10.0.404**, released 10 November 2026 | **LTS**, support phase `active`, EOL **14 November 2028** | [releases-index.json](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json), [10.0/releases.json](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json), [10.0.15 notes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.15/10.0.15.md) |
| EF Core + SQL Server provider | **10.0.15** (`Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.SqlServer`) | Matches .NET 10.0.15 | [NuGet EF Core 10.0.15](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore/10.0.15), [SqlServer 10.0.15](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/10.0.15) |
| SQL Server container (local Docker) | **2025 CU11** on Ubuntu 24.04: `mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04`. The `2025-latest` and `latest` tags pointed at the same digest as of 12 November 2026. | Current official image family (SQL Server 2025 / 17.x) | [MCR tags](https://mcr.microsoft.com/product/mssql/server/tags), [tag list API](https://mcr.microsoft.com/v2/mssql/server/tags/list), [Deploy SQL Server Linux containers](https://learn.microsoft.com/en-us/sql/linux/containers/deploy?view=sql-server-ver17) |
| ASP.NET SignalR client / test host | **10.0.15** (`Microsoft.AspNetCore.SignalR.Client`, `Microsoft.AspNetCore.Mvc.Testing`) | Matches ASP.NET Core 10 | [NuGet SignalR.Client 10.0.15](https://www.nuget.org/packages/Microsoft.AspNetCore.SignalR.Client/10.0.15), [Mvc.Testing 10.0.15](https://www.nuget.org/packages/Microsoft.AspNetCore.Mvc.Testing/10.0.15) |
| xUnit v3 | **4.0.3** (`xunit.v3`), runner **4.0.1**, `Microsoft.NET.Test.Sdk` **18.12.0** | Current xUnit line for new .NET work | [NuGet xunit.v3](https://www.nuget.org/packages/xunit.v3/4.0.3) |
| Testcontainers .NET (MsSql) | **4.17.0** (`Testcontainers`, `Testcontainers.MsSql`) | For API integration tests against SQL Server | [NuGet Testcontainers.MsSql](https://www.nuget.org/packages/Testcontainers.MsSql/4.17.0) |
| Playwright (e2e) | **1.65.2** (npm `playwright` and NuGet `Microsoft.Playwright`) | Browser e2e | [npm playwright](https://www.npmjs.com/package/playwright), [NuGet Microsoft.Playwright](https://www.nuget.org/packages/Microsoft.Playwright/1.65.2) |

**Recommended pins for this project:** Angular 22.3.2, Angular CLI 22.3.0 (then align packages to 22.3.2), Node.js 26.14.0, .NET SDK **10.0.404** / ASP.NET Core **10.0.15** (LTS), EF Core **10.0.15** with `Microsoft.EntityFrameworkCore.SqlServer` **10.0.15**, and SQL Server **2025 CU11** in local Docker (`2025-CU11-ubuntu-24.04`, or `2025-latest` for day-to-day dev).

---

## 3. Product and MVP features

A facilitator creates a room, teammates join from a browser, the team estimates stories with hidden cards, then reveals and talks through the spread. Results are stored so the team can look back and export.

### In v1

| Feature | v1 behavior |
| --- | --- |
| Rooms | Create a room with a short join code and a display name. Optional room passphrase. Link like `/r/{code}`. |
| Join without an account | Anyone with the code (and passphrase, if set) joins by choosing a display name. No signup required. |
| Roles | **Facilitator** (creator): manage stories, deck, timer, reveal, re-vote, and close the room. **Voter:** submit a card. **Observer:** see the board, cannot vote. Facilitator may also vote. |
| Card decks | Built-in **Fibonacci** (`0, 1, 2, 3, 5, 8, 13, 21, ?, ☕`) and **T-shirt** (`XS, S, M, L, XL, ?, ☕`). **Custom** deck: facilitator-defined labels, optional numeric values for averages. |
| Hidden votes and reveal | Votes stay hidden (presence only: “has voted”) until the facilitator reveals. |
| Re-vote | Facilitator clears the current round and voting starts again on the same story. Previous rounds are kept in history. |
| Story list | Facilitator adds, edits, reorders, and selects the current story. Manual entry in v1. |
| Consensus and stats | After reveal: distribution, count, and — for numeric decks — average and median. Consensus when all numeric votes are equal (call out “near consensus” when they differ by one deck step). |
| Timer | Facilitator starts, pauses, or resets a countdown. Time is broadcast over SignalR. Expiry notifies the room; it does not auto-reveal (configurable later). |
| History | Rooms stay reachable by code. Story-by-story results, including re-vote rounds, are stored **indefinitely**. There is no automatic retention or purge job; the team can delete data manually in the database when they choose. |
| Export | Facilitator downloads the session as CSV and JSON (story, final estimate, vote breakdown, timestamps). |

### Later (not v1, unless crowndog says otherwise)

- ~~Sign-in (Microsoft Entra ID / Microsoft accounts, or another provider)~~ **Done differently:** sign-in with GitHub for members of one organization, chunks G1 to G7 (`docs/github-plan.md`). A “my rooms” list is still not built.
- Import from Jira or Azure DevOps. v1 is manual stories only; a CSV import can be a small follow-up if needed before a full tracker integration.
- Multi-instance scale-out with Azure SignalR Service, room templates, Slack/Teams bots, official mobile apps.

---

## 4. Real-time approach

**Recommendation: ASP.NET Core SignalR**, hosted in the same API as the REST endpoints.

Planning poker is a small, chatty, connection-oriented app: join/leave, “has voted,” reveal, timer ticks, and story changes should appear in every open browser without polling. SignalR is the first-party stack on ASP.NET Core, has a first-party TypeScript client, falls back from WebSockets when needed, and is straightforward to test with `Microsoft.AspNetCore.SignalR.Client`.

There is no strong reason to introduce Socket.IO, raw WebSockets, or a separate message bus for v1.

v1 runs a **single app instance** with the in-process SignalR server and does not need Azure SignalR Service. If the app later scales to more than one instance, add a backplane (Azure SignalR Service or Redis) — the Angular client code stays the same. The Azure SignalR **Free** unit exists at $0/day in East US; the Standard unit is **$1.61/day** (~$48/month) plus $1 per million messages, from the [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices) (East US, 3 December 2026). That Standard cost is not justified for v1.

REST still owns commands that change durable state (create room, add story, submit vote, reveal). The hub broadcasts the new room snapshot (or a small event + clients refetch) after a successful command. The server is the source of truth so a refresh or late joiner sees the same board.

---

## 5. Architecture and folder layout

One git repo, one .NET solution, one Angular app. The API serves the built Angular files in production so there is a single origin (no CORS in prod, simpler SignalR). In development, the Angular dev server proxies `/api` and `/hubs` to Kestrel.

Keep the first cut thin: domain entities, one infrastructure project for EF Core, one API project, tests. Do not add a full Clean Architecture / CQRS tree until the product needs it.

```text
planning-poker/
  docs/plan.md
  Directory.Build.props          # TreatWarningsAsErrors, nullable, analysis
  .editorconfig
  global.json                    # pin SDK 10.0.404
  PlanningPoker.sln
  docker-compose.yml             # SQL Server 2025 for local dev
  src/
    PlanningPoker.Api/           # ASP.NET Core 10: REST, SignalR, hosts the SPA
    PlanningPoker.Domain/        # entities, enums, vote math (no I/O)
    PlanningPoker.Infrastructure/# DbContext, migrations, repositories
  tests/
    PlanningPoker.Domain.Tests/
    PlanningPoker.Api.Tests/     # WebApplicationFactory + Testcontainers.MsSql
  web/                           # Angular 22 app (CLI project)
  e2e/                           # Playwright
  .github/workflows/ci.yml
```

Connection strings and the SQL Server `sa` password live in .NET user secrets (dev), environment variables or a Key Vault reference (prod), and a gitignored `.env` for Compose. `appsettings.json` may contain only non-secret defaults. Use `MSSQL_SA_PASSWORD` (not the deprecated `SA_PASSWORD`) in Compose.

Suggested HTTP and hub surface (names can move slightly during implementation):

- `POST /api/rooms` — create room (needs a GitHub sign-in), returns the code
- `POST /api/rooms/{code}/join` — join as voter or observer
- `GET /api/rooms/{code}` — current snapshot (authorized participant)
- `POST /api/rooms/{code}/stories`, vote, reveal, revote, timer, export
- Hub `/hubs/room` — group per room, presence and live updates

---

## 6. Data model

Logical model (Azure SQL Database / SQL Server, `uniqueidentifier` primary keys, UTC timestamps):

```text
Room
  Id, Code (unique, short), Name, PassphraseHash (nullable),
  DeckKind (Fibonacci | TShirt | Custom), CustomDeckJson (nullable),
  FacilitatorParticipantId (nullable until first join completes),
  TimerSecondsDefault, Status (Open | Closed),
  CreatedAt, ClosedAt

Participant
  Id, RoomId, DisplayName, Role (Facilitator | Voter | Observer),
  IsConnected, LastSeenAt, JoinedAt, LeftAt
  (auth later: UserId nullable)

Story
  Id, RoomId, Title, Description, ExternalKey, ExternalUrl,
  SortOrder, Status (Pending | Voting | Revealed | Skipped),
  FinalEstimate, CurrentRound, CreatedAt, EstimatedAt

Vote
  Id, StoryId, ParticipantId, Round, CardLabel, NumericValue (nullable),
  SubmittedAt

  unique (StoryId, ParticipantId, Round)
```

`CustomDeckJson` can be `nvarchar` and mapped with EF Core’s SQL Server JSON support. Facilitator authority in v1 is a high-entropy **facilitator token** issued at room creation, stored in an HTTP-only secure cookie (and shown once so it can be saved). Participants get a participant token in the same way. Tokens are hashed at rest. This is not a user account.

Vote values stay on the server when hidden; clients only receive “voted / not voted” until reveal.

Rooms may be closed by the facilitator (`ClosedAt`), but they are not expired or deleted automatically. There is no `RetainedUntil` column and no purge job; historical rows remain until someone removes them manually.

---

## 7. Database and EF Core comparison

Crowndog decided on **Azure SQL Database** in production, with the **EF Core SQL Server** provider. The table below is the comparison of alternatives that led here; only the SQL Server column is the plan to implement.

| | **SQL Server / Azure SQL** + `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15 | PostgreSQL + Npgsql EF Core (alternative considered) | SQLite + `Microsoft.EntityFrameworkCore.Sqlite` (alternative considered) |
| --- | --- | --- | --- |
| Local dev | Official `mcr.microsoft.com/mssql/server` container via Docker Desktop, or SQL Server Express LocalDB on Windows | Official engine container via Docker Desktop | File on disk, zero services |
| Production | **Azure SQL Database** (chosen) | Azure Database for PostgreSQL Flexible Server | Not recommended as the production store (concurrency, types, backup story) |
| Tests | **Testcontainers.MsSql** — same engine family as prod | Testcontainers for that engine | Very fast, but type and concurrency differences leak into tests |
| Fit | Matches a Microsoft-centric stack, first-party EF provider, LocalDB option on Windows | Excellent Docker story and usually inexpensive at small size | Excellent for throwaway spikes, weak as the only database |

**Plan:** Azure SQL Database for production, EF Core 10.0.15 migrations, and SQL Server for every environment that runs the app or its tests.

- **Local Windows:** prefer Docker Compose with `mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04` (Developer/Evaluation edition via `MSSQL_PID`, EULA accepted through an environment variable, password only in user secrets / gitignored `.env`). SQL Server Express LocalDB is an acceptable Windows-only convenience if Docker is not running; tests and CI still use Testcontainers so they do not depend on LocalDB.
- **Tests and CI:** `Testcontainers.MsSql` 4.17.0. Accept the container EULA in test setup as the Testcontainers MsSql API requires. Do not use a SQLite “dev mode” that production never runs.
- **Production:** Azure SQL Database. Starting SKU recommendation is in section 9.

Secrets: `dotnet user-secrets` on the API project for Windows dev; environment variables (or Key Vault) in Azure. Never commit a connection string or `sa` password.

---

## 8. Auth options

> **Update (G2/G3):** the anonymous display-name and facilitator-token design below was replaced by GitHub sign-in; see decision 4 in section 11 and `docs/github-plan.md`. The text is kept as the history of the original plan.

| Option | What it gives | Cost / complexity | When |
| --- | --- | --- | --- |
| **None (anonymous display-name rooms)** | Fast join, no account, facilitator token cookie | Low. Room history is tied to the code and token, not a person. | **v1 default** |
| Entra ID / Microsoft accounts | “My rooms,” recovery after a new browser, optional org restriction | App registration, redirect URLs, token validation. Free for personal Microsoft accounts and many Entra tenants at this scale; check current Entra pricing if a paid SKU is required. | v2, or v1 if crowndog wants signed-in facilitators from day one |
| Other (Google, GitHub, magic link) | Similar to Entra, different identity | Extra provider surface, still no product value until “my rooms” exists | Only if the audience is clearly not Microsoft-centric |

**Recommendation:** v1 is anonymous rooms with a display name, optional passphrase, and a facilitator token. Design the `Participant` row with a nullable `UserId` so Entra (or another provider) can be added later without a rewrite. Flag this as a decision below.

---

## 9. Hosting and monthly cost estimates

All dollar figures are **estimates**, pay-as-you-go list prices in **USD**, **East US**, excluding tax, reservations, and discounts, checked 3 December 2026. Compute months for hourly meters are **hourly rate × 730**; daily DTU meters are shown as **rate × 30**. Region, currency, and Microsoft’s list prices change; confirm in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) and the official pages linked below before buying anything. A Central US region would be closer to America/Chicago and may differ slightly in price.

Sources: [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices) (queried 3 December 2026), plus the official pricing and free-tier pages.

| Service (East US) | Official meter (Retail API) | Estimate |
| --- | --- | --- |
| **Azure App Service Linux Basic B1** (1 vCPU, 1.75 GB, always on) | product `Azure App Service Basic Plan - Linux`, sku `B1`, **$0.017/hour** | **~$12.41/month** per instance |
| App Service Windows B1 (same size; avoid unless needed) | `Azure App Service Basic Plan`, sku `B1`, $0.075/hour | ~$54.75/month |
| **Azure SQL Database Basic** (DTU, recommended paid starter) | `SQL Database Single Basic`, sku `B`, meter `B DTU`, **$0.161/day** | **~$4.83/month** (× 30 days) or **~$4.90** (365/12) |
| Azure SQL Database **S0** (DTU, more headroom) | `SQL Database Single Standard`, sku `S0`, **$0.4839/day** | **~$14.52/month** (× 30 days) |
| Azure SQL Database **General Purpose serverless**, Standard-series (Gen5) | product `SQL Database General Purpose - Serverless - Compute Gen5`, sku `1 vCore`, **$0.521758 per vCore-hour** (billed per second) | About **$190/month** if a 0.5 vCore minimum ran 730 hours without pausing; far less if the database auto-pauses. Storage is extra. See [serverless billing](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-billing?view=azuresql). |
| **Azure SQL Database free offer** (still current) | Official docs, not a paid meter: 100,000 vCore seconds, 32 GB data, and 32 GB backup per database per month, up to 10 General Purpose serverless databases per subscription, for the lifetime of the subscription | **$0** within the monthly allowance. No SLA. Auto-pauses after 15 minutes of inactivity. Overages depend on the “pause until next month” vs “continue with charges” setting. | 
| Azure SignalR Service Standard | **$1.61/day** per unit + $1/million messages | **~$48/month** — skip for v1 |
| Azure SignalR Service Free unit | $0/day | Fine later if a backplane is needed at very small scale |
| App Service **Free F1** | $0, 60 CPU minutes/day, no SLA | Dev experiments only, not production and a poor SignalR host |

The Azure SQL Database free offer is documented as still available as of the Learn pages last updated in 2026:

- [Deploy Azure SQL Database for free](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer?view=azuresql) / [free tier](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier?view=azuresql)
- [Free offer FAQ](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer-faq?view=azuresql)

It is the same General Purpose serverless infrastructure, but Microsoft recommends it primarily for development and proof-of-concept: there is no SLA, you cannot convert an existing paid database into the free offer, and a 15-minute idle auto-pause (plus a monthly vCore-second cap) can interrupt a live planning-poker room if the app or a tool keeps a connection open, or if the allowance is exhausted. An always-on App Service with a connection pool can prevent auto-pause and burn the free compute quickly (100,000 vCore seconds is only about 27.8 vCore-hours). Use the free offer for early cloud experiments if crowndog wants a $0 database; do not treat it as the production SLA host.

Official pricing pages:

- [App Service on Linux](https://azure.microsoft.com/en-us/pricing/details/app-service/linux/)
- [Azure SQL Database](https://azure.microsoft.com/en-us/pricing/details/azure-sql-database/)
- [Azure Container Apps](https://azure.microsoft.com/en-us/pricing/details/container-apps/) (alternative compute, not the default)
- [Azure SignalR Service](https://azure.microsoft.com/en-us/pricing/details/signalr-service/)

**Recommended v1 host:** one **Linux App Service B1** (always-on, simple WebSockets, predictable bill) serving the API + Angular, plus **Azure SQL Database Basic**. **Estimate: about $17/month** in East US ($12.41 compute + $4.83 database), plus any backup or egress beyond the usual included allowance. That is enough for personal use and small Agile teams.

Because results are stored indefinitely with no purge job, the database will grow with every session. Planning-poker rows are small (rooms, stories, and votes), so typical team use should stay comfortably inside a Basic database for a long time. If size or backup storage later approaches the SKU’s limit, step up (for example to S0) or delete old rooms manually — there is no scheduled cleanup in the app.

If Basic feels tight, step up to **S0** (~$12.41 + $14.52 ≈ **$27/month**). General Purpose serverless is a poor default for this always-on SignalR app: if it does not pause, a 0.5 vCore minimum is around **$190/month** in compute alone at the East US list rate above — much more than Basic or S0. Other clouds can be cheaper; they are not the default here because the stack is .NET and Azure SQL.

**Addendum for the GitHub sign-in (G7).** It adds no compute. The production GitHub App is free, and one **Azure Key Vault** (Standard) holds its two secrets (the client secret and the private key); Key Vault bills secret reads per 10,000 operations, which is pennies a month at this scale (check the current Azure price before relying on that). The app reads the secrets through App Service Key Vault references, so the web app's managed identity needs the *Key Vault Secrets User* role. GitHub's API calls (membership re-check every 15 minutes, issue fetches) cost nothing but share the organization's hourly GitHub budget, protected by per-person limits. Steps: README, "GitHub sign-in in Azure".

**Addendum: Bicep and Azure Pipelines (4 December 2026).** The hosting decisions above are now code: `infra/main.bicep` creates the B1 Linux App Service plan and web app (.NET 10, one instance, WebSockets and Always On, system-assigned identity), the Azure SQL logical server with Microsoft Entra-only authentication, the Basic database, a Key Vault in RBAC mode with *Key Vault Secrets User* for the web app, the app settings (Key Vault references for the two GitHub secrets, which Bicep never creates) and an optional Log Analytics workspace; `azure-pipelines.yml` builds, tests, applies an EF Core migrations bundle and deploys on a Microsoft-hosted Ubuntu agent through a workload identity federation service connection. Monthly list cost is about $17 (East US) to $18 (Central US), from the Azure Retail Prices API on 4 December 2026. Steps: README, "Deploy with Bicep and Azure Pipelines".

GitHub Actions minutes for this private repo are likely to stay inside the included GitHub plan; confirm against [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions) if usage grows.

---

## 10. Testing, linting, and CI

### Tests

- **Domain (xUnit v3):** deck rules, reveal math (average, median, consensus), round/re-vote invariants, join-code generation.
- **API (xUnit v3 + `Microsoft.AspNetCore.Mvc.Testing` 10.0.15 + Testcontainers.MsSql 4.17.0):** create/join room, authorization of facilitator vs voter vs observer, vote hide/reveal, persistence, SignalR broadcast with `Microsoft.AspNetCore.SignalR.Client` 10.0.15. Tests start an official SQL Server container; accept the image EULA in code, never in source control as a password.
- **Angular unit tests:** the **default runner for new Angular 22 CLI projects is Vitest** (with jsdom). Official guide: [angular.dev unit testing](https://angular.dev/guide/testing). Test components and services for join, board state, and the SignalR wrapper. Karma remains supported but should not be chosen for a new app.
- **e2e (Playwright 1.65.2):** one happy path as soon as the vertical slice exists — create room, join in a second browser, vote, reveal, see stats. Expand coverage as chunks land.

Each chunk that ships behavior also ships tests for that behavior. CI must be green before the chunk is pushed.

### Linting and analyzers

- `Directory.Build.props`: `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<Nullable>enable</Nullable>`, `<AnalysisLevel>latest</AnalysisLevel>`, `<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>`.
- Root `.editorconfig` for C# and TypeScript.
- Angular: official ESLint setup (`angular-eslint` / `ng lint`).
- `dotnet format --verify-no-changes` and `ng lint` in CI.

### CI (GitHub Actions)

On every push to `main` (and any future branch):

1. `actions/setup-dotnet` with SDK **10.0.404** (from `global.json`).
2. `actions/setup-node` with Node 26, cache npm.
3. Restore, build, `dotnet format --verify-no-changes`, `dotnet test` (Docker is available on `ubuntu-latest` for Testcontainers).
4. `npm ci`, `ng lint`, `ng test` in non-watch / CI mode.
5. Playwright e2e once that project exists (install browsers in the job).

Run CI on `ubuntu-latest`. No secrets in logs. No deploy job until crowndog asks for one.

---

## 11. Local Windows dev setup

On the Windows machine (user `blake`):

1. Git, **.NET SDK 10.0.404**, **Node.js 26.14.0 LTS** (or 22.22.3+ / 24.15.0+), and **Podman** (Podman Desktop or the Podman CLI with a `podman machine`; see decision 11) for the SQL Server container and Testcontainers. Visual Studio 2026 or VS Code with the C# and Angular extensions. SQL Server Express LocalDB is optional if you already have Visual Studio / SQL Server Express and want to skip containers for interactive work only.
2. Clone `crounial/planning-poker`, checkout `main`.
3. `podman compose up -d` for SQL Server 2025 CU11 (`compose.yaml`). Set the API connection string and `sa` password with `dotnet user-secrets` (and a gitignored `.env` for Compose). Do not put passwords in `appsettings.json` or the repo.
4. `dotnet watch run` on the API (https://localhost:7xxx) and `ng serve` in `web/` with a proxy to the API.
5. Apply EF migrations on startup in Development, or via `dotnet ef database update`.
6. Tests: `dotnet test` (starts Testcontainers MsSql; Docker must be running), `ng test`, `npx playwright test` from the repo root.

The agent box will not run a public host or a tunnel. Local URLs stay on the Windows machine.

---

## 12. First vertical slice

The first slice that is a real planning poker app, not just scaffolding, is this:

> A facilitator creates a room in the browser and gets a join code. A second person joins with only a display name. Both appear in the room in real time. They estimate one ad-hoc story with the Fibonacci deck; votes stay hidden until the facilitator reveals; the board then shows each vote plus average and consensus. The room and the result are stored in SQL Server / Azure SQL and survive a refresh.

That slice is the end of **chunk 6** below. Everything before it exists to make that path real, tested, and CI-clean. Features after chunk 6 (roles beyond creator/voter, other decks, story lists, timer, history UI, export) layer onto this loop.

---

## 13. Chunked implementation plan

Work these in order on `main` (fast-forward only). After each pushed chunk: a short progress report (what landed, tests, SHA, what is next). No secrets in commits.

### Chunk 1 — Repo foundation

- **Scope:** `global.json` (SDK 10.0.404), `Directory.Build.props`, `.editorconfig`, solution, empty API + domain + infrastructure + test projects on .NET 10, Angular 22 app in `web/` (CLI defaults, ESLint, Vitest), `.gitignore`, CI workflow that builds and runs the scaffold tests, Compose file stub for SQL Server 2025.
- **Deliverables:** `dotnet build` and `ng test` / `ng lint` clean with warnings as errors; CI green; README updated with how to run locally (still no product features).
- **Tests:** default xUnit and Vitest scaffolds passing in CI.

### Chunk 2 — Data model and EF Core

- **Scope:** entities from section 6, `PlanningPokerDbContext`, `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15, first migration, Compose SQL Server 2025 CU11, user-secrets documented, not committed.
- **Deliverables:** a migrated local database; no connection strings or `sa` passwords in git.
- **Tests:** Testcontainers.MsSql integration test that applies migrations and round-trips a room + participant + story + vote.

### Chunk 3 — Rooms API (create and join)

- **Scope:** create room, join by code and display name, get snapshot, facilitator and participant tokens as HTTP-only cookies, basic error handling.
- **Deliverables:** REST endpoints, OpenAPI, no UI yet (or a temporary raw call is fine).
- **Tests:** WebApplicationFactory tests for create, join, unknown code, duplicate names in a room, cookie issued, unauthorized snapshot.

### Chunk 4 — Angular create / join screens

- **Scope:** landing page (create or enter code), display-name join, a read-only room view from REST (no live updates yet).
- **Deliverables:** usable UI against the chunk 3 API, proxy in dev.
- **Tests:** Vitest for the create/join components and API service (HttpClient testing).

### Chunk 5 — SignalR presence

- **Scope:** room hub, group per room, join/leave and snapshot push, Angular SignalR service wired into the room view. Single instance, no Azure SignalR.
- **Deliverables:** two browsers see a participant appear and disappear without refresh.
- **Tests:** API test that a second client receives a presence event; Angular unit tests for the hub wrapper (mocked connection).

### Chunk 6 — Voting loop (vertical slice)

- **Scope:** one current story (title can be a default “Story 1” if the list is not built yet), Fibonacci cards, hidden votes, reveal, average / median / consensus, persist votes and revealed result.
- **Deliverables:** the vertical slice in section 12, end to end.
- **Tests:** domain tests for stats; API tests for hide/reveal and that hidden values are not in client payloads; first Playwright flow (two contexts, vote, reveal).

### Chunk 7 — Roles

- **Scope:** facilitator / voter / observer, permission checks on reveal, re-vote, and deck changes; UI that hides controls the role cannot use.
- **Deliverables:** a joiner can pick observer; only the facilitator reveals.
- **Tests:** API authorization tests per role; Angular tests for control visibility; Playwright for an observer who cannot vote.

### Chunk 8 — Decks

- **Scope:** switch Fibonacci, T-shirt, and a custom deck (labels + optional numeric values). Changing deck mid-round is blocked or forces a re-vote (pick one and test it).
- **Deliverables:** deck picker for the facilitator; averages skipped for non-numeric cards.
- **Tests:** domain tests for custom decks and non-numeric stats; API and UI tests for switching decks.

### Chunk 9 — Story list

- **Scope:** add, edit, reorder, skip, and select current story; board follows the current story; completed stories keep their final estimate.
- **Deliverables:** a working backlog inside the room.
- **Tests:** API tests for ordering and current-story transitions; Angular list tests; Playwright add-two-stories-and-estimate-both.

### Chunk 10 — Re-vote and timer

- **Scope:** re-vote increments `CurrentRound` and keeps prior rounds; timer start/pause/reset broadcast; expiry notification only.
- **Deliverables:** facilitator controls for re-vote and timer.
- **Tests:** persistence of both rounds; SignalR timer events; Playwright re-vote.

### Chunk 11 — History and export

- **Scope:** in-room history of stories and rounds; CSV and JSON export for the facilitator. Results are kept indefinitely — no retention window and no purge job.
- **Deliverables:** history view + download. Closed rooms remain readable and exportable.
- **Tests:** export contents and authorization; a closed room’s history remains available (nothing is auto-deleted).

### Chunk 12 — Hardening

- **Scope:** accessibility pass (keyboard, names, contrast, live regions for reveal), empty and error states, production config (HTTPS, cookie flags, health checks, forwarding headers), structured logging without tokens, final README for Windows dev and a future Azure App Service + Azure SQL deploy.
- **Deliverables:** a v1 the team can actually run; still no secrets in the repo.
- **Tests:** any new guards covered; full CI including Playwright; lint and analyzers still clean.
- **Added by crowndog during this chunk:** a proper dark theme: follows `prefers-color-scheme` (live), a System / Light / Dark toggle in the header remembered in `localStorage` (preference only), no flash on load, WCAG AA contrast in both themes, checked by Vitest and Playwright (including axe).
- **Delivered:** see the README sections "Themes and accessibility", "Hardening and production settings", and "Deploying to Azure". CI (a .NET job, an Angular job, and a Playwright job with a SQL Server service) is written but kept outside the repository until the push token has the `workflow` scope.

**Out of these chunks (later, after a new approval):** Entra ID / Microsoft-account sign-in, Jira or Azure DevOps import, ~~Azure deploy pipeline~~ (done: Azure Pipelines and Bicep, see the addendum in section 9), Azure SignalR scale-out.

---

## 14. Decisions for crowndog

Decisions 1, 3, and 9 are already decided by crowndog. Please confirm or override the remaining recommended defaults. Implementation should not start until the open items are accepted (or amended).

1. **.NET line — decided by crowndog:** .NET **10.0.15 LTS** (SDK **10.0.404**), not the current STS line. Official EOL is 14 November 2028.
2. **Front end:** **Angular 22.3.2** on **Node.js 26.14.0 LTS** (22.22.3+ and 24.15.0+ supported too), Vitest as the unit runner (CLI default).
3. **Database — decided by crowndog:** **Azure SQL Database** in production, **EF Core SQL Server provider 10.0.15**, local **SQL Server 2025 CU11** in Docker (LocalDB allowed on Windows for interactive dev), tests via **Testcontainers.MsSql**.
4. **Auth:** ~~Anonymous display-name rooms with a facilitator token~~ **replaced (crowndog, 4 December 2026, built in chunks G1 to G3):** members of one GitHub organization sign in with GitHub (a private GitHub App; no accounts of our own). A person *is* their participant (`Participant.UserId`, one per room), rooms have a creator (`CreatedByUserId`), and the facilitator role can move (take over, or hand to an online player) with a recorded history. There are no participant tokens. Rooms from before this change are kept and read as archived. See `docs/github-plan.md` and the README.
5. **Story import:** **Not in v1.** Manual story list only. No Jira or Azure DevOps integration until a later approval. CSV import only if requested as a small follow-up.
6. **Real time:** **SignalR** in-process on a single app instance. No Azure SignalR Service in v1.
7. **Hosting:** **Azure App Service Linux B1 + Azure SQL Database Basic**, estimated **about $17/month** plus any extra backup/egress (East US list prices, see section 9). Use the official Azure SQL free offer only for early/dev cloud trials (no SLA, auto-pause and monthly caps). No deploy until you ask. The deployment now also needs the GitHub App and Key Vault of the README section "GitHub sign-in in Azure".
8. **Timer expiry:** **Notify only**, do not auto-reveal.
9. **Retention — decided by crowndog:** Store results **indefinitely**. No automatic retention or purge job. The team will clean up the database manually when they deem it necessary.
10. **Process:** Implement **chunk by chunk on `main`**, tests and CI green, progress report after each fast-forward push, commits as crounial. No force-push, PRs, or tags unless you approve them.
11. **Container runtime — decided by crowndog:** **Podman**, not Docker (Docker cannot be used on his work machine). The Compose file is `compose.yaml` and runs with `podman compose`; Testcontainers talks to the Podman API (named pipe on Windows). Docker still works with the same files. See the README for setup.
