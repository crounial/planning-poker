# GitHub sign-in and GitHub-issue stories: plan

Status: **proposal, not approved. No product code until crowndog approves** (and answers or accepts the defaults in
"Open questions"). Written on 4 December 2026 on top of `cfe61ac`.

The request, verbatim from crowndog:

> Users will log in with their github account. The stories will be github issues with the title as a clickable
> link directly to the specific github issue. Adding a story should be as easy as pasting in a link to the github
> issue and the issue body should be shown to everyone below the title for easy reference.

This plan changes three things at once, in this order: **who people are** (GitHub accounts instead of anonymous
display names), **what a story is** (a GitHub issue, kept as a cached copy), and **what the board shows** (the
issue body, rendered safely, under a title that links to GitHub). Each is its own chunk series below so the app
stays working after every push.

How facts here were checked: every GitHub and Microsoft statement below was read from the official docs
(docs.github.com, learn.microsoft.com, angular.dev) or the NuGet and Azure price APIs on 4 December 2026; sources
are listed in the last section. Anything not confirmed in an official doc is marked **(verify in spike)**: it is
a belief to test against a captured real response in chunk G1 or G4, not a fact. A few image-URL facts come from
community posts rather than official docs and are flagged as such.

---

## 1. Summary of recommendations

| Topic | Recommendation (default) |
| --- | --- |
| App type | **GitHub App**, using its *user access token* (OAuth web flow) for sign-in and for reading issues. Not an OAuth App. |
| Permissions | Repository: **Issues: read-only** (Metadata: read is implicit). Nothing else. No write permission in v1. |
| Tokens | Expiring user tokens (8 h) with refresh tokens (6 months), stored **server-side, encrypted**, never in the browser. |
| ASP.NET Core | Cookie session + the **built-in `AddOAuth`** handler pointed at GitHub, `UsePkce = true`. No new auth package. |
| Secrets | Client secret in **user-secrets** locally and **App Service setting backed by a Key Vault reference** in Azure. Never committed. |
| Anonymous rooms and facilitator token | **Replaced.** Sign-in with GitHub is required to create or join. Facilitator is the room creator's GitHub user. |
| Name and avatar | From GitHub (`name`, else `login`; `avatar_url`), shown in the header and the Players list. |
| Story model | New columns for repo id, owner, repo, issue number, state, cached sanitized body, ETag. Reuse the existing `ExternalKey` and `ExternalUrl`. **Free-text stories stay** as a second tab in "+ New". |
| Adding stories | Paste a link (several accepted formats), or **many links at once** (up to 50, one per line), with a per-link result. Duplicates in a room are refused. |
| Whose token fetches | The **facilitator's** user token adds and refreshes. Viewers' own tokens are used only to check they may read a private issue. |
| Private-repo privacy | Titles are visible to the whole room (needed to estimate). **Bodies are shown only to people who can read the issue on GitHub** (public repo, or a successful per-viewer check). Bodies are never broadcast over SignalR. |
| Rendering | GitHub-rendered HTML (`application/vnd.github.html+json`), re-sanitized on the server, displayed in a scrollable, collapsible region under the title. Title is an external link with `rel="noopener noreferrer"`. |
| Images | A same-origin **image proxy** (CSP stays `img-src 'self' data:` plus the GitHub avatar host), because private-repo image URLs in rendered HTML are short-lived. |
| Freshness | "Refresh from GitHub" button plus an automatic conditional refresh when a story is selected for voting. **Webhooks off** (they need a public endpoint; Azure only, optional chunk). |
| Write-back of the estimate | **Optional, default off, needs approval**; requires Issues *write*, which every installation must re-approve. |
| Cost | No new paid Azure service. Key Vault secret reads are about $0.03 per 10,000 operations. |

---

## 2. Authentication

### 2.1 GitHub App or OAuth App

Facts from the official docs ("Differences between GitHub Apps and OAuth apps", "Scopes for OAuth apps",
"Generating a user access token for a GitHub App"):

| | GitHub App (user access token) | OAuth App |
| --- | --- | --- |
| Access to issues | Permission **Issues** (read or write), nothing else needed | Scope **`repo`** is required for issues, which "grants full access to public and private repositories including read and write access to code..." |
| Public-only option | No install needed to read public data: "they do have implicit permissions to read public resources when acting on behalf of a user" | `public_repo` or no scope (public read-only) |
| Repository control | Account owners choose which repositories the app is **installed** on; a user token reaches only what *both* the user and the app can access | Token reaches everything the user can reach, limited by scope |
| Token lifetime | Expiring by default: **access token 8 hours, refresh token 6 months**; refreshing makes the old pair stop working | Long-lived by default; expiring is an opt-in |
| Rate limit of a user token | The user's own **5,000 requests/hour**, shared with all that user's tokens | Same |
| Callback URLs | Up to **10**; wildcard matching is configurable | Wildcard matching is on for apps created before 3 Aug 2026; `redirect_uri` must match |
| Webhooks | Built in, app-level (optional) | Per repository, extra scope |
| Sign-in | Supported ("Sign in with GitHub" is a listed GitHub App use case) | Supported |

**Recommendation: GitHub App.** The deciding facts: an OAuth App can only read private issues by holding `repo`,
which is read and write on all code the user can reach; a GitHub App asks for Issues read-only on repositories
the owner chose, and GitHub says apps are preferred ("fine-grained permissions, give more control over which
repositories the app can access, and use short-lived tokens"). A leaked token or secret then exposes issue text
only, for installed repositories only.

Consequences the team must understand (these are the operational gotchas, so they are repeated in the README
when the feature lands):

1. **Private or organisation repositories need the app installed** on that organisation or account, with those
   repositories selected. "The app can only access resources in an account where it is installed." A user can
   *sign in* without the app being installed anywhere. Public issues work for any signed-in user with no
   install.
2. **Visibility of the registration.** "Where can this GitHub App be installed?" is *Only on this account* or
   *Any account*. A private app "can only be installed on the account that owns the app. Only members of the
   organization that owns it can authorize it." So an org-owned private app restricts sign-in to that org's
   members (tighter, simple), while a public registration lets any team install it and any GitHub user sign in.
   Default below: public registration (see Q2).
3. **SAML SSO organisations:** users must start an active SAML session before authorising, otherwise org
   resources are invisible. The UI error for a 404 must mention this.
4. The user access token is the *intersection* of user and app access, which is exactly the property we want:
   the facilitator can only add what the facilitator can read.

Not recommended: personal access tokens (GitHub: never use a PAT or password to authenticate an app) and
installation tokens for user-driven reads (GitHub: if the app acts for a user "it should always use a user access
token instead of an installation access token", otherwise it may let a user see what they should not).

### 2.2 ASP.NET Core flow

- **Schemes.** Default scheme `Cookie` (the app's own session), challenge scheme `GitHub`.
  `builder.Services.AddAuthentication(...).AddCookie(...).AddOAuth("GitHub", ...)`. The existing
  `ParticipantTokenHandler` stays until chunk G2 removes it.
- **Built-in handler, not a package.** The Microsoft docs list third-party packages for other providers
  (AspNet.Security.OAuth.Providers, OpenIddict). `AspNet.Security.OAuth.GitHub` 10.1.0 (8 Nov 2026, targets
  .NET 10) exists, but its own README now says "developers are encouraged to use the OpenIddict client for new
  applications". GitHub's endpoints are three URLs and one JSON call, so the built-in `AddOAuth` is enough and
  adds no dependency. Alternative is Q11.
  - `AuthorizationEndpoint = https://github.com/login/oauth/authorize`
  - `TokenEndpoint = https://github.com/login/oauth/access_token`
  - `UserInformationEndpoint = https://api.github.com/user`
  - **`UsePkce = true`.** Microsoft documents the default as `false`; GitHub says PKCE is "strongly recommended"
    and only `S256` is supported (ASP.NET Core's handler sends S256).
  - `CallbackPath = /api/auth/github/callback`
  - No `Scope` entries: GitHub Apps do not take scopes (the only supported value is `offline_access`, which
    forces expiring tokens; it is not needed when the app has "Expire user authorization tokens" on).
  - `SaveTokens = false`. Tokens go to our encrypted table (2.3), not into the cookie.
  - `OnCreatingTicket`: call `GET /user` (works with a scope-less token; it returns the public user response with
    `id`, `login`, `name`, `avatar_url`), upsert the `User` row **by the numeric `id`** (GitHub: "never use
    identifiers that can change over time, including user handles... or email addresses"), store the token pair,
    and issue the cookie with claims `sub` (our user id), nothing sensitive.
  - No email is requested (no account permission), so no email is stored.
- **Endpoints (all under `/api/auth`):**
  - `GET /github/login?returnUrl=/r/ABC234`: challenge. `returnUrl` must be a local path (rejects `//`, `\`,
    schemes); this is the open-redirect check. A plain link navigation, so the CSP `form-action 'self'` does not
    interfere with the redirect to github.com.
  - `GET /github/callback`: handled by the handler.
  - `GET /me`: `{ id, login, name, avatarUrl, githubStatus }` (`githubStatus` = `ok | needsReconnect`).
  - `POST /logout`: delete cookie; delete stored tokens; best-effort revoke at GitHub
    (`DELETE /applications/{client_id}/token`, the documented revoke endpoint; confirm it works in the spike).
    Logout does not remove the user's authorisation of the app; that stays in their GitHub settings.
- **Cookie session.** `HttpOnly`, `Secure` (always in Azure; the repo already has the `RequireHttps` setting),
  `SameSite=Lax` (the OAuth callback is a top-level GET, which Lax allows), sliding 7 days, absolute 30 days.
  Name `pp_session`. The per-room `pp_<code>` participant cookies are removed in G2.
- **CSRF.** The API takes JSON with a cookie, so unsafe methods need a CSRF defence beyond SameSite: ASP.NET Core
  antiforgery with the double-submit pattern Angular supports natively (`XSRF-TOKEN` cookie, `X-XSRF-TOKEN`
  header). Applies to every POST, PUT and DELETE; the hub is a same-origin WebSocket with the cookie.
- **SignalR.** The hub currently authenticates by participant token on the connection. It moves to the cookie
  principal; the participant is resolved from `(userId, roomCode)` on connect.
- **Behind App Service.** TLS is terminated before the app. Microsoft: losing the secure scheme "results in the app
  generating incorrect insecure redirect URLs" in external-login flows, so forwarded headers must be on. The repo
  already has `UsePlanningPokerForwardedHeaders` and a `ForwardedHeaders` section in `appsettings.Production.json`;
  G1 adds a test that the generated `redirect_uri` is `https` when `X-Forwarded-Proto: https` arrives.
- **Dev through the Angular proxy.** `web/proxy.conf.json` forwards `/api` to `localhost:5080` without rewriting
  the host, so the browser-visible callback is `http://localhost:4200/api/auth/github/callback`. **(verify in
  spike)** that the generated `redirect_uri` uses `:4200`; if not, set `redirect_uri` explicitly from config.

### 2.3 Tokens: expiry, refresh, storage

Docs: the user access token starts `ghu_`, expires in 28,800 s; the refresh token starts `ghr_`, expires in
15,897,600 s; "once you use a refresh token, that refresh token and the old user access token will no longer
work"; a revoked or expired refresh returns `bad_refresh_token`; a revoked authorisation makes API calls return
`401 Bad credentials`.

- **Table `GitHubCredentials`** (one row per user): `UserId` (PK, FK), `AccessTokenCipher`,
  `AccessTokenExpiresAt`, `RefreshTokenCipher`, `RefreshTokenExpiresAt`, `Status` (`Ok | NeedsReconnect`),
  `UpdatedAt`, `RowVersion`. Ciphertext from ASP.NET Core Data Protection with a dedicated purpose string.
  GitHub's own advice: encrypt tokens on the back end and keep refresh tokens "in a separate place from active
  access tokens"; same table but separate encrypted columns, readable only by the credentials service.
- **Refresh policy.** Before each GitHub call, if the access token expires within 5 minutes, refresh. Because a
  refresh token is single-use, concurrent refreshes would destroy the pair, so refreshing is **single-flight per
  user** (an in-process lock keyed by user id plus `RowVersion` optimistic concurrency; the app is single
  instance, as `docs/plan.md` decided). `POST https://github.com/login/oauth/access_token` with `client_id`,
  `client_secret`, `grant_type=refresh_token`, `refresh_token`. On `bad_refresh_token` or `401`: set
  `NeedsReconnect`; the UI shows "Reconnect GitHub" (a normal login redirect).
- **Data Protection keys must survive restarts, or every stored token and cookie is lost.** Microsoft: on Azure
  App Service keys are persisted under `%HOME%\ASP.NET\DataProtection-Keys`, "keys aren't protected at rest", and
  each deployment slot has its own key ring (a slot swap can sign users out). Recommendation: persist the key
  ring in the existing SQL database (`Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`, version-pinned
  centrally with the other 10.0.x packages) and, as an optional later hardening, wrap it with a Key Vault key.
  Locally the default file location is fine. Q18.
- Never log tokens, `Authorization` headers, or the OAuth `code` and `state` query values (G1 test checks the
  request-logging middleware).

### 2.4 Secrets and callback URLs

- **Two separate GitHub App registrations**: *dev* (callbacks for localhost) and *prod* (callbacks for Azure).
  A leaked dev secret then cannot sign anyone into production, and production never needs `localhost` callbacks.
- **Configuration keys** (non-secret defaults in `appsettings.json` are empty): `GitHub:ClientId`,
  `GitHub:ClientSecret`, plus (tests only) `GitHub:AuthorizeEndpoint`, `GitHub:TokenEndpoint`, `GitHub:ApiBaseUrl`.
- **Local:** `dotnet user-secrets set "GitHub:ClientId" ...` and `"GitHub:ClientSecret"` on the API project (same
  mechanism as the connection string). README gets the commands with placeholders only. `.env.example` is not
  touched (the secret never goes in `.env`, which is for the database).
- **Azure:** App Service application settings `GitHub__ClientId` and `GitHub__ClientSecret`. Microsoft's
  recommendation for production secrets is Key Vault, via a reference such as
  `@Microsoft.KeyVault(VaultName=<vault>;SecretName=<secret>)` with the app's managed identity holding the
  *Key Vault Secrets User* role. If a reference fails to resolve, the literal reference text is used as the value,
  so a startup check (`CheckProductionSettings`, already present) must fail when the client secret is empty or
  starts with `@Microsoft.KeyVault(`.
- **Callback URLs to register** (GitHub allows up to 10; leave wildcard matching **off**; GitHub warns it lets an
  attacker send codes to any subdomain or subdirectory; fragments in callback URLs stop being accepted on
  1 Feb 2027, so none are used):
  - dev app: `http://localhost:4200/api/auth/github/callback` (through the Angular proxy) and
    `http://localhost:5080/api/auth/github/callback` (API directly). GitHub's OAuth docs recommend the loopback
    literal `127.0.0.1` over `localhost`; if `localhost` is rejected in the spike, switch to `127.0.0.1`.
  - prod app: `https://<app-name>.azurewebsites.net/api/auth/github/callback`, and the custom domain's equivalent
    when one exists.
- **Webhook "Active" unchecked** on both registrations unless the optional webhook chunk is approved.
- **No tunnels, ever, from the box.** GitHub redirects the *user's browser* to the callback, so a real sign-in
  needs a browser on the user's own machine, `localhost` works there, and nothing is exposed. The box has no
  browser and holds no real secret, so **every automated test uses a fake GitHub (section 8)** and a real
  end-to-end sign-in is a manual check by crowndog (section 13).

---

## 3. Identity in rooms

### 3.1 What happens to anonymous rooms and the facilitator token

Options:

- **A. Replace (recommended).** Sign-in is required to create or join. The facilitator token, the per-room
  participant cookie, the "save your token" panel, the `Authorization: Bearer <token>` path and the anonymous
  join form are removed. One identity path, one test matrix, and facilitator recovery on a new browser comes
  free (sign in again).
- **B. Keep as an option** (anonymous join for people without GitHub accounts). Rejected as a default: issue
  fetching, private-issue checks and name/avatar all assume an identity; every feature would need a second branch;
  the facilitator token would have to keep working beside cookies and CSRF.

Nothing is deployed yet (`docs/plan.md`: "No deploy until you ask"), so there is no production data to migrate.
Q17 asks crowndog to confirm; the default is that local development databases are throwaway.

**Staged so nothing breaks mid-way:** G1 adds sign-in beside the existing token flow (both work); G2 and G3 switch
rooms to identity and delete the token path together.

### 3.2 Model changes (EF Core migration in G1 and G2)

```text
User               Id (guid), GitHubUserId (bigint, unique), Login, Name?, AvatarUrl,
                   CreatedAt, LastLoginAt
GitHubCredentials  UserId (PK/FK), cipher columns, expiries, Status, UpdatedAt, RowVersion   (see 2.3)
Room               + CreatedByUserId (FK User, nullable only for legacy rows)
Participant        + UserId (FK User, nullable only for legacy rows)
                   unique (RoomId, UserId) where UserId is not null
                   TokenHash becomes nullable, then is dropped in the cleanup migration
```

- **Facilitator** = the participant whose `UserId == Room.CreatedByUserId`; role `Facilitator` is set when the room
  is created and is not choosable on join. Authorisation checks keep using `Participant.Role`, so the existing
  permission code and tests change very little. A second facilitator or a hand-over is *not* in this plan
  (Q4, default: later).
- **Join** is `POST /api/rooms/{code}/join` by a signed-in user with `{ role: Voter | Observer, passphrase? }`.
  The display-name field disappears. Joining again resumes the same participant (unique `(RoomId, UserId)`),
  replacing today's "voting from a second browser needs the token".
- **Display name and avatar.** `DisplayName` is refreshed from GitHub at each sign-in: `name` if set, else `login`.
  `ParticipantInfo` and `YouInfo` gain `login` and `avatarUrl`; the header shows avatar plus name (it already
  shows an avatar letter), and the Players list shows the avatar with the name, `login` in a tooltip and
  `aria-label`, so two people called "Alex" are distinguishable. Q5: no manual name override.
- **Avatar images** come from GitHub's avatar host; CSP `img-src` gains exactly that host **(verify in spike which
  host `avatar_url` uses; expected `avatars.githubusercontent.com`)**. Alternative: proxy avatars through the
  same-origin image endpoint from G7; the default is the single allowlisted host.
- **History and export** keep working: votes already point at participants; exports gain GitHub login. The
  existing `DisplayName` stays on the participant row as a snapshot for history.
- **Legacy rows** (rooms and participants created before G2): the migration keeps them, `UserId` and
  `CreatedByUserId` stay null, and such rooms answer "This room was created before sign-in with GitHub and is
  archived" (no one can authenticate as a legacy participant). Data stays in the database for manual inspection,
  consistent with the "keep indefinitely" decision.
- **Retention** (indefinite, decided earlier) applies to users, rooms, votes and cached issue text. Tokens are the
  exception: they are deleted on logout and when marked `NeedsReconnect` for 180 days. A "delete my data" action
  is listed as a follow-up (GitHub's best practices recommend a self-service deletion path for public apps).
- **Optional later:** a "My rooms" list on the landing page (rooms I created or joined). Not in scope; it is the
  natural next feature once identity exists.

---

## 4. Stories become GitHub issues

### 4.1 Story model

The `Story` entity already has `Description`, `ExternalKey` (100) and `ExternalUrl` (2048), unused so far. Plan:

```text
Story  (existing)  Title, Description, ExternalKey, ExternalUrl, Status, SortOrder, ...
       (new)       Source            Manual | GitHubIssue                      (default Manual)
                   GitHubRepoId      bigint?    stable repo id (slugs change on rename/transfer)
                   GitHubOwner       nvarchar(39)?   current slug, display only
                   GitHubRepo        nvarchar(100)?
                   IssueNumber       int?
                   IssueKind         Issue | PullRequest
                   IssueState        Open | Closed
                   IsPrivateRepo     bit
                   BodyHtml          nvarchar(max)?   sanitized, capped at 256 KB (Q19)
                   BodyTruncated     bit
                   BodyVersion       int              bumps when the body changes (client cache key)
                   IssueEtag         nvarchar(200)?
                   IssueUpdatedAt    datetimeoffset?  from GitHub
                   FetchedAt         datetimeoffset?
                   FetchedByUserId   guid?
                   FetchStatus       Ok | NotFound | Gone | NoAccess | Error   (+ message)
       unique index (RoomId, GitHubRepoId, IssueNumber) where Source = GitHubIssue   -> duplicate detection
```

- `ExternalKey` = `owner/repo#123`, `ExternalUrl` = GitHub's own `html_url` from the response (GitHub: don't build
  or parse URLs yourself; use `html_url` and `number`). `Title` is the issue title, refreshed on refresh.
- Store **sanitized HTML only**, not the raw markdown (smaller, and exactly what is displayed). Raw markdown is
  re-fetchable.
- The body is **not** part of `RoomSnapshot` or any SignalR payload. `StoryInfo` gains `source`, `externalKey`,
  `externalUrl`, `issueState`, `issueKind`, `isPrivateRepo`, `hasBody`, `bodyVersion`, `fetchStatus`. The body is
  loaded with `GET /api/rooms/{code}/stories/{id}/body` (authorised per viewer, section 5.3; `ETag` is
  `bodyVersion`).
- Pull requests: GitHub's issues endpoints return PRs too (marked by a `pull_request` key). Accepting `/pull/N`
  links is useful and free; shown with a "PR" chip (Q7).

### 4.2 Paste-a-link flow

**One link.** "+ New" opens the existing dialog with two tabs: **GitHub issues** (default) and **Text only**
(today's free-text form, kept so stories without an issue still work, Q6). The GitHub tab is a single textarea:
paste, press Enter or the Add button, done. A single pasted link needs no title typing.

**Accepted forms** (parsed by one pure function used by the client for instant feedback and by the server as the
authority):

| Input | Result |
| --- | --- |
| `https://github.com/{owner}/{repo}/issues/{n}` | issue |
| the same with `#issuecomment-...`, `?query`, trailing `/`, `www.`, or no scheme (`github.com/...`) | same issue, extras ignored |
| `https://github.com/{owner}/{repo}/pull/{n}` (also `/files`, `/commits` tails) | pull request, same as an issue |
| `{owner}/{repo}#{n}` | issue |
| `#{n}` or `{n}` | issue in the room's **default repository** if one is set (G6; otherwise an error) |
| any other host (including `api.github.com`, lookalikes, GitHub Enterprise Server) | rejected: "Only github.com issue links are supported" (Q8) |

- **Never fetch a user-supplied URL.** The server extracts `owner`, `repo`, `number` with strict patterns (owner:
  `^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$`; repo: `^[A-Za-z0-9._-]{1,100}$`, not `.` or `..`; number: positive int32)
  and builds `https://api.github.com/repos/{owner}/{repo}/issues/{n}` itself. That removes SSRF and path
  injection by construction.
- **Validation order** (single add, facilitator only, room open): parse, check room limits (max 500 stories per
  room), check duplicate by `(owner, repo, number)` before any network call (case-insensitive slug match; the
  unique index on repo id is the final guard after fetch), fetch, store, broadcast `storiesChanged`.
- **Duplicates:** refused with "Already in this room as story N" and a button to select that story. The same issue
  in two *different* rooms is fine.
- **Errors, in plain words:** not found *or no access* (GitHub returns 404 for private resources you cannot see,
  so the two are indistinguishable: the message names both causes and mentions installing the app and SAML);
  `410` deleted or issues disabled; `301` moved (follow it, record the new slug); rate limited (show the reset
  time from `x-ratelimit-reset`); GitHub unavailable; token needs reconnect.

**Bulk paste (20 to 30 stories per session).** Same textarea; the parser splits on newlines, spaces and commas,
tolerates bullets and markdown links (`- [Title](url)` yields the URL), de-duplicates within the paste, keeps the
**pasted order** as the story order, and accepts **up to 50 links per request** (Q15; above the 20 to 30 asked
for, far below any GitHub limit). Behaviour:

- Preview step (client-side parse only): "27 links found, 2 not recognised, 1 duplicate" before anything is sent.
- `POST /api/rooms/{code}/stories/github` with `{ links: string[] }` returns per link `{ input, status: Added |
  Duplicate | Invalid | NotFound | NoAccess | RateLimited | Error, storyId?, message? }`. **Partial success is
  normal**: added ones are kept, failed ones are listed with a "Retry failed" button.
- The server fetches **serially** (GitHub's best practices say to avoid concurrent requests to stay under
  secondary limits), roughly 150 to 300 ms each (an estimate), so 30 links take about 5 to 9 seconds. The board
  updates through the normal `storiesChanged` event as each story lands, so the list fills while the dialog shows
  progress.
- Cost per bulk add: one REST call per link against the facilitator's 5,000 per hour. A GraphQL variant (one
  query with 30 aliased issues) is a possible optimisation if the limit ever matters; not planned.
- The request also counts toward the app's own per-user rate limit (`Security:RateLimits`) so it cannot be used to
  hammer GitHub.

**Reordering, deleting, skipping, Clear votes** are unchanged; Delete still requires "no votes". Deleting an issue
story removes the cached body.

---

## 5. Fetching issues

### 5.1 Whose token, and what it means

The API call for an add or refresh uses **the acting facilitator's user access token**. It can read exactly the
issues that facilitator can read **and** the app is installed for (or any public issue). Request shape (the API
version value is the one the current docs show; **verify** it when implementing):

```http
GET https://api.github.com/repos/{owner}/{repo}/issues/{number}
Authorization: Bearer <facilitator user token>
Accept: application/vnd.github.html+json
X-GitHub-Api-Version: 2026-03-10
User-Agent: planning-poker
If-None-Match: <stored etag>        (on refresh)
```

- Docs: the `html+json` media type "returns HTML rendered from the body's markdown. Response will include
  `body_html`"; `full+json` returns `body`, `body_text`, `body_html`. Chosen: **`html+json`** (smaller than full).
  **(verify in spike)** which other fields come with it (`title`, `number`, `html_url`, `state`, `pull_request`,
  `updated_at`, `repository`) and whether `private` can be read from the issue payload; if not, one extra
  `GET /repos/{owner}/{repo}` (cached per repo id) supplies `private`.
- Required permission for this endpoint (docs table "Permissions required for GitHub Apps"): **Issues: read**.
- Status handling is the one documented for "Get an issue": `301` transferred (follow, update slug), `304` not
  modified, `404` not found or no access, `410` gone. `403`/`429` with `x-ratelimit-remaining: 0` or `retry-after`
  are rate limits.
- `FetchedByUserId` is recorded for audit, so a story fetched by someone who has since left is still
  understandable.
- **Facilitator-only authority is deliberate:** viewers never trigger a fetch of a *new* issue, so a voter cannot
  make the server read arbitrary issues with someone else's token.

### 5.2 Rate limits, ETags, refresh versus webhooks

Facts (docs "Rate limits for the REST API", "Best practices for using the REST API"):

- A user access token shares the user's **5,000 requests per hour** with everything else that user does through
  any app or PAT. (Enterprise Cloud org-owned apps get 15,000; not assumed.)
- Secondary limits: no more than **100 concurrent requests**; **900 points per minute** per REST endpoint (most
  GETs cost 1 point, writes 5); content creation is limited to about 80 per minute and 500 per hour. Honour
  `retry-after`, then `x-ratelimit-reset`, otherwise wait at least a minute.
- **Conditional requests:** a `304 Not Modified` response "does not count against your primary rate limit" when
  sent with proper authorisation. Every refresh therefore sends `If-None-Match` with the stored ETag, so an
  unchanged issue costs nothing.
- **Plan:** a 30-story session costs about 30 requests to add, then at most one conditional request per story
  per refresh. Even a very busy facilitator stays far below 5,000.
- **Refresh model (default):** a **Refresh** button per issue story (facilitator) plus an automatic conditional
  refresh when a story is **selected for voting** if `FetchedAt` is older than 5 minutes (so the room votes on
  the current text). Both broadcast `storiesChanged` when the body or title actually changed (`BodyVersion`
  bump), and the board shows "Updated from GitHub 2 min ago".
- **Webhooks (optional, Azure only, default off, Q13).** A GitHub App can receive `issues` events for installed
  repositories, but the endpoint must be reachable from the internet, so it can only run on Azure (never from the
  box, no tunnels). It would need: a public `POST /api/github/webhook`, `X-Hub-Signature-256` verification
  (HMAC-SHA256 over the raw UTF-8 body, constant-time compare, per GitHub's "Validating webhook deliveries"),
  `X-GitHub-Delivery` de-duplication, the 25 MB payload cap in mind, a secret in Key Vault, and **an installation
  access token** to re-fetch the rendered HTML (the payload carries markdown, and the room's facilitator token is
  not available in a webhook), which brings in the app **private key** (JWT signing) as a second secret. That is
  real extra surface for little gain at this scale, so it is chunk G10, optional.

### 5.3 Private repositories: who may see the body

The privacy implication, stated plainly: the facilitator's token can read a private issue; the server stores a copy
and the whole room can open the board. **Anyone in the room could then read text they cannot read on GitHub**
(a contractor in an internal room, a voter whose org membership lapsed). Options:

1. **Show everything to the room** (simple; leaks private text to non-members of the repo).
2. **Facilitator confirmation per repository** ("this repo is private; show its text to everyone in this room")
   (one extra click, still leaks if confirmed).
3. **Per-viewer verification (recommended).** Titles are visible to the whole room, because the room cannot vote
   on an unnamed item; bodies are served to a viewer only if the repository is public **or** the viewer's own
   GitHub token can read that issue.
   - `GET /api/rooms/{code}/stories/{id}/body` checks: public repo, or a cached positive access check for
     `(viewerUserId, repoId)` (10-minute TTL, in memory), else performs one conditional GET of the issue with the
     **viewer's** token (their own 5,000 per hour; a `304` is free). `200` caches "can read"; `404/403` caches
     "cannot"; no token or `NeedsReconnect` yields "Reconnect GitHub to see this issue".
   - A viewer without access sees the title, the link and "You don't have access to this issue on GitHub, so
     its description is hidden." Nothing else changes for them.
   - This works only because every participant is signed in (section 3), and it is why the body is not in the
     snapshot or in SignalR events: it is fetched per viewer through an authorising endpoint. SignalR events carry
     `bodyVersion` only.
   - When a facilitator adds a story from a private repo the UI states once: "Private repository: the title is
     visible to everyone in this room; the description only to people who can read the issue on GitHub."
- Also stated plainly: the **cached copy persists in Azure SQL indefinitely** (the retention decision), including
  after the issue is deleted or the app is uninstalled. Mitigations: a facilitator action **"Remove cached
  text"** on a story, automatic clearing of the body when a refresh returns `410`, or `404` after a previous
  success (the title stays so history stays readable), and a README note. Whether Azure SQL Database encrypts data
  at rest by default should be **verified in the Azure docs** before it is stated to users.
- A stricter variant (block adding private issues entirely, or restrict a room to people with access to repo X) is
  Q9; the default above is not blocking.

---

## 6. Rendering the issue body safely

### 6.1 GitHub-rendered HTML versus client-side markdown

| | GitHub-rendered HTML (`html+json`) (recommended) | Raw markdown rendered in Angular |
| --- | --- | --- |
| Fidelity | GitHub flavoured: task lists, tables, `@mentions`, `#refs`, emoji, alerts, details | Needs a markdown library plus plugins; mentions and references will not link |
| Dependencies | None client-side; one server sanitizer | A markdown library and a sanitizer in the client bundle |
| Images in private repos | Rendered HTML carries short-lived signed URLs (below) | Raw markdown has `github.com/user-attachments/...` URLs which a browser likely cannot load cross-site for private repos (verify) |
| Trust | HTML from GitHub, still re-sanitized by us | Entirely untrusted, sanitized by us |

Chosen: **GitHub-rendered HTML, sanitized again on the server**, and Angular's own sanitizer as a second layer.

### 6.2 Sanitization (defence in depth)

1. **Server, at fetch time** (`HtmlSanitizer` 11.0.x, the maintained AngleSharp-based library, targets .NET 8 or
   later; version pinned in `Directory.Packages.props`; 11.0.75 was the latest on 3 Dec 2026; the only new
   third-party dependency in this plan). Allowlist, not blocklist:
   - tags: `p br hr h1-h6 ul ol li blockquote pre code em strong del ins sub sup kbd a img table thead tbody tr th
     td details summary div span input` (`input` only as `type="checkbox" disabled` for task lists);
   - attributes: `href`, `src`, `alt`, `title`, `width`, `height`, `align`, `colspan`, `rowspan`, `open`, `checked`,
     `disabled`, `type`, `dir`, `lang`, and a tiny `class` allowlist (for example task-list and alert markers);
     no `id`, no `style`, no `on*`, no `srcset`;
   - URL schemes: `http`, `https` and `mailto` for `href`; `img src` rewritten (6.3); relative URLs resolved
     against `https://github.com/`;
   - every `<a>` gets `target="_blank"`, `rel="noopener noreferrer nofollow"`, `referrerpolicy="no-referrer"`;
   - `<video>`, `<iframe>`, `<svg>`, `<form>`, `<style>`, `<script>`, `<object>`, `<embed>`, `<link>`, `<meta>` are
     removed (a video attachment becomes a link "Video attached: open on GitHub").
   - size cap 256 KB after sanitising; a notice and a link when cut. Cut at a block boundary and re-sanitize so
     the markup stays well formed.
2. **Client:** the body is bound with Angular's `[innerHTML]` and **never** with `bypassSecurityTrustHtml`
   (Angular's security guide marks the `bypassSecurityTrust` methods as security-sensitive); Angular's sanitizer
   runs again.
3. **CSP** (already `script-src 'self'`, no inline scripts, `object-src 'none'`, `base-uri 'self'`) remains the
   backstop. Optional hardening to evaluate in G5: Angular's guide recommends CSP plus **Trusted Types**
   (`require-trusted-types-for 'script'`); try it behind a flag and keep it if the app and axe pass.
4. **Corpus tests:** the OWASP XSS filter-evasion samples and GitHub-specific oddities run through the sanitizer
   in xUnit and through the rendered component in Vitest and Playwright (payload stays inert, nothing executes).

### 6.3 Images, expiring URLs and the CSP

What is documented and what is not:

- Nothing in the official docs promises image URL formats. From community reports (not official; **verify in
  spike with a captured fixture**): in rendered HTML for private repositories, images are
  `https://private-user-images.githubusercontent.com/...?jwt=...` with a signed token valid for about **5 minutes**
  (`exp - nbf = 300`); attachments for public repositories use `github.com/user-attachments/assets/...` or
  `user-images.githubusercontent.com` and redirect to signed storage; external images are expected to be rewritten
  through `camo.githubusercontent.com`; with SAML SSO enforced, fetching a `user-attachments` URL with an API token
  can return an HTML sign-in page instead of the image.
- Consequence: cached `body_html` will contain **dead image links** after a few minutes, and loading them directly
  would need `img-src` for several third-party hosts and would let GitHub and camo see every viewer's IP.

Options: (a) loosen `img-src` to the GitHub image hosts and accept expiry (private images break); (b) **same-origin
image proxy (recommended)**; (c) show an "image, open on GitHub" placeholder only.

**Image proxy (chunk G7), default:**
- The sanitizer rewrites each `<img src>` to `/api/rooms/{code}/stories/{id}/media/{index}` and records the
  original URLs in a `StoryMedia` table (`StoryId`, `Index`, `OriginalUrl`).
- The endpoint authorises the viewer exactly like the body (5.3), then fetches the original: if it is a
  `private-user-images` URL whose `jwt` is expired or fails, it re-fetches the issue HTML (viewer's token, with
  `If-None-Match`) to obtain fresh signed URLs, then streams the bytes. For public-repo attachments it follows
  GitHub's redirect.
- **SSRF and abuse limits:** hosts allowlisted by exact name (`github.com`, `user-images.githubusercontent.com`,
  `private-user-images.githubusercontent.com`, `camo.githubusercontent.com`, `raw.githubusercontent.com`,
  `avatars.githubusercontent.com`), HTTPS only, redirects followed manually with the allowlist re-checked at every
  hop, 10 s timeout, 10 MB cap, no credentials sent to any host except `api.github.com`; response only if
  `Content-Type` is `image/png|jpeg|gif|webp` (**SVG is not served**); response headers `X-Content-Type-Options:
  nosniff`, `Content-Security-Policy: default-src 'none'; sandbox`, `Cache-Control: private, max-age=300`; the
  per-user rate limiter applies.
- **CSP result:** unchanged except `img-src 'self' data: https://avatars.githubusercontent.com` (avatar host to be
  confirmed). `connect-src 'self'` and `form-action 'self'` unchanged.
- Until G7 ships, G4 and G5 render images as a text placeholder link (option c), so nothing external loads in
  between.

### 6.4 The board

- **Title:** the current story's title becomes `<a href="{externalUrl}" target="_blank"
  rel="noopener noreferrer">` with a visually hidden "(opens GitHub in a new tab)", an external-link icon, the
  key `owner/repo#123` and an Open or Closed chip (and a PR chip) next to it. `externalUrl` is only ever rendered
  from the server field `html_url` after the server verified `https://github.com/` as origin; the client also
  refuses to render anything else as a link (defence in depth). Text-only stories keep a plain title.
- **Story list rows:** a row is already a select button, and links cannot nest inside buttons, so each GitHub row
  gets a small adjacent "Open on GitHub" icon link (its own tab stop with an accessible name that includes the
  story title).
- **Body region** directly below the title, above the cards: a bordered panel, `max-height` about 40 vh with its
  own scroll, `tabindex="0"`, `role="region"`, `aria-label="Issue description"` (a scrollable region must be
  keyboard focusable for axe), a fade at the bottom when scrollable, and a **Collapse / Expand** toggle
  (`aria-expanded`). Default: expanded on desktop, **collapsed to about 6 lines on a phone**; the choice is
  remembered per browser in local storage. Footer: "Updated from GitHub 2 min ago", **Refresh** (facilitator),
  "View on GitHub".
- **Typography:** GitHub's HTML is unstyled, so the app ships a scoped `.issue-body` stylesheet (headings, lists,
  code blocks with horizontal scroll, tables with horizontal scroll, blockquotes, task lists, `details`),
  AA contrast in both themes, and no layout shift on narrow screens (long code and URLs wrap or scroll inside the
  panel).
- **States:** loading skeleton; empty body ("No description provided."); no access (5.3); gone, not found, needs
  reconnect (each with the right next step); truncated notice.
- Everyone sees the same panel (voters and observers included), subject to 5.3. The result and voting UI below it
  is unchanged.
- History and exports include `externalKey` and `externalUrl` per story (CSV and JSON), never the body.

---

## 7. Optional: write the estimate back to the issue

**Not in v1, default off, needs approval before any work** (Q14).

- Mechanisms: add a comment (for example "Planning poker: **5** (consensus), 5 voters, room ABC234") or apply a
  label such as `estimate:5`. Both need the app permission **Issues: write** (docs permissions table:
  `POST .../comments`, `POST .../labels`, `PATCH .../issues/{n}`, `write`). Creating a label that does not exist
  needs the same.
- **Consequence for every installation:** when an app adds a permission, each account owner "will receive an email
  prompting them to review the new permissions. Until the user approves... their app installation will only
  receive the old permissions." So write-back means a second approval round on every org, and the read-only app
  is the one that is easy to get approved. Recommendation if ever built: a **second GitHub App** (write) so the
  read-only app stays minimal, or a clearly separate opt-in.
- Settings: per room `WriteBack: None | Comment | Label` (default `None`), chosen by the facilitator, applied when
  the facilitator records a final estimate, attributed to the facilitator (user token), idempotent through a hidden
  marker in the comment (`<!-- planning-poker:room=... story=... -->`) so a re-vote updates rather than duplicates.
- Rate rules: content creation is limited (about 80 per minute, 500 per hour); batch write-back runs serially
  with at least one second between writes, as GitHub's best practices ask.
- A confirmation dialog shows exactly what will be posted and where before the first write in a room.

---

## 8. Tests

Principle: **no automated test ever talks to github.com.** Real GitHub is exercised only by crowndog's manual
sign-in check. Production refuses test endpoints.

- **Endpoint overrides.** `GitHub:AuthorizeEndpoint`, `TokenEndpoint`, `ApiBaseUrl` default to the real GitHub
  URLs. Startup in `Production` **fails** if any is set to something else unless `GitHub:AllowCustomEndpoints`
  is true (never set in appsettings). A test asserts this guard.
- **xUnit** (with Testcontainers SQL as today):
  - URL and shorthand parser (table-driven valid and hostile inputs: other hosts, `@` tricks, unicode lookalikes,
    path traversal, huge numbers, newlines, markdown links).
  - `GitHubApiClient` with a mock `HttpMessageHandler`: `200/301/304/403+rate-limit/404/410/5xx`, request headers
    (`Accept`, `X-GitHub-Api-Version`, `User-Agent`, `If-None-Match`), `Retry-After` and `x-ratelimit-reset`
    handling, no redirect to another host, token never logged.
  - Token service: expiry-window refresh, **single-flight under concurrency** (N parallel calls produce one refresh),
    `bad_refresh_token` to `NeedsReconnect`, ciphertext round trip, key-ring persistence.
  - Auth integration through `WebApplicationFactory` and a stub GitHub handler: sign-in creates a `User` by numeric
    id, cookie flags, no token in the cookie, `returnUrl` open-redirect cases, state and PKCE present,
    forwarded-proto redirect URI, logout clears tokens, CSRF (a POST without the header is refused).
  - Story endpoints: add, duplicate, non-facilitator refused, closed room refused, bulk partial results and
    order, per-viewer body gate (public, private with and without access, reconnect needed, cached decision
    expiry), body is absent from the snapshot and hub payloads, refresh bumps `BodyVersion` only on change, `410`
    clears the body.
  - Sanitizer corpus (OWASP samples) and image-proxy rules: host allowlist, redirect re-validation, content-type
    allowlist, size cap, SVG refused, expired JWT triggers re-fetch.
  - Migration tests: apply to a database containing legacy rooms; legacy rooms read as archived.
- **Vitest:** add-story dialog (single and bulk parse, preview counts, per-link result list, retry), story rows
  (external link `rel` and `target`, key and state chips), issue-body component (sanitized HTML rendered inert,
  collapse and expand, scroll region a11y attributes, each state), auth service and route guard, header avatar
  and name, Players avatars.
- **Playwright with a fake GitHub:** a small Node server in `web/e2e/fake-github/` (started by the Playwright
  `webServer` config on a fixed localhost port; the API is started with the endpoint overrides) that implements:
  `/login/oauth/authorize` (auto-approves as a user chosen by a query parameter, then redirects back with
  `code` and `state`), `/login/oauth/access_token` (also `refresh_token` grants, with short-expiry modes),
  `/user`, `/repos/{o}/{r}/issues/{n}` with fixture issues (public, private, PR, closed, huge body, XSS payload
  body, task lists, tables, images with expiring `private-user-images`-style URLs, `ETag`/`304`, `404` for
  users without access, `301` transfer, `410` deleted, rate-limit `403` with a reset header), and image bytes.
  Scenarios: sign in as two users, create a room, join, paste one link, paste a bulk list with a bad line and a
  duplicate, voter sees the body, a voter without access sees the notice, Refresh and auto-refresh update the
  text, the XSS payload does nothing, images show through the proxy, title link attributes, keyboard path
  through the add dialog and body region, an expired token refreshes mid-session, axe in both themes on the new
  states, and screenshots (light, dark, mobile). A guard test fails the run if any request leaves for a non-local
  host.
- **Existing e2e** helpers `createRoom` and `joinRoom` change to sign in through the fake GitHub in G2/G3; the
  number of tests is unchanged or higher.
- Same gates as every chunk: 0 build warnings, format and lint clean, all suites green (xUnit, Vitest,
  Playwright including axe), no secrets committed, no workflow files.

---

## 9. Security review items

Checked at design time here and re-checked as a dedicated chunk (G8) against the finished code.

1. OAuth: `state` validated, PKCE `S256` on, exact `redirect_uri`, **no wildcard callbacks**, no fragments in
   callbacks (rejected by GitHub from 1 Feb 2027), separate dev and prod apps.
2. Identity: users keyed by GitHub numeric `id`, never by login or email.
3. Session: cookie flags, absolute and sliding lifetime, logout deletes server-side tokens, session fixation
   (new cookie on sign-in), antiforgery on all unsafe methods, hub origin check.
4. Open redirect: `returnUrl` local-path only.
5. Token confidentiality: encrypted at rest, never sent to the browser, never logged (including `Authorization`
   and the OAuth `code`), refresh single-flight, key ring persisted and not left only on a slot-local file system.
6. Least privilege: Issues read-only, no write, no Contents, no account permissions, no email.
7. SSRF: only parsed `owner/repo/number` reach `api.github.com`; image proxy host allowlist with manual
   redirect re-validation; no credentials to image hosts.
8. XSS: server allowlist sanitizer, Angular sanitizer, no `bypassSecurityTrust*`, CSP unchanged for scripts,
   optional Trusted Types, external links `noopener noreferrer`.
9. Authorisation: facilitator-only add, refresh and delete; per-viewer body and image gate; body absent from
   broadcasts; room passphrase and join rules unchanged.
10. Abuse: per-user rate limits on add, bulk, refresh, image proxy and auth endpoints; 50-link bulk cap; body and
    image size caps; GitHub rate-limit headers honoured; backoff.
11. Privacy: private-repo notice, cached copy retention and the "Remove cached text" action, logout and
    deletion paths, SAML guidance, no third-party image hosts contacted by browsers.
12. Supply chain: one new package (`HtmlSanitizer`) plus `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`
    (first-party); pinned centrally; `AspNet.Security.OAuth.GitHub` not used by default.
13. Secrets handling: client secret only in user-secrets locally and Key Vault-backed App Service settings in
    Azure; startup check refuses an empty or unresolved `@Microsoft.KeyVault(` value; secret scanning of the diff
    before each push; nothing real in fixtures; the fake GitHub uses obviously fake values.
14. Webhooks (only if G10): signature verification, delivery de-duplication, secrets in Key Vault, private key
    handling.
15. Logging and monitoring: auth events, token refresh failures and rate-limit hits logged without secrets (GitHub's
    best-practices list asks for authentication events, object reads and writes).

---

## 10. Cost impact

- **App Service B1 and Azure SQL Basic** (from `docs/plan.md`, about $17 per month): unchanged. No new
  always-on service.
- **Azure Key Vault** (optional but recommended): Standard secret operations are **$0.03 per 10,000 operations**
  (Azure Retail Prices API, East US, 4 Dec 2026). App Service resolves references, so reads are a handful per
  day; cents per month.
- **Azure SQL storage:** stored issue HTML is at most 256 KB per story, typically a few KB; a 30-story session is
  well under 1 MB. The 2 GB Basic limit is not at risk from this feature.
- **Image proxy egress:** images stream through App Service; a handful per story, cached for 5 minutes per
  viewer; outbound data is billed after the free allowance, expected to be negligible at team scale (re-check if
  usage grows).
- **GitHub:** free. The API rate limit is the facilitator's own quota (5,000 per hour), and the plan stays far
  under it; no GitHub plan upgrade is needed. Org-owned apps on Enterprise Cloud would raise the limit but are
  not required.
- **Webhook chunk (optional):** no added Azure cost, but extra operational work and one more secret (private key).

---

## 11. Chunks

Each chunk is a separate fast-forward push to `main`, commits as crounial, tests and gates green, a report after
each. Chunk numbers start at G1 (the original build used 1 to 12 and the redesign 1 to 4).

**G1. Sign-in foundation (side by side with the token flow)**
- Scope: `User` and `GitHubCredentials` tables and migration; Data Protection key ring in SQL;
  cookie + `AddOAuth("GitHub")` with PKCE; `/api/auth/*` endpoints; token storage, refresh single-flight,
  `NeedsReconnect`; antiforgery for unsafe methods (applied to the new endpoints; the old token endpoints are
  untouched until G2); configuration, `CheckProductionSettings` guards, README setup (user-secrets, dev GitHub
  App registration steps, callback URLs); fake GitHub server and Playwright `signIn` helper; Angular auth
  service, `/login` landing with "Sign in with GitHub", header avatar and name, route guard (not yet enforced on
  room pages). Spike items: confirm `redirect_uri` through the dev proxy, avatar host, `localhost` versus
  `127.0.0.1`, revoke endpoint behaviour.
- Tests: xUnit (auth integration with stub, tokens, refresh concurrency, open redirect, CSRF, logging
  redaction, production guard, migration); Vitest (auth service, guard, header); Playwright (sign in, sign out,
  expired token refresh, reconnect state, axe light and dark).
- No behaviour change for existing rooms.

**G2. Identity replaces tokens in rooms (server)**
- Scope: `Room.CreatedByUserId`, `Participant.UserId`, unique `(RoomId, UserId)`; create, join and resume by
  signed-in user; facilitator by creator; hub authentication by cookie; remove participant tokens, per-room
  cookies, the bearer path, `TokenHash` (nullable then dropped), the anonymous display-name join; legacy rooms
  archived; `login` and `avatarUrl` on participants; exports gain login; README and `docs/plan.md` decision 4
  updated.
- Tests: xUnit rewritten for identity (all existing permission tests keep their meaning); hub auth tests;
  migration test with legacy data.
- The largest and riskiest chunk (touches every endpoint's auth). It is developed together with G3 so `main`
  never has a server without a matching UI (see next).

**G3. Identity in the UI and e2e migration**
- Scope: Angular create and join flows without name or token fields (name and avatar from GitHub; role choice on
  join), Players list with avatars, removal of the token panel and token-based UX, route guards enforced,
  "Reconnect GitHub" banner, e2e helpers moved to the fake GitHub, screenshots refreshed.
- Tests: Vitest for each changed component; the whole Playwright suite on the new helpers (same coverage as
  today) plus axe in both themes.
- G2 and G3 are pushed as two fast-forward commits only when both are green locally, so `main` always has a
  working app.

**G4. GitHub client, issue stories, add one link**
- Scope: story columns and migration; typed `GitHubApiClient` (headers, API version, ETag cache, redirect and
  status handling, rate-limit handling); URL parser; `POST /stories/github` (single link), duplicate detection,
  `POST /stories/{id}/refresh`; sanitizer (images become placeholder links for now); `StoryInfo` additions;
  "+ New" dialog with GitHub tab and Text-only tab; story rows with key chips, title links and the adjacent
  GitHub icon link; error messages (not found or no access, SAML, rate limit, reconnect).
- Tests: xUnit (parser, client with mock handler, endpoints, sanitizer corpus); Vitest (dialog, rows); Playwright
  (paste one link, duplicate, bad link, no access, refresh, link attributes, axe).

**G5. Issue body on the board**
- Scope: `GET /stories/{id}/body` with the per-viewer gate and ETag; body component (title link, chips, scrollable
  collapsible region, states, `.issue-body` styles in both themes, mobile default collapsed); auto-refresh on
  select; "Updated N min ago"; "Remove cached text"; private-repo notice; Trusted Types evaluation.
- Tests: xUnit (gate matrix, body absent from broadcasts, change detection); Vitest (component states, a11y
  attributes); Playwright (voter sees body, voter without access sees the notice, refresh, XSS inert, keyboard,
  axe light and dark, screenshots desktop and mobile).

**G6. Bulk paste and shorthand**
- Scope: multi-link parsing (newline, commas, markdown links), preview counts, `links[]` endpoint with per-link
  results, serial fetch with progress, ordered insert, "Retry failed", per-user limits, room default repository
  and `#123` shorthand, export columns.
- Tests: xUnit (50-link cap, partial failure, order, duplicates within and against the room, rate limit
  mid-batch); Vitest (parser, preview, results UI); Playwright (30-link paste with failures, retry).

**G7. Image proxy and CSP**
- Scope: `StoryMedia`, `/media/{index}` endpoint, host allowlist and redirect validation, expiring-URL re-fetch,
  size and type caps, headers, avatar host in CSP, removal of image placeholders.
- Tests: xUnit (allowlist, redirects, caps, SVG refused, JWT expiry path); Playwright (images show for public and
  private fixtures, an expired URL recovers, CSP has no external image sources besides avatars, no console CSP
  errors).

**G8. Security pass, docs, deployment notes**
- Scope: walk section 9 against the code; fix findings; README (GitHub App registration steps for dev and prod,
  installation guidance, privacy notes); Azure settings and Key Vault reference documented; `docs/plan.md` updated
  (auth decision, hosting notes); screenshots in `docs/screenshots/`.
- Tests: any added regression tests; full suites twice.

**G9 (optional, needs approval): write the estimate back**: section 7. Default off. Separate approval, and a
separate permission decision.

**G10 (optional, Azure only, needs approval): webhooks**: section 5.2. Public endpoint, installation tokens,
private key in Key Vault. Not before the app is deployed.

---

## 12. Open questions, with recommended defaults

| # | Question | Default if you say "go" |
| --- | --- | --- |
| Q1 | GitHub App or OAuth App? | **GitHub App**, Issues read-only. |
| Q2 | Registration visibility: *Only on this account* (an org-owned private app lets only that org's members sign in) or *Any account* (any team can install, any GitHub user can sign in; rooms are still protected by code and optional passphrase)? | **Any account (public)**. Pick private if this is strictly for one organisation. |
| Q3 | Replace anonymous rooms or keep them as an option? | **Replace.** |
| Q4 | Facilitator hand-over or co-facilitators? | **Not now**; the creator is the facilitator. |
| Q5 | Allow overriding the display name? | **No**; GitHub `name`, else `login`. |
| Q6 | Keep free-text stories? | **Yes**, as the "Text only" tab. |
| Q7 | Accept pull request links too? | **Yes**, shown with a PR chip. |
| Q8 | GitHub Enterprise Server or other hosts? | **github.com only.** |
| Q9 | Private-repo privacy: per-viewer body check (titles visible to the room), or facilitator-confirm, or block private repos? | **Per-viewer check; titles visible**, with a one-time notice to the facilitator. |
| Q10 | Token storage: encrypted server-side with refresh tokens (expiring tokens on)? | **Yes.** |
| Q11 | Built-in `AddOAuth` or `AspNet.Security.OAuth.GitHub` 10.1.0? | **Built-in `AddOAuth`**, no new dependency. |
| Q12 | Images: same-origin proxy, or allowlist GitHub image hosts in CSP? | **Proxy** (G7); placeholders until then. |
| Q13 | Webhooks? | **Off.** Refresh button plus refresh-on-select. Optional chunk G10 on Azure only. |
| Q14 | Write the estimate back to the issue? | **Off; read-only app.** Separate approval and a separate app or permission if ever wanted. |
| Q15 | Bulk limit and shorthand? | **50 links per paste; a room default repository enables `#123`.** |
| Q16 | Restrict who may sign in (allowlist of logins or an org)? | **No allowlist.** (An org-owned private app, Q2, is the lightweight way to restrict.) |
| Q17 | Is any existing local or production data worth keeping? | **No**: nothing is deployed; dev databases are throwaway; legacy rows are archived, not deleted. |
| Q18 | Data Protection key ring: SQL (and later Key Vault-wrapped) or App Service's default folder? | **SQL**, so slot swaps and restarts keep sessions and tokens. |
| Q19 | Body cap and what is stored? | **256 KB of sanitized HTML**, no raw markdown. |
| Q20 | Chunk order OK (auth first, then issues, bulk before images)? | **As listed in section 11.** |

---

## 13. What crowndog must do by hand (the box cannot)

The agent box has no browser, holds no real secret and must not run a tunnel, so these are manual and happen on
your own machine and GitHub account. None of it is needed until the plan is approved and G1 is built.

1. **Register a dev GitHub App** (GitHub, Settings, Developer settings, GitHub Apps, New GitHub App; the docs page
   "Registering a GitHub App" has the screens). Settings: a unique name; homepage URL (the repo URL is fine);
   callback URLs `http://localhost:4200/api/auth/github/callback` and
   `http://localhost:5080/api/auth/github/callback`; leave **Expire user authorization tokens** selected; leave
   *Request user authorization (OAuth) during installation* and *Enable Device Flow* off; **uncheck Webhook
   Active**; permissions: **Repository, Issues: Read-only** and nothing else; "Where can this GitHub App be
   installed?" per Q2.
2. **Generate a client secret** and store it with `dotnet user-secrets` on the API project (the README will show
   the exact commands with placeholders). Never paste it in chat, a file in the repo, a screenshot or a commit.
3. **Install the app** on the account or organisation that owns the repositories you want to estimate (an
   organisation owner or a repository admin does this); choose the repositories. Public repositories need no
   install.
4. **Manual sign-in check** after G1: sign in with your real account at `http://localhost:4200`, and later paste a
   real public and a real private issue link after G4.
5. For Azure later: a second (prod) GitHub App, a Key Vault, the secret and a Key Vault reference in the App
   Service settings, and the Azure callback URL registered on the prod app.

---

## 14. Sources

Read on 4 December 2026.

GitHub:
- Differences between GitHub Apps and OAuth apps: <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/differences-between-github-apps-and-oauth-apps>
- About creating GitHub Apps (includes the public and private installation wording): <https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/about-creating-github-apps>
- Registering a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/registering-a-github-app>
- About the user authorization callback URL: <https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/about-the-user-authorization-callback-url>
- Generating a user access token for a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-user-access-token-for-a-github-app>
- Refreshing user access tokens: <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/refreshing-user-access-tokens>
- Authenticating with a GitHub App on behalf of a user: <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-with-a-github-app-on-behalf-of-a-user>
- Choosing permissions for a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/setting-up-a-github-app/choosing-permissions-for-a-github-app>
- Best practices for creating a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/best-practices-for-creating-a-github-app>
- Authorizing OAuth apps (redirect URLs, loopback, expiring tokens): <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps>
- Scopes for OAuth apps: <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/scopes-for-oauth-apps>
- Permissions required for GitHub Apps: <https://docs.github.com/en/rest/authentication/permissions-required-for-github-apps>
- REST API endpoints for issues (Get an issue, media types): <https://docs.github.com/en/rest/issues/issues>
- REST API endpoints for users (Get the authenticated user): <https://docs.github.com/en/rest/users/users>
- Getting started with the REST API (media types, headers, version): <https://docs.github.com/en/rest/using-the-rest-api/getting-started-with-the-rest-api>
- Rate limits for the REST API: <https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api>
- Best practices for using the REST API (conditional requests, polling, serial requests): <https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api>
- Validating webhook deliveries: <https://docs.github.com/en/webhooks/using-webhooks/validating-webhook-deliveries>
- Webhook events and payloads (headers, 25 MB cap): <https://docs.github.com/en/webhooks/webhook-events-and-payloads>
- "Making a GitHub App public or private": the current docs URL for this page returned 404 when fetched; the
  wording quoted in section 2.1 ("Only members of the organization that owns it can authorize it") was read from
  search-result excerpts of that page and should be re-read on docs.github.com before Q2 is decided.

Microsoft and Angular:
- Using external login providers with Identity in ASP.NET Core (secrets, forwarded headers, third-party providers): <https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/?view=aspnetcore-10.0>
- Persist additional claims and tokens from external providers: <https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/additional-claims?view=aspnetcore-10.0>
- `OAuthOptions.UsePkce` (default false): <https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.authentication.oauth.oauthoptions.usepkce?view=aspnetcore-10.0>
- Data Protection key management (Azure App Service behaviour): <https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings?view=aspnetcore-10.0>
- Key Vault references as App Service app settings: <https://learn.microsoft.com/en-us/azure/app-service/app-service-key-vault-references>
- Azure Retail Prices API (Key Vault operations $0.03 per 10K, East US): <https://prices.azure.com/api/retail/prices>
- Angular security (sanitization, `bypassSecurityTrust*`, CSP and Trusted Types): <https://angular.dev/best-practices/security>

Packages (NuGet, 4 Dec 2026): `AspNet.Security.OAuth.GitHub` 10.1.0 (targets .NET 10; 11.0.0 targets .NET 11) and
its README note about OpenIddict: <https://www.nuget.org/packages/AspNet.Security.OAuth.GitHub>; `HtmlSanitizer`
11.0.75: <https://www.nuget.org/packages/HtmlSanitizer>.

Community sources (not official; used only for the image-URL behaviour flagged "verify in spike"): Stack Overflow
"Download github issue attachments from private repos" and "Programmatically retrieving images from github
issues, access token"; a December 2023 blog post on `private-user-images.githubusercontent.com` JWT expiry; a
GitHub-hosted bug report on SAML SSO and `user-attachments` URLs.
