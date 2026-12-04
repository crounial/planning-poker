# planning-poker

Planning poker web app for Agile teams: Angular front end, .NET API, database-backed results.

**Status:** chunk 12 of 12 (hardening): version 1 is feature-complete; the room redesign is at chunk 3 of 4 (API extras: delete, Clear votes, vote times, story paging). A facilitator creates a room; others join as a voter or an
observer. Everyone sees people join and go online live. The room has a backlog: the facilitator can add, edit,
reorder, skip, delete (if nobody has voted on it), and select the current story, and the board follows that story. A new room still starts with
"Story 1". Completed stories keep their final estimate. Decks are Fibonacci, T-shirt, or custom (labels can
carry optional numeric values, for example `S=1`). The facilitator can change the deck before anyone has voted,
or after a re-vote and before the first vote of the new round; a change is blocked once anyone has voted, or
while a result is showing. Votes stay hidden until the facilitator reveals them. After a reveal, the facilitator
can start a new round on the same story; earlier votes stay in the history. The facilitator can start, pause, or
reset a countdown; when it ends the room is notified, but the cards are not revealed. Everyone can read the
in-room history of stories and rounds. The facilitator can download a CSV or JSON export, and can close the
room; history and exports stay available after close. Results are kept indefinitely. Observers watch but cannot
vote. The app follows the system light or dark preference, with a System / Light / Dark switch in the header.
The design, data model, hosting estimates, and the chunk list are in [`docs/plan.md`](docs/plan.md).

## Stack

| Piece            | Version (pinned)                                                                          |
| ---------------- | ----------------------------------------------------------------------------------------- |
| .NET SDK         | 10.0.404 (LTS), pinned in `global.json`                                                   |
| Angular          | 22.3.x (`web/`) with the Angular CDK (drag and drop, virtual scroll), Vitest unit tests, ESLint (`angular-eslint`) |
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

## Windows quick start (PowerShell and Podman)

From a fresh clone, in PowerShell at the repository root, with the [prerequisites](#prerequisites-windows)
installed and `podman machine start` done:

```powershell
# 1. Database: a random password goes into the gitignored .env, then SQL Server starts on 127.0.0.1:1433
$pw = 'Aa1' + (-join ((48..57) + (97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ }))
Set-Content -Path .env -Value "MSSQL_SA_PASSWORD=$pw" -Encoding ascii
podman compose up -d                  # wait until `podman ps` says (healthy), about 30 seconds

# 2. Connection string into user secrets (outside the repo), then create the schema
dotnet user-secrets set "ConnectionStrings:PlanningPoker" "Server=127.0.0.1,1433;Database=PlanningPoker;User ID=sa;Password=$pw;TrustServerCertificate=True;Encrypt=True" --project src/PlanningPoker.Api
dotnet tool restore
dotnet ef database update --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api

# 3. Run: API in this terminal, Angular in a second one
dotnet run --project src/PlanningPoker.Api --launch-profile http
cd web; npm ci; npm start             # then open http://localhost:4200
```

Everything listens on `localhost` only. Tear down with `podman compose down -v`,
`dotnet user-secrets clear --project src/PlanningPoker.Api`, and by deleting `.env`. The details, and what to do
when Testcontainers cannot find Podman, are in [Containers with Podman](#containers-with-podman) and
[Database](#database).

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
- Passphrase guesses are rate limited (per client and per room), every `/api` call has a per-client request limit,
  and creating rooms has its own tighter limit. A limited call gets `429` with `Retry-After`. Forwarded
  headers, HTTPS, and health checks are covered in
  [Hardening and production settings](#hardening-and-production-settings).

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
| `POST /api/rooms/{code}/clear-votes`         | Wipe the hidden cards of the current round (facilitator only) | 200     | 401, 403 not the facilitator, 404, 409 nothing to clear, already revealed, no story, closed |
| `PUT /api/rooms/{code}/deck`                 | Change the room's card deck (facilitator only)                | 200     | 400 validation, 401, 403 not the facilitator, 404, 409 votes in / result showing, or closed |
| `POST /api/rooms/{code}/stories`             | Add a pending story (facilitator only)                        | 200     | 400 validation, 401, 403 not the facilitator, 404, 409 closed                               |
| `PATCH /api/rooms/{code}/stories/{id}`       | Edit title and description (facilitator only)                 | 200     | 400 validation, 401, 403, 404, 409 closed                                                   |
| `PUT /api/rooms/{code}/stories/order`        | Put some or all stories in a new order (facilitator only)     | 200     | 400 empty, repeated or unknown ids, 401, 403, 404, 409 closed                               |
| `GET /api/rooms/{code}/stories`              | One page of a tab: `tab`, `offset`, `limit` (any participant) | 200     | 400 bad `tab`, `offset` or `limit`, 401, 404                                                |
| `DELETE /api/rooms/{code}/stories/{id}`      | Delete a story that has no votes (facilitator only)           | 200     | 401, 403, 404, 409 the story has votes (any round), or closed                               |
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
- **Story list:** the facilitator adds, edits, reorders, skips, deletes, and selects the current story. New stories start
  as pending and do not become current until they are selected. Selecting another story is refused while the
  current one has votes that have not been revealed; after a reveal (or a skip), the board can move on. A
  revealed story keeps its `finalEstimate` when you leave it or come back to it. Skipping the current story
  moves the board to the next pending one, if any. Everyone sees the list live (`storiesChanged`).
- **Tabs, counts and paging (redesign chunk 3):** the snapshot and `storiesChanged` carry only the **Active**
  stories (pending, voting, and the story on the board) plus `storyCounts` (`active`, `completed`, `all`).
  Finished stories (revealed or skipped, and not on the board) are read from
  `GET /api/rooms/{code}/stories?tab=active|completed|all&offset=0&limit=50` (limit 1 to 100), which answers
  `{ items, total, offset, limit, counts }` in display order and is never cached. Every story carries
  `voteCount` (cards cast in any round).
- **Reorder:** `PUT .../stories/order` takes any list of the room's stories, once each. They take over the
  places those stories already hold, in the order given, so a tab that shows only some stories can reorder them
  and leave the others where they are. Listing every story still sets the whole order.
- **Delete:** only a story nobody has voted on, in any round, can be deleted; otherwise 409 (skip it to take it
  off the list; its votes stay in the history). Deleting the story on the board promotes the next pending one
  (as Skip does) and clears the countdown.
- **Clear votes:** wipes the cards of the round that is still hidden, in place: the round number stays, the
  round's clock restarts and the countdown is left alone. It is refused once the cards are revealed (use
  Re-vote, which keeps the old cards in the history) and when nobody has voted. Everyone gets `roundReset`
  with the same round number.
- **Vote times:** each story records `roundStartedAt` (when its round opened: it was selected, re-voted, cleared,
  or promoted). A participant's `voteLatencySeconds` is the whole seconds from then to their current card (it
  follows a changed card), or null when they have not voted or the start was not recorded (a round that began
  before migration `AddStoryRoundStartedAt`). `voteCast` carries it too. It says how long, never which card.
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
| `voteCast`               | To the room when someone votes: who, which round and how long it took, never the card     |
| `revealed`               | To the room when the facilitator reveals: every vote and the statistics                   |
| `roundReset`             | To the room on a re-vote or Clear votes: the story, the round number, the round's start   |
| `deckChanged`            | To the room when the facilitator changes the deck: the kind, custom labels, and cards     |
| `storiesChanged`         | To the room when the backlog changes: Active stories, tab counts, current id, result      |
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
the hub), reveal, re-vote, and refresh. An observer never sees cards or the Flip cards / Re-vote buttons. It needs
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
- `E2E_SHOTS_DIR`: also save screenshots (voting flow, history, and both colour themes) to this folder. The
  one-time access-token panel is dismissed before each screenshot, so no token appears in them.

The suite also checks the colour theme (system default, the toggle, persistence, no flash on load) and runs
[axe](https://github.com/dequelabs/axe-core) (WCAG 2.2 A and AA rules) on every screen in both themes.

Playwright starts the API with the per-client rate limits raised (all tests share one client address and create
rooms quickly); an API you already started keeps its own limits, so a long run against it can get `429`.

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

## The room page

The room page (redesign chunk 1, see [docs/redesign-plan.md](docs/redesign-plan.md)) is a card board beside a
status sidebar:

- **Header:** your round avatar and name, and the colour theme control, at the right.
- **Board:** the room name, the story being estimated, and the deck as playing cards (five across, three on a
  phone; the coffee card is a cup icon labelled C). After the flip the cards show how many votes each got.
- **Sidebar (about 310 px, below the board on a phone):** a status banner ("Waiting on N players to vote"), the
  facilitator's button grid (**Reset timer**, **Flip cards** or **Re-vote**, **Clear votes**, **Skip story**), the
  **Players** list (a vote shows "Voted · 12s", how long the card took) with the round clock, and a collapsible **Invite a teammate** panel. A player's dot is green when they are online
  and have voted (or are an observer), red when an online voter has not voted, and grey when offline; the state
  is also written as text, so colour is never the only signal.
- **Settings:** a dialog opened from the room header. The facilitator finds the deck, the round timer (start,
  pause, reset, duration) and the room history, export and Close room there; everyone else gets the history.
- **Stories panel (redesign chunk 2):** tabs **Active** (pending, voting, and the story on the board),
  **Completed** (revealed or skipped) and **All**, each with a count. Rows are one fixed height with an accent bar
  on the current story, and the list scrolls virtually (it is at most seven rows tall, and only the rows in view
  are in the page), so a long backlog stays fast. The facilitator's **+ New** button opens a dialog for a new
  story; **Edit** reuses it. Click a row to choose it, then **Move up / Move down**, **Edit**,
  **Estimate this story** or **Skip**. Rows can also be dragged by their handle, and the handle takes the up and
  down arrow keys. Dragging inside a tab keeps the stories the tab hides in place. Everyone else sees the list,
  the tabs and the accent, read-only.
- **Delete and paging (redesign chunk 3):** **Delete** asks for confirmation and is enabled for a story with no
  votes (a story with votes says to skip it instead). The tab counts come from the server. Active is part of the
  room; **Completed** and **All** load 50 at a time, show "Showing 50 of 120", fetch the next page as the list
  scrolls (or from **Load more**), and reload what is loaded when the list changes. Moving a row there sends only
  the rows it shows.

## Themes and accessibility

- **Theme:** the app follows the browser or OS preference (`prefers-color-scheme`) and reacts live if it changes
  while the choice is **System**. The header has a compact **System / Light / Dark** switch (a labelled group of icon buttons
  with `aria-pressed`, `aria-label` and a tooltip). An explicit choice is remembered in `localStorage` under `pp-theme` (only the word
  `light` or `dark`; choosing System removes the key). Nothing else, and never a token, goes in browser storage.
- **No flash:** `web/public/theme-init.js` is a small same-origin script in `index.html` that sets
  `data-theme` on `<html>` before Angular starts. It is a file rather than inline code so the Content Security
  Policy can stay `script-src 'self'`; for the same reason production builds do not inline critical CSS.
- **Contrast:** both palettes are CSS custom properties in `web/src/styles.css`. Text is at least 4.5:1 and
  control borders, status dots, and focus rings are at least 3:1, checked by the Playwright tests (axe plus a
  check of the palette values) in both themes.
- **Keyboard and screen readers:** every control is reachable and operable by keyboard with a visible focus
  ring, form fields have labels and described errors, there is a skip link, and the page moves focus to the main
  content after a route change. Vote reveals, joins, and timer expiry are announced through polite live regions,
  and errors use `role="alert"`.

## Hardening and production settings

All settings are in the `Security` configuration section (environment variables use `__`, for example
`Security__RequireHttps`). The defaults suit local development; `appsettings.Production.json` switches on the
production ones.

| Setting                                    | Default | Meaning                                                                                                  |
| ------------------------------------------ | ------- | -------------------------------------------------------------------------------------------------------- |
| `Security:RequireHttps`                    | `false` | Redirect HTTP to HTTPS (308), send HSTS (180 days), and always mark cookies `Secure`. `true` in Production |
| `Security:HttpsPort`                       | `443`   | Port used in the redirect                                                                                |
| `Security:ForwardedHeaders:Enabled`        | `false` | Trust `X-Forwarded-For` and `X-Forwarded-Proto` from a reverse proxy. `true` in Production               |
| `Security:ForwardedHeaders:AllowAnyProxy`  | `false` | Trust those headers from any sender. `true` in Production (App Service); keep the app reachable only through its front end |
| `Security:ForwardedHeaders:KnownProxies`   | none    | Instead of any proxy: trusted proxy IP addresses (array)                                                 |
| `Security:ForwardedHeaders:KnownNetworks`  | none    | Instead of any proxy: trusted CIDR ranges, for example `10.0.0.0/8` (array)                              |
| `Security:RateLimits:Enabled`               | `true`  | Master switch for all rate limits                                                                        |
| `Security:RateLimits:RequestsPerMinute`     | `600`   | All `/api` calls per client (health checks are exempt)                                                   |
| `Security:RateLimits:CreateRoomsPerMinute`  | `20`    | `POST /api/rooms` per client                                                                             |
| `Security:RateLimits:PassphraseFailuresPerClient` | `5` | Wrong passphrases per client and room before that client is locked out                                  |
| `Security:RateLimits:PassphraseFailuresPerRoom`   | `100` | Wrong passphrases per room (all clients) before guessing is paused                                |
| `Security:RateLimits:PassphraseWindowMinutes`     | `15`  | Lock-out window; a correct passphrase clears that client's count                                  |
| `AllowedHosts`                             | `localhost` | **Set this in production** to the site's host name; the app warns at startup if it is left alone   |

Notes:

- **Client address:** limits are per client IP. Behind a proxy they only work if forwarded headers are enabled
  and trusted, otherwise every user looks like the proxy. The app logs a warning at startup when
  `RequireHttps` is on without forwarded headers, or when `AllowAnyProxy` is in use.
- **Rate limits are in memory** and per instance. That matches the single-instance design (see
  [Live updates](#live-updates-signalr)).
- **Health checks:** `GET /api/health` is liveness (no database; `{"status":"ok"}`). `GET /api/health/ready`
  is readiness: it checks that the database answers within 5 seconds and returns `200 {"status":"ok"}` or
  `503 {"status":"unavailable"}`. Neither leaks details, both are `no-store`, both skip rate limits and the
  HTTPS redirect (so a platform probe over HTTP works).
- **Security headers:** `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a restrictive
  `Permissions-Policy`, and a Content Security Policy (`default-src 'self'; script-src 'self'; ...;
  frame-ancestors 'none'` for the app, `default-src 'none'` for `/api`).
- **Logging:** Production writes one JSON object per line to the console. Request logs hold only the method,
  route template, status, and duration: no query strings, headers, cookies, bodies, tokens, token hashes, or
  passphrases (a test checks this). Health probes log at `Debug`.
- **One-folder build:** `dotnet publish src/PlanningPoker.Api -c Release -p:BuildWeb=true -o publish` also
  runs the Angular production build and puts it in `publish/wwwroot`. The API then serves the app, deep links
  such as `/r/ABC234` fall back to `index.html`, `index.html` is never cached and hashed assets are cached for a
  year. Without `-p:BuildWeb=true` only the API is published.

## Deploying to Azure (App Service and Azure SQL)

This is a guide for a first deployment; nothing in the repository deploys for you and no secret belongs in it.
The target is one **Linux App Service** (B1 or better, .NET 10) plus **Azure SQL Database**, as costed in
[`docs/plan.md`](docs/plan.md). Replace the `<placeholders>`.

**Important:** run exactly **one instance**. SignalR groups, presence, timers, and rate limits live in process
memory; scaling out needs a backplane first.

1. **Resources.** Create a resource group, an Azure SQL server and database, and an App Service plan (Linux) with
   a web app on the .NET 10 runtime. On the SQL server, set a Microsoft Entra admin and allow Azure services (or
   use a private endpoint).
2. **Identity, no password.** Turn on the web app's **system-assigned managed identity**, then, connected as the
   Entra admin, grant it table access only (not schema changes):

   ```sql
   CREATE USER [<web-app-name>] FROM EXTERNAL PROVIDER;
   ALTER ROLE db_datareader ADD MEMBER [<web-app-name>];
   ALTER ROLE db_datawriter ADD MEMBER [<web-app-name>];
   ```

3. **App settings** (Configuration > Application settings; these are environment variables and are not stored
   in the repository):

   | Name                              | Value                                                                                                                    |
   | --------------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
   | `ConnectionStrings__PlanningPoker` | `Server=tcp:<server>.database.windows.net,1433;Database=<database>;Authentication=Active Directory Managed Identity;Encrypt=True;` (for a user-assigned identity add `User Id=<identity-client-id>;`) |
   | `AllowedHosts`                    | `<web-app-name>.azurewebsites.net` (and your custom domain, separated by `;`)                                            |
   | `ASPNETCORE_ENVIRONMENT`          | `Production` (the App Service default; it turns on HTTPS, forwarded headers, and JSON logs)                              |

   With the managed identity there is no password to store. If you must use a SQL login, keep the whole
   connection string in **Key Vault** and set the app setting to a Key Vault reference
   (`@Microsoft.KeyVault(SecretUri=...)`) with the identity allowed to read secrets. Optional tuning uses the
   `Security__...` names from the [table above](#hardening-and-production-settings).
4. **Web app settings.** Turn **Web sockets** on (SignalR), **Always On** on (B1 and up), **HTTPS Only** on, and
   the minimum TLS version to 1.2. Set the **health check path** to `/api/health` (liveness). Prefer that to
   `/api/health/ready`: a short database outage should not make the platform restart the app. Use
   `/api/health/ready` for an availability test or alert instead. Keep the instance count at 1.
5. **Create the schema.** The app never migrates the database itself. From a machine where you are signed in
   as the Entra admin (`az login`), run one of:

   ```powershell
   # an idempotent script to review and run (sqlcmd, Azure Data Studio, or the portal query editor)
   dotnet ef migrations script --idempotent --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api --output migrate.sql

   # or a self-contained bundle that applies them directly; the connection string comes from your shell
   dotnet ef migrations bundle --project src/PlanningPoker.Infrastructure --startup-project src/PlanningPoker.Api --output efbundle.exe
   .\efbundle.exe --connection "Server=tcp:<server>.database.windows.net,1433;Database=<database>;Authentication=Active Directory Default;Encrypt=True;"
   ```

   Run it again after every release that adds a migration, before sending traffic to the new build.
6. **Publish and deploy.**

   ```powershell
   dotnet publish src/PlanningPoker.Api -c Release -p:BuildWeb=true -o publish
   Compress-Archive -Path publish\* -DestinationPath publish.zip -Force
   az webapp deploy --resource-group <group> --name <web-app-name> --src-path publish.zip --type zip
   ```

7. **Check.** Open `https://<web-app-name>.azurewebsites.net/api/health/ready` (expect `{"status":"ok"}`), then
   create a room and join it from a second browser. Look at **Log stream** for the JSON logs: startup warnings
   name any setting still missing (`AllowedHosts`, `RequireHttps`, forwarded headers).

For a custom domain, add the domain and a managed certificate in App Service and put the host name in
`AllowedHosts`. To tighten trust in forwarded headers, replace `AllowAnyProxy` with `KnownNetworks`.

## Layout

```text
docs/plan.md                        design and chunk plan
global.json                         pins the .NET SDK
Directory.Build.props               warnings-as-errors, nullable, analyzers (all .NET projects)
Directory.Packages.props            central NuGet package versions
.editorconfig / .gitattributes      code style and line endings (LF; .sln stays CRLF)
compose.yaml                         local SQL Server 2025 (loopback only; Podman or Docker)
src/PlanningPoker.Api               ASP.NET Core API: rooms (Rooms/), voting (Voting/), the SignalR hub (Realtime/), hosting hardening and health (Hosting/)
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
web/src/app/story-list              stories panel: tabs, paged virtual list, drag and Move buttons, skip, delete, select current
web/src/app/story-dialog            the New / Edit story dialog
web/src/app/modal                   the directive that makes a native <dialog> modal (Settings and story dialogs)
web/src/app/round-timer             room countdown: start, pause, reset; expiry notice only
web/src/app/room-history            in-room history, CSV/JSON download, and close-room
web/src/app/theme                   theme service (System / Light / Dark) and the header toggle
web/public/theme-init.js            sets the theme before Angular starts (no flash)
web/src/app/rooms                   API client, models, error mapping, in-memory session store,
                                    SignalR wrapper (room-hub) and live room state (room-live)
web/e2e, web/playwright.config.ts   Playwright browser tests
```

## Continuous integration

**CI is pending.** The GitHub Actions workflow is written but is **not in this repository**, because the token
used to push here lacks the `workflow` scope, and a workflow file cannot be pushed without it. It runs three
jobs: .NET (restore, build with warnings as errors, `dotnet format --verify-no-changes`, tests), Angular (lint
with no warnings, Prettier, Vitest, production build), and the Playwright suite against a SQL Server service
container with the migrations applied. Until it is added as `.github/workflows/ci.yml`, run the commands in
[Build, lint, and test](#build-lint-and-test) and [End-to-end tests](#end-to-end-tests) yourself before pushing.
