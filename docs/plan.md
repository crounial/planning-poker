# Planning Poker — Design and Implementation Plan

**Repo:** [crounial/planning-poker](https://github.com/crounial/planning-poker) (private, default branch `main`)  
**Audience:** crowndog (Windows, America/Chicago)  
**Status:** Planning only. No application code in this change. Approval requested before implementation starts.  
**Versions and prices checked:** 3 December 2026, America/Chicago.

This document is the design and a chunked implementation plan for a planning poker web app for Agile teams. The stack is the current stable Angular front end, current stable ASP.NET Core back end, and a database that stores sessions and estimate results.

---

## 1. Repository state

Inspected on 3 December 2026 with `gh` (authenticated as crounial). The Cursor GitHub connector cannot see this private repository, so the tree, README, and issues were read with `gh` and a local clone at `/workspace/planning-poker`.

`main` has a single commit, `e084d762188df7b78efe34c7c78141c47b1edbb4` (“Initial commit”, authored by crounial). The only file is a short `README.md`. There is no application code, no workflow, and no issues or pull requests. The repo is effectively empty aside from the README.

Working rules for later implementation (already agreed):

- Commits authored as `crounial <14062277+crounial@users.noreply.github.com>`.
- Fast-forward pushes only. No force-push, pull requests, or tags without approval.
- Zero build warnings, lint clean, tests for each chunk.
- Work chunk by chunk, with a progress report after each pushed chunk.
- Never commit secrets or connection strings.
- Never run a tunnel or public host from the agent box.

---

## 2. Verified current stable versions

Figures below are the latest *stable* releases as of 3 December 2026, taken from official registries and release metadata.

| Piece | Latest stable | Support | Source |
| --- | --- | --- | --- |
| Angular (`@angular/core`) | **22.3.2** (published 1 December 2026, 22:08 UTC) | Active until about June 2027, LTS until about June 2028 | [npm `@angular/core@22.3.2`](https://registry.npmjs.org/@angular/core/latest), [angular.dev releases](https://angular.dev/reference/releases) |
| Angular CLI | **22.3.0** (latest `latest` tag; CLI patch can lag core by a patch) | Same major as core | [npm `@angular/cli`](https://registry.npmjs.org/@angular/cli/latest) |
| Node.js (required by Angular 22) | Engines: Node 22.22.3+, 24.15.0+, or 26+ | Use current Active LTS | `@angular/core@22.3.2` `engines.node` on npm |
| Node.js LTS to install | **26.14.0** (codename Lithium, released 30 November 2026) | Active LTS | [nodejs.org dist index](https://nodejs.org/dist/index.json), [Node.js releases](https://nodejs.org/en/about/previous-releases) |
| .NET / ASP.NET Core (latest stable) | **11.0.0** runtime, **SDK 11.0.100**, released 10 November 2026 | **STS**, support phase `active`, EOL **14 November 2028** | [releases-index.json](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json), [11.0/releases.json](https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json) |
| .NET LTS alternative | **10.0.15** runtime, **SDK 10.0.404**, released 10 November 2026 | **LTS**, support phase `active`, EOL **14 November 2028** | Same [releases-index.json](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json) |
| EF Core + SQL Server + SQLite providers | **11.0.0** | Ships with .NET 11 | [NuGet Microsoft.EntityFrameworkCore](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore/11.0.0), [SqlServer](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.SqlServer/11.0.0), [Sqlite](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/11.0.0) |
| Npgsql EF Core (PostgreSQL) | **11.0.0** (released 20 November 2026) | Targets EF Core 11 / .NET 11 | [NuGet Npgsql.EntityFrameworkCore.PostgreSQL](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/11.0.0), [11.0 release notes](https://www.npgsql.org/efcore/release-notes/11.0.html) |
| PostgreSQL (upstream current) | **19.0**, released 19 November 2026, current major, EOL 19 November 2031 | Use 19 locally; confirm Azure’s offered major at deploy time | [postgresql.org versions.json](https://www.postgresql.org/versions.json), [PostgreSQL 19 release](https://www.postgresql.org/about/news/postgresql-19-released-3449/) |
| xUnit v3 | **4.0.3** (`xunit.v3`), runner **4.0.1**, `Microsoft.NET.Test.Sdk` **18.12.0** | Current xUnit line for new .NET work | [NuGet xunit.v3](https://www.nuget.org/packages/xunit.v3/4.0.3) |
| Testcontainers .NET | **4.17.0** (`Testcontainers`, `Testcontainers.PostgreSql`) | For API integration tests | [NuGet Testcontainers](https://www.nuget.org/packages/Testcontainers/4.17.0) |
| Playwright (e2e) | **1.65.2** (npm `playwright` and NuGet `Microsoft.Playwright`) | Browser e2e | [npm playwright](https://www.npmjs.com/package/playwright), [NuGet Microsoft.Playwright](https://www.nuget.org/packages/Microsoft.Playwright/1.65.2) |
| SignalR client (tests / TS) | **11.0.0** (`Microsoft.AspNetCore.SignalR.Client`); `@microsoft/signalr` to match at install time | Built into ASP.NET Core 11 | [NuGet SignalR.Client](https://www.nuget.org/packages/Microsoft.AspNetCore.SignalR.Client/11.0.0) |

**Recommended pins for this project:** Angular 22.3.2, Angular CLI 22.3.0 (then align packages to 22.3.2), Node.js 26.14.0, .NET SDK 11.0.100 / ASP.NET Core 11.0.0 (STS), EF Core 11.0.0 with `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0, PostgreSQL 19.0 in local Docker.

.NET 10.0 is the current LTS, but 11.0 STS and 10.0 LTS share the same published EOL date (14 November 2028). Latest stable is therefore 11.0, with no shorter calendar support window than 10.0.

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
| History | Room stays reachable by code for a retention window (default 30 days). Story-by-story results, including re-vote rounds, are stored. |
| Export | Facilitator downloads the session as CSV and JSON (story, final estimate, vote breakdown, timestamps). |

### Later (not v1, unless crowndog says otherwise)

- Sign-in (Microsoft Entra ID / Microsoft accounts, or another provider) so facilitators get a “my rooms” list that survives devices and cleared cookies.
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
  global.json                    # pin SDK 11.0.100
  PlanningPoker.sln
  docker-compose.yml             # PostgreSQL for local dev
  src/
    PlanningPoker.Api/           # ASP.NET Core 11: REST, SignalR, hosts the SPA
    PlanningPoker.Domain/        # entities, enums, vote math (no I/O)
    PlanningPoker.Infrastructure/# DbContext, migrations, repositories
  tests/
    PlanningPoker.Domain.Tests/
    PlanningPoker.Api.Tests/     # WebApplicationFactory + Testcontainers
  web/                           # Angular 22 app (CLI project)
  e2e/                           # Playwright
  .github/workflows/ci.yml
```

Connection strings and secrets live in .NET user secrets (dev), environment variables or a Key Vault reference (prod), and a gitignored `.env` for Compose. `appsettings.json` may contain only non-secret defaults.

Suggested HTTP and hub surface (names can move slightly during implementation):

- `POST /api/rooms` — create room, returns code + facilitator token
- `POST /api/rooms/{code}/join` — join as voter or observer
- `GET /api/rooms/{code}` — current snapshot (authorized participant)
- `POST /api/rooms/{code}/stories`, vote, reveal, revote, timer, export
- Hub `/hubs/room` — group per room, presence and live updates

---

## 6. Data model

Logical model (PostgreSQL, UUID primary keys, UTC timestamps):

```text
Room
  Id, Code (unique, short), Name, PassphraseHash (nullable),
  DeckKind (Fibonacci | TShirt | Custom), CustomDeckJson (nullable),
  FacilitatorParticipantId (nullable until first join completes),
  TimerSecondsDefault, Status (Open | Closed),
  CreatedAt, ClosesAt / RetainedUntil, ClosedAt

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

Facilitator authority in v1 is a high-entropy **facilitator token** issued at room creation, stored in an HTTP-only secure cookie (and shown once so it can be saved). Participants get a participant token in the same way. Tokens are hashed at rest. This is not a user account.

Vote values stay on the server when hidden; clients only receive “voted / not voted” until reveal.

---

## 7. Database and EF Core comparison

All three official providers are at **11.0.0** and will work with this model. The choice is about local dev, production hosting, and test fidelity.

| | **PostgreSQL** + `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 | **SQL Server / Azure SQL** + `Microsoft.EntityFrameworkCore.SqlServer` 11.0.0 | **SQLite** + `Microsoft.EntityFrameworkCore.Sqlite` 11.0.0 |
| --- | --- | --- | --- |
| Local dev | Official `postgres` container via Docker Desktop on Windows | SQL Server container or LocalDB; heavier | File on disk, zero services |
| Production | Azure Database for PostgreSQL Flexible Server | Azure SQL Database | Not recommended as the production store (concurrency, types, backup story) |
| Tests | Testcontainers.PostgreSql — same engine as prod | Testcontainers SQL Server — slower images | Very fast, but type and concurrency differences leak into tests |
| Fit | Open, cheap enough at small size, excellent Docker story, first-class EF provider | Natural if the rest of the estate is already SQL Server | Excellent for throwaway spikes, weak as the only database |

**Recommendation:** PostgreSQL for development and production, with EF Core migrations. Locally, Docker Compose runs PostgreSQL 19.0. In CI and API tests, Testcontainers starts PostgreSQL so tests hit the same provider. Do not use a SQLite “dev mode” that production never runs.

Pin the production Azure PostgreSQL major to whatever Flexible Server offers at deploy time if 19 is not yet an option there; the Npgsql 11 provider assumes at least PostgreSQL 16 by default, so 16–19 are all fine.

Secrets: `dotnet user-secrets` on the API project for Windows dev; environment variables (or Key Vault) in Azure. Never commit a connection string.

---

## 8. Auth options

| Option | What it gives | Cost / complexity | When |
| --- | --- | --- | --- |
| **None (anonymous display-name rooms)** | Fast join, no account, facilitator token cookie | Low. Room history is tied to the code and token, not a person. | **v1 default** |
| Entra ID / Microsoft accounts | “My rooms,” recovery after a new browser, optional org restriction | App registration, redirect URLs, token validation. Free for personal Microsoft accounts and many Entra tenants at this scale; check current Entra pricing if a paid SKU is required. | v2, or v1 if crowndog wants signed-in facilitators from day one |
| Other (Google, GitHub, magic link) | Similar to Entra, different identity | Extra provider surface, still no product value until “my rooms” exists | Only if the audience is clearly not Microsoft-centric |

**Recommendation:** v1 is anonymous rooms with a display name, optional passphrase, and a facilitator token. Design the `Participant` row with a nullable `UserId` so Entra (or another provider) can be added later without a rewrite. Flag this as a decision below.

---

## 9. Hosting and monthly cost estimates

All dollar figures are **estimates**, pay-as-you-go list prices in **USD**, **East US**, excluding tax, reservations, and discounts, checked 3 December 2026. Compute months are shown as **hourly rate × 730**. Region, currency, and Microsoft’s list prices change; confirm in the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) and the official pages linked below before buying anything. A Central US region would be closer to America/Chicago and may differ slightly in price.

Sources: [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices) (queried 3 December 2026), plus the official pricing pages.

| Service (East US) | Official meter (Retail API) | Estimate |
| --- | --- | --- |
| **Azure App Service Linux Basic B1** (1 vCPU, 1.75 GB, always on) | product `Azure App Service Basic Plan - Linux`, sku `B1`, **$0.017/hour** | **~$12.41/month** per instance |
| App Service Windows B1 (same size; avoid unless needed) | `Azure App Service Basic Plan`, sku `B1`, $0.075/hour | ~$54.75/month |
| **Azure Database for PostgreSQL Flexible Server Burstable B1MS** (1 vCore, 2 GiB) | product `Azure Database for PostgreSQL Flexible Server Burstable BS Series Compute`, sku `B1MS`, **$0.017/hour** | **~$12.41/month** compute only |
| PostgreSQL storage, backup, IOPS, HA | billed separately | See [Flexible Server pricing](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/). A small provisioned disk is typically a few dollars per month; HA roughly doubles compute. |
| Azure SQL Database **Basic** (alternative) | `SQL Database Single Basic`, sku `B`, **$0.161/day** | **~$4.83–$4.90/month** |
| Azure SQL Database **S0** (alternative) | `SQL Database Single Standard`, sku `S0`, **$0.4839/day** | **~$14.52/month** |
| **Azure Container Apps** Consumption | active vCPU **$0.000024/s**, idle vCPU **$0.000003/s**, memory **$0.000003/GiB-s**, requests **$0.40/million**; monthly free grant 180,000 vCPU-seconds, 360,000 GiB-seconds, 2 million requests | Idle-only always-on can be several dollars; a replica that stays “active” because of SignalR can land around the mid-tens of dollars. Official: [Container Apps pricing](https://azure.microsoft.com/en-us/pricing/details/container-apps/), [billing docs](https://learn.microsoft.com/en-us/azure/container-apps/billing) |
| Azure SignalR Service Standard | **$1.61/day** per unit + $1/million messages | **~$48/month** — skip for v1 |
| Azure SignalR Service Free unit | $0/day | Fine later if a backplane is needed at very small scale |
| App Service **Free F1** | $0, 60 CPU minutes/day, no SLA | Dev experiments only, not production and a poor SignalR host |

Official pricing pages:

- [App Service on Linux](https://azure.microsoft.com/en-us/pricing/details/app-service/linux/)
- [Azure Database for PostgreSQL Flexible Server](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/)
- [Azure SQL Database](https://azure.microsoft.com/en-us/pricing/details/azure-sql-database/)
- [Azure Container Apps](https://azure.microsoft.com/en-us/pricing/details/container-apps/)
- [Azure SignalR Service](https://azure.microsoft.com/en-us/pricing/details/signalr-service/)

**Recommended v1 host:** one **Linux App Service B1** (always-on, simple WebSockets, predictable bill) serving the API + Angular, plus **PostgreSQL Flexible Server B1MS** (no HA at first). **Estimate: about $25/month** for compute + database compute in East US, plus storage, backup, and any egress beyond the usual included allowance. That is enough for personal use and small Agile teams.

Container Apps is a good later option if traffic is spiky, but SignalR wants at least one warm replica, so it does not automatically go to zero. Other clouds (a small Linux VM, Fly.io, Render, and so on) can be cheaper; they are not the default here because the stack is .NET + Azure-friendly, and those prices were not used as the basis of this estimate.

GitHub Actions minutes for this private repo are likely to stay inside the included GitHub plan; confirm against [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions) if usage grows.

---

## 10. Testing, linting, and CI

### Tests

- **Domain (xUnit v3):** deck rules, reveal math (average, median, consensus), round/re-vote invariants, join-code generation.
- **API (xUnit v3 + `Microsoft.AspNetCore.Mvc.Testing` 11.0.0 + Testcontainers PostgreSQL 4.17.0):** create/join room, authorization of facilitator vs voter vs observer, vote hide/reveal, persistence, SignalR broadcast with `Microsoft.AspNetCore.SignalR.Client`.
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

1. `actions/setup-dotnet` with SDK 11.0.100 (from `global.json`).
2. `actions/setup-node` with Node 26, cache npm.
3. Restore, build, `dotnet format --verify-no-changes`, `dotnet test`.
4. `npm ci`, `ng lint`, `ng test` in non-watch / CI mode.
5. Playwright e2e once that project exists (install browsers in the job).

Run CI on `ubuntu-latest`. No secrets in logs. No deploy job until crowndog asks for one.

---

## 11. Local Windows dev setup

On the Windows machine (user `blake`):

1. Git, **.NET SDK 11.0.100**, **Node.js 26.14.0 LTS**, Docker Desktop (for PostgreSQL and Testcontainers).
2. IDE: Visual Studio 2026 or VS Code with the C# and Angular extensions.
3. Clone `crounial/planning-poker`, checkout `main`.
4. `docker compose up -d` for PostgreSQL. Set the API connection string with `dotnet user-secrets`.
5. `dotnet watch run` on the API (https://localhost:7xxx) and `ng serve` in `web/` with a proxy to the API.
6. Apply EF migrations on startup in Development, or via `dotnet ef database update`.
7. Tests: `dotnet test`, `ng test`, `npx playwright test` from the repo root.

The agent box will not run a public host or a tunnel. Local URLs stay on the Windows machine.

---

## 12. First vertical slice

The first slice that is a real planning poker app, not just scaffolding, is this:

> A facilitator creates a room in the browser and gets a join code. A second person joins with only a display name. Both appear in the room in real time. They estimate one ad-hoc story with the Fibonacci deck; votes stay hidden until the facilitator reveals; the board then shows each vote plus average and consensus. The room and the result are stored in PostgreSQL and survive a refresh.

That slice is the end of **chunk 6** below. Everything before it exists to make that path real, tested, and CI-clean. Features after chunk 6 (roles beyond creator/voter, other decks, story lists, timer, history UI, export) layer onto this loop.

---

## 13. Chunked implementation plan

Work these in order on `main` (fast-forward only). After each pushed chunk: a short progress report (what landed, tests, SHA, what is next). No secrets in commits.

### Chunk 1 — Repo foundation

- **Scope:** `global.json`, `Directory.Build.props`, `.editorconfig`, solution, empty API + domain + infrastructure + test projects on .NET 11, Angular 22 app in `web/` (CLI defaults, ESLint, Vitest), `.gitignore`, CI workflow that builds and runs the scaffold tests, Compose file stub.
- **Deliverables:** `dotnet build` and `ng test` / `ng lint` clean with warnings as errors; CI green; README updated with how to run locally (still no product features).
- **Tests:** default xUnit and Vitest scaffolds passing in CI.

### Chunk 2 — Data model and EF Core

- **Scope:** entities from section 6, `PlanningPokerDbContext`, Npgsql 11, first migration, Compose PostgreSQL 19, user-secrets documented, not committed.
- **Deliverables:** a migrated local database; no connection strings in git.
- **Tests:** Testcontainers integration test that applies migrations and round-trips a room + participant + story + vote.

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

- **Scope:** in-room history of stories and rounds; CSV and JSON export for the facilitator; retention window enforced (default 30 days).
- **Deliverables:** history view + download.
- **Tests:** export contents and authorization; a test that a closed/expired room behaves as designed.

### Chunk 12 — Hardening

- **Scope:** accessibility pass (keyboard, names, contrast, live regions for reveal), empty and error states, production config (HTTPS, cookie flags, health checks, forwarding headers), structured logging without tokens, final README for Windows dev and a future Azure deploy.
- **Deliverables:** a v1 the team can actually run; still no secrets in the repo.
- **Tests:** any new guards covered; full CI including Playwright; lint and analyzers still clean.

**Out of these chunks (later, after a new approval):** Entra ID / Microsoft-account sign-in, Jira or Azure DevOps import, Azure deploy pipeline, Azure SignalR scale-out.

---

## 14. Decisions for crowndog

Please confirm or override these recommended defaults. Implementation should not start until this list is accepted (or amended).

1. **.NET line:** .NET **11.0.0 STS** (SDK 11.0.100), not 10.0 LTS — latest stable, and the published EOL date is the same (14 November 2028).
2. **Front end:** **Angular 22.3.2** on **Node.js 26.14.0 LTS**, Vitest as the unit runner (CLI default).
3. **Database:** **PostgreSQL** (local Docker 19.0, Azure Flexible Server in production, EF Core + Npgsql 11.0.0, Testcontainers in tests). Not SQL Server and not SQLite-as-prod.
4. **Auth for v1:** **Anonymous display-name rooms** with a facilitator token and optional passphrase. Entra ID / Microsoft accounts later. Nullable `UserId` reserved on `Participant`.
5. **Story import:** **Not in v1.** Manual story list only. No Jira or Azure DevOps integration until a later approval. CSV import only if requested as a small follow-up.
6. **Real time:** **SignalR** in-process on a single app instance. No Azure SignalR Service in v1.
7. **Hosting:** **Azure App Service Linux B1 + Azure Database for PostgreSQL Flexible Server B1MS**, estimated **about $25/month** plus storage/backup/egress (East US list prices, see section 9). No deploy until you ask.
8. **Timer expiry:** **Notify only**, do not auto-reveal.
9. **Retention:** Room history kept **30 days** after close (or last activity), then eligible for deletion.
10. **Process:** Implement **chunk by chunk on `main`**, tests and CI green, progress report after each fast-forward push, commits as crounial. No force-push, PRs, or tags unless you approve them.
