# planning-poker

Planning poker web app for Agile teams: Angular front end, .NET API, database-backed results.

**Status:** chunk 11 of 12 (history and export). A facilitator creates a room; others join as a voter or an
observer. Everyone sees people join and go online live. The room has a backlog: the facilitator can add, edit,
reorder, skip, and select the current story, and the board follows that story. A new room still starts with
"Story 1". Completed stories keep their final estimate. Decks are Fibonacci, T-shirt, or custom (labels can
carry optional numeric values, for example `S=1`). The facilitator can change the deck before anyone has voted,
or after a re-vote and before the first vote of the new round; a change is blocked once anyone has voted, or
while a result is showing. Votes stay hidden until the facilitator reveals them. After a reveal, the facilitator
can start a new round on the same story; earlier votes stay in the history. The facilitator can start, pause, or
reset a countdown; when it ends the room is notified, but the cards are not revealed. Everyone can read the
in-room history of stories and rounds. The facilitator can download a CSV or JSON export, and can close the
room; history and exports stay available after close. Results are kept indefinitely. Observers watch but cannot
vote. The design, data model, hosting estimates, and the chunk list are in [`docs/plan.md`](docs/plan.md).

## Stack

| Piece            | Version (pinned)                                                                          |
| ---------------- | ----------------------------------------------------------------------------------------- |
| .NET SDK         | 10.0.404 (LTS), pinned in `global.json`                                                   |
| Angular          | 22.3.x (`web/`), Vitest unit tests, ESLint (`angular-eslint`)                             |
| Node.js          | 26.14.0 LTS (`.nvmrc`)                                                                    |
| Test runner      | xUnit v3 4.0.3 on Microsoft.Testing.Platform                                              |
| EF Core          | 10.0.15 (`Microsoft.EntityFrameworkCore.SqlServer`), `dotnet-ef` 10.0.15                  |
| Database         | Azure SQL Database in production; SQL Server 2025 CU11 container locally                  |
| Integration test | Testcontainers.MsSql 4.17.0 (real SQL Server in a Podman or Docker container)             |
| SignalR clients  | `Microsoft.AspNetCore.SignalR.Client` 10.0.15 (tests), `@microsoft/signalr` 10.0.11 (web) |
| Browser tests    | Playwright (`@playwright/test` in `web/`), Chromium                                       |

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

The browser tests (Playwright) need the real stack, so they are run separately; see
[End-to-end tests](#end-to-end-tests).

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

Open <http://localhost:4200>. The dev server forwards `/api` and `/hubs` (including WebSockets) to the API on
`localhost:5080` (`web/proxy.conf.json`), so the browser sees one origin and the HTTP-only session cookie works. The API needs the
database from [Database](#database) running and migrated.

What the UI does today:

- **Landing page (`/`):** start a room (name, your name, card deck, optional passphrase) or join one with a code
  and a display name (Voter or Observer).
- **Room page (`/r/<code>`):** loads the room from `GET /api/rooms/{code}` (room, participants, custom deck,
  stories), then connects to the live hub. The backlog is on the room page; the board follows the current story.
  Participants are listed under **Online** and **Offline**, and the page
  says whether the live connection is up (with a Reconnect button if it gave up). Opening the link without being
  a participant shows the join form first. To try it, open the room link in a second browser profile (or a
  private window, which has its own cookies) and join under another name.
- **Access token:** shown once on the room page after you create or join, so you can save it. It is kept in memory
  only and is never written to `localStorage` or `sessionStorage`; the cookie does the work in the same browser.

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

## Rooms API

Chunk 3 adds the first endpoints. With the database running and migrated (see above) and the API started, the
OpenAPI document is at <http://localhost:5080/openapi/v1.json> (Development only). In PowerShell:

```powershell
# Create a room; you become its facilitator. The token also arrives as an HTTP-only cookie, which
# -SessionVariable keeps for the later calls.
$room = Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/rooms -ContentType 'application/json' `
  -Body '{"name":"Sprint 42","displayName":"Ada"}' -SessionVariable ada
$room.code          # the join code, for example JQSYHM

# Someone else joins with the code and a display name (add "passphrase" if the room has one)
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/join" -ContentType 'application/json' `
  -Body '{"displayName":"Grace"}' -SessionVariable grace

# Room snapshot, as Grace
Invoke-RestMethod -Uri "http://localhost:5080/api/rooms/$($room.code)" -WebSession $grace
```

| Endpoint                      | Purpose                                    | Success | Errors                                                                          |
| ----------------------------- | ------------------------------------------ | ------- | ------------------------------------------------------------------------------- |
| `POST /api/rooms`             | Create a room and its facilitator          | 201     | 400 validation                                                                  |
| `POST /api/rooms/{code}/join` | Join as `Voter` (default) or `Observer`    | 201     | 400 validation, 403 passphrase, 404 no such room, 409 name taken or room closed |
| `GET /api/rooms/{code}`       | Snapshot: room, you, participants, stories | 200     | 401 no valid token, 404 no such room                                            |

Errors are RFC 9457 problem details (`application/problem+json`).

How identity works (there are no accounts):

- Creating or joining returns a 256-bit random **token** once, and sets it as an HTTP-only, `SameSite=Lax`
  cookie named `pp_<code>` (30 days; `Secure` whenever the request is HTTPS). The token is also in the response
  body so it can be saved; send it later as `Authorization: Bearer <token>` (for example from another device).
- Only the SHA-256 **hash** of the token is stored. The facilitator token is simply the token of the
  participant whose role is `Facilitator`; there is one token per participant.
- Display names are unique within a room, case-insensitively. Join codes are 6 characters from an alphabet
  without look-alikes and are matched case-insensitively.
- Optional room passphrases are stored as PBKDF2-SHA256 hashes (600,000 iterations, per-room salt).
- Responses are `Cache-Control: no-store`. No tokens or hashes are logged or returned in snapshots.
- Not yet in place (chunk 12, hardening): rate limiting of passphrase guesses, forwarded-header handling
  behind a proxy, and production HTTPS settings.

## Voting API

Chunk 6 adds voting, chunk 7 adds re-vote plus a facilitator-only deck change, chunk 9 adds the story
list, chunk 10 adds a room countdown, and chunk 11 adds history, CSV/JSON export, and closing a room. A new room starts with one story, "Story 1", already open for
votes. These endpoints need the participant token (cookie or `Authorization: Bearer`), like
`GET /api/rooms/{code}`.

```powershell
# Grace votes (voting again replaces her card until the reveal); then Ada, the facilitator, reveals
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/votes" -ContentType 'application/json' `
  -Body '{"card":"5"}' -WebSession $grace
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/reveal" -WebSession $ada

# Ada starts a new round on the same story (earlier votes stay in the history)
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/revote" -WebSession $ada

# Ada may also change the deck before anyone has voted (or after a re-vote, before the first vote)
Invoke-RestMethod -Method Put -Uri "http://localhost:5080/api/rooms/$($room.code)/deck" -ContentType 'application/json' `
  -Body '{"deckKind":"TShirt"}' -WebSession $ada

# Ada adds a second story, then (after a reveal) moves the board onto it
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/stories" -ContentType 'application/json' `
  -Body '{"title":"Login page"}' -WebSession $ada
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/stories/$($storyId)/select" -WebSession $ada

# Ada starts a 60-second countdown (pause and reset are the same shape)
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/timer/start" -ContentType 'application/json' `
  -Body '{"seconds":60}' -WebSession $ada

# Anyone in the room can read history; only Ada can export or close the room
Invoke-RestMethod -Uri "http://localhost:5080/api/rooms/$($room.code)/history" -WebSession $grace
Invoke-WebRequest -Uri "http://localhost:5080/api/rooms/$($room.code)/export.csv" -WebSession $ada -OutFile "planning-poker-$($room.code).csv"
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/rooms/$($room.code)/close" -WebSession $ada
```

| Endpoint                                     | Purpose                                                       | Success | Errors                                                                                      |
| -------------------------------------------- | ------------------------------------------------------------- | ------- | ------------------------------------------------------------------------------------------- |
| `POST /api/rooms/{code}/votes`               | Cast or replace your card for the current round               | 204     | 400 missing or unknown card, 401, 403 observer, 404, 409 room closed or already revealed    |
| `POST /api/rooms/{code}/reveal`              | Reveal the round (facilitator only)                           | 200     | 401, 403 not the facilitator, 404, 409 no votes yet, already revealed, or room closed       |
| `POST /api/rooms/{code}/revote`              | Start a new round on the same story (facilitator only)        | 200     | 401, 403 not the facilitator, 404, 409 still hidden, no revealed story, or room closed      |
| `PUT /api/rooms/{code}/deck`                 | Change the room's card deck (facilitator only)                | 200     | 400 validation, 401, 403 not the facilitator, 404, 409 votes in / result showing, or closed |
| `POST /api/rooms/{code}/stories`             | Add a pending story (facilitator only)                        | 200     | 400 validation, 401, 403 not the facilitator, 404, 409 closed                               |
| `PATCH /api/rooms/{code}/stories/{id}`       | Edit title and description (facilitator only)                 | 200     | 400 validation, 401, 403, 404, 409 closed                                                   |
| `PUT /api/rooms/{code}/stories/order`        | Set the display order of every story (facilitator only)       | 200     | 400 validation, 401, 403, 404, 409 closed                                                   |
| `POST /api/rooms/{code}/stories/{id}/select` | Make a story current (facilitator only)                       | 200     | 401, 403, 404, 409 votes in on the current story, or closed                                 |
| `POST /api/rooms/{code}/stories/{id}/skip`   | Skip a story (facilitator only)                               | 200     | 401, 403, 404, 409 already revealed, or closed                                              |
| `POST /api/rooms/{code}/timer/start`         | Start or resume the countdown (facilitator only)              | 200     | 400 duration required or out of range, 401, 403, 404, 409 closed                            |
| `POST /api/rooms/{code}/timer/pause`         | Pause a running countdown (facilitator only)                  | 200     | 401, 403, 404, 409 not running or closed                                                    |
| `POST /api/rooms/{code}/timer/reset`         | Stop the countdown and restore the default (facilitator only) | 200     | 401, 403, 404, 409 closed                                                                   |
| `GET /api/rooms/{code}/history`              | Story and round history (any participant)                     | 200     | 401, 404                                                                                    |
| `GET /api/rooms/{code}/export.json`          | JSON export of that history (facilitator only)                | 200     | 401, 403 not the facilitator, 404                                                           |
| `GET /api/rooms/{code}/export.csv`           | CSV export of that history (facilitator only)                 | 200     | 401, 403 not the facilitator, 404                                                           |
| `POST /api/rooms/{code}/close`               | Close the room (facilitator only)                             | 200     | 401, 403 not the facilitator, 404, 409 already closed                                       |

- **Hidden until the reveal:** the snapshot and the hub never contain another person's card while a round is
  open. They carry `hasVoted` per participant, and `you.vote` holds only the caller's own card. Everyone gets the
  same `result` (every vote, plus the statistics) once the story is revealed. Vote and reveal responses are
  `Cache-Control: no-store`.
- **Cards:** the Fibonacci deck is `0 1 2 3 5 8 13 21 ? ☕`, the T-shirt deck `XS S M L XL ? ☕`, and custom decks
  are whatever the facilitator typed. A custom card may be a label, a plain number, or `Label=number` (so a word
  such as `S=1` has a value for the average). The board shows the labels; `S=1` is voted as `S`. Labels are
  matched case-insensitively against the room's deck.
- **Statistics** (`result.stats`): the distribution per card, the average (rounded to 2 places) and median of the
  numeric cards (`null` when no vote was numeric, as with T-shirt sizes), and the consensus: `Full` (two or more
  votes, all the same card), `Near` (all votes on two neighbouring numeric cards, such as 5 and 8), or `None`.
- **Estimate:** `finalEstimate` on the story is set at the reveal only when the votes were unanimous on a numeric
  card. Otherwise it stays empty until a later chunk lets the facilitator decide.
- **Re-vote:** increments `currentRound`, sets the story back to voting, and clears `finalEstimate`. Votes from
  earlier rounds stay in the database. The board is empty until people vote again.
- **Changing the deck:** same validation as creating a room. Refused while anyone has voted in the current
  round, or while a revealed result is still showing (those cards have to stay valid). Allowed before the first
  vote, or after a re-vote and before anyone votes again. The facilitator's room page has a deck picker that
  states this policy and disables the controls when a change is blocked. Voters and observers do not see the
  picker.
- **Races:** voting, revealing, re-voting, a deck change, story-list edits, and timer commands lock the room
  (and its current story), so a vote either lands before the reveal or is rejected with 409. It can never change
  a result after it was shown.
- **Story list:** the facilitator adds, edits, reorders, skips, and selects the current story. New stories start
  as pending and do not become current until they are selected. Selecting another story is refused while the
  current one has votes that have not been revealed; after a reveal (or a skip), the board can move on. A
  revealed story keeps its `finalEstimate` when you leave it or come back to it. Skipping the current story
  moves the board to the next pending one, if any. Everyone sees the list live (`storiesChanged`).
- **Timer:** the facilitator starts, pauses, or resets a countdown. `POST .../timer/start` takes an optional
  `seconds` (1 to 3600); if it is omitted, the room's `timerSecondsDefault` is used (and is required when that
  default is 0). Starting a paused timer resumes the remaining time. Everyone sees the state live
  (`timerChanged`, and `timerExpired` when it reaches zero). Expiry notifies the room only — it does not reveal
  the cards. A reveal, a re-vote, or moving the board to another story clears a running countdown. The snapshot
  includes `timer` (status, remaining seconds, and, when running, `endsAt`) so a late joiner can keep time.
- **History and export:** `GET /history` is for every participant. It lists every story and every voting
  round, including earlier re-vote rounds. Cards stay hidden until that round has been revealed — the same
  rule applies to the facilitator's CSV and JSON downloads, because those files may be shared. Closed rooms
  stay readable and exportable; nothing is deleted automatically. Results are kept indefinitely (no retention
  window and no purge job). CSV is UTF-8 with a BOM and CRLF line endings (Excel on Windows). Cells whose first
  non-whitespace character is `=`, `+`, `-`, `@`, a tab, CR, LF, or `|` are prefixed with a single quote so a
  spreadsheet does not treat them as formulas. The files are named `planning-poker-{code}.csv` or `.json` and
  are `Cache-Control: no-store`.
- **Closing a room:** `POST /close` is facilitator-only. It marks the room closed, clears a running timer, and
  notifies everyone (`roomClosed`). New votes, story edits, and a second close are refused (409). History and
  exports still work.
- **Roles:** the **facilitator** (the creator) may vote, reveal, start a re-vote, change the deck, manage
  stories, control the timer, export, and close the room. A **voter** may only vote. An **observer** may watch
  the board (including the revealed result, the countdown, and the history) but cannot vote or change anything.
  The UI hides the controls a role cannot use.

## Live updates (SignalR)

The API hosts one in-process SignalR hub at `/hubs/room?room=<code>` (single instance; no Azure SignalR).
Each room is a SignalR group. The server pushes events; clients send nothing over the hub, and state-changing
commands stay on REST.

| Event (server to client) | When                                                                                      |
| ------------------------ | ----------------------------------------------------------------------------------------- |
| `snapshot`               | To one connection, right after it connects or reconnects: the room as that person sees it |
| `participantJoined`      | To the room when someone joins through `POST /api/rooms/{code}/join`                      |
| `presenceChanged`        | To the room when a participant's first connection opens or their last one closes          |
| `voteCast`               | To the room when someone votes: who and which round, never the card                       |
| `revealed`               | To the room when the facilitator reveals: every vote and the statistics                   |
| `roundReset`             | To the room when the facilitator starts a new round: the story and the new round number   |
| `deckChanged`            | To the room when the facilitator changes the deck: the kind, custom labels, and cards     |
| `storiesChanged`         | To the room when the backlog or the current story changes: stories, current id, result    |
| `timerChanged`           | To the room when the countdown starts, pauses, resumes, or resets                         |
| `timerExpired`           | To the room when the countdown reaches zero (notify only; the cards stay hidden)          |
| `roomClosed`             | To the room when the facilitator closes the room                                          |

- **Who may connect:** only participants of that room, with the same token REST uses: the `pp_<code>` HTTP-only
  cookie (browsers) or `Authorization: Bearer <token>`. Anyone else gets `401` from the hub's negotiate request.
  The token is **not** accepted in the query string, because URLs end up in logs.
- **Presence:** a participant is online while at least one browser tab is connected, so a refresh or a second tab
  does not make them flap. The state is kept in memory (right for one instance) and mirrored on the participant
  row (`IsConnected`, `LastSeenAt`, `LeftAt`). Starting the API clears stale `IsConnected` flags left by a previous
  run, and a failure to do that (for example the database is not up yet) is logged, not fatal.
- **Browsers:** the Angular app uses `@microsoft/signalr` 10.0.11 (matching ASP.NET Core 10) with automatic
  reconnect. A reconnect gets a fresh `snapshot`, so a missed event cannot leave the page wrong.
- **Scaling note:** presence counts and groups live in one process. Running more than one instance needs a
  backplane (Azure SignalR Service or Redis) first, which is a later decision in the plan.

## End-to-end tests

Playwright drives the real app in Chromium with separate browser contexts (separate people): create a room, join
as a voter or an observer, vote, check that nothing is revealed early (including in what the server pushed over
the hub), reveal, re-vote, and refresh. An observer never sees cards or the Reveal / Re-vote buttons. It needs
the database up and migrated and the connection string in user secrets, exactly as in
[Database](#database). Playwright starts the API (`dotnet run`, port 5080) and the Angular dev server (port 4200)
itself, or reuses ones already running there.

```powershell
cd web
npm ci
npm run e2e:install    # one time: downloads Chromium for Playwright (about 130 MB)
npm run e2e            # runs web/e2e/*.e2e.ts
```

Optional environment variables (PowerShell: `$env:NAME = 'value'`):

- `E2E_CHROME_PATH`: use an installed Chrome or Edge instead of the downloaded Chromium.
- `E2E_SHOTS_DIR`: also save screenshots of the voting flow to this folder.

The tests create rooms with new codes in the local database and do not clean them up; they are only for the
local development database.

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
src/PlanningPoker.Api               ASP.NET Core API: /api/health, rooms (Rooms/), voting (Voting/), the SignalR hub (Realtime/)
src/PlanningPoker.Domain            entities and enums, role permissions, join codes, token and passphrase hashing, decks and vote statistics (Voting/), CSV formula guards (Export/)
src/PlanningPoker.Infrastructure    EF Core DbContext, configurations, migrations
tests/PlanningPoker.Domain.Tests    xUnit v3 unit tests
tests/PlanningPoker.Api.Tests       xUnit v3: WebApplicationFactory and Testcontainers SQL Server tests
.config/dotnet-tools.json           pins the dotnet-ef tool
web/                                Angular 22 app (zoneless, standalone components, signals)
web/proxy.conf.json                 dev proxy: /api and /hubs (WebSockets) -> http://localhost:5080
web/src/app/landing                 landing page: create or join
web/src/app/create-room-form        create-room form
web/src/app/join-form               join form (typed code, or the code from the room URL)
web/src/app/room                    room page (/r/<code>): participants and live status
web/src/app/board                   the estimation board: cards, who has voted, reveal, result
web/src/app/deck-picker             facilitator deck picker (Fibonacci, T-shirt, custom)
web/src/app/story-list              room backlog: add, edit, reorder, skip, select current
web/src/app/round-timer             room countdown: start, pause, reset; expiry notice only
web/src/app/room-history            in-room history, CSV/JSON download, and close-room
web/src/app/rooms                   API client, models, error mapping, in-memory session store,
                                    SignalR wrapper (room-hub) and live room state (room-live)
web/e2e, web/playwright.config.ts   Playwright browser tests
```

## Continuous integration

A GitHub Actions workflow (build, format/lint, and tests for .NET and Angular) is written and
ready, but is not in the repository yet. It will be added once the GitHub token has the
`workflow` scope required to push workflow files.
