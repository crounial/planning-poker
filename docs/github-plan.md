# GitHub sign-in and GitHub-issue stories: plan

Status: **approved by crowndog at `d32ec5c` with all the defaults. The core plan, chunks G1 to G7, is built and
pushed** (see "G1 status", "G2/G3 status", "G4 status", "G5 status", "G6 status" and "G7 status" under section 11, and
the per-item results in "G7 security review" under section 9). **The optional chunks G8 (image proxy), G9 (write the
estimate back) and G10 (webhooks) are not started**; each needs its own approval.** First written on 4 December 2026 on top of `cfe61ac`; **revised the
same day after crowndog's review of `fc7163c`** (see the next section).

The request, verbatim from crowndog:

> Users will log in with their github account. The stories will be github issues with the title as a clickable
> link directly to the specific github issue. Adding a story should be as easy as pasting in a link to the github
> issue and the issue body should be shown to everyone below the title for easy reference.

The review that triggered the revision, verbatim:

> The facilitator can be anyone and should be easy to swap between. Only members of the github organization should
> have access to this web app. All members will have access to the private repos where these issues are located.

This plan changes four things, in this order: **who may use the app** (members of one GitHub organization only),
**who people are** (GitHub accounts instead of anonymous display names, and *anyone* can be the facilitator),
**what a story is** (a GitHub issue, kept as a cached copy), and **what the board shows** (the issue body,
rendered safely, under a title that links to GitHub). Each is its own chunk series below so the app stays working
after every push.

How facts here were checked: every GitHub and Microsoft statement below was read from the official docs
(docs.github.com, learn.microsoft.com, angular.dev) or the NuGet and Azure price APIs on 4 December 2026; sources
are listed in the last section. Anything not confirmed in an official doc is marked **(verify in spike)**: it is
a belief to test against a captured real response in chunk G1 or G4, not a fact. A few image-URL facts come from
community posts rather than official docs and are flagged as such.

---

## Changes since fc7163c

1. **Access is limited to one GitHub organization.** The org login is configuration (`GitHub:Organization`);
   nothing is hard-coded or guessed. Two layers: a **private, org-owned GitHub App** (GitHub: "Only members of the
   organization that owns it can authorize it", now read from the official page) and a **server-side membership
   check** at every sign-in (`GET /user/memberships/orgs/{org}`, verified to work with GitHub App user tokens and
   to need the organization permission *Members: read*) plus a **re-check every 15 minutes** while a user has a
   session. Non-members get a real HTTP 403 page; losing membership ends the session. New section 2.2.
2. **The facilitator is a movable role, not "the creator".** Anyone in a room can take it over with one click, and
   the current facilitator can hand it to an online player from the Players list; it is broadcast over SignalR and
   logged as an audit line. No confirmation dialog, no auto-promotion. New section 3.3; Q4 changes.
3. **Privacy model simplified.** Because every member can read the repositories, the per-viewer body check, the
   per-viewer token use, the 10-minute access cache, the "private repository" notice and the `IsPrivateRepo`
   column are **gone**. A body is cached once, sanitized, and served to anyone who is a participant of the room
   through an authenticated endpoint (never to non-members, never to anonymous callers). Section 5.3 is
   rewritten; Q9 is settled.
4. **Whose token fetches: neither the facilitator's nor any member's.** Fetching and the periodic membership
   check use the app's own **installation access token** (JSON Web Token signed with the app's private key, then
   a one-hour installation token). Members' user tokens are used **once, at sign-in**, to learn who they are and
   whether they belong to the org, and are then discarded. This deletes the `GitHubCredentials` table, token
   encryption, single-flight refresh, the "needs reconnect" state and banner, and the question "whose token now?"
   after every facilitator swap. The cost is one extra secret (the app private key). GitHub's guidance to prefer
   user tokens exists to stop one user seeing what they should not; here every user may see every installed
   repository, and the install is limited to chosen repositories (section 2.4). Sections 2.3 to 2.5 and 5.1.
5. **Image proxy is no longer core.** Its per-viewer authorisation vanished, but signed private image URLs still
   expire, so inline private images still need a proxy. v1 ships with an "image, open on GitHub" placeholder and the
   proxy becomes an **optional chunk (G8)**; Q12's default flips. One question for crowndog: do your issues carry
   screenshots you must see while estimating?
6. **Smaller, moot or merged:** Q2 (public or private app) is settled as private, org-owned; Q16 (who may sign in)
   is settled as org members; Q18 (SQL Data Protection key ring) is no longer needed because nothing encrypted
   has to survive a restart; the `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` package is dropped;
   the "Remove cached text" button is dropped (automatic clearing on `404`/`410` stays). Webhooks (G10) get
   cheaper because the installation-token code already exists.
7. **Chunks:** core path is now **G1 to G7 (7 chunks, was 8)**; image proxy, write-back and webhooks are optional
   and need separate approval. G1 shrinks (no token store) and G2 and G3 grow slightly (facilitator swap).
8. **New things crowndog must supply** (section 13): the organization login, an org owner to create and install the
   app, which repositories to install it on, and the answer about images.

Items I could not confirm in official docs are collected in section 2.6 ("Unverified, to settle in the G1 spike").

---

## 1. Summary of recommendations

| Topic | Recommendation (default) |
| --- | --- |
| Who may use the app | **Members of one configured GitHub organization** (`GitHub:Organization`). Private, org-owned GitHub App + membership check at sign-in and every 15 minutes. Non-members: HTTP 403 page, no session. |
| App type | **GitHub App**, owned by the org, "Only on this account", installed on the org. Not an OAuth App. |
| Permissions | Repository **Issues: read-only**, Organization **Members: read-only** (Metadata read is implicit). Nothing else; no write in v1. |
| Tokens | Members' user tokens used **once at sign-in** (identity and org check), never stored. Issue fetches and re-checks use the app's **installation token** (private key to JWT to 1-hour token), cached in memory. |
| ASP.NET Core | Cookie session + the **built-in `AddOAuth`** handler pointed at GitHub, `UsePkce = true`. No new auth package. |
| Secrets | Client secret and **private key** in **user-secrets** locally and **App Service settings backed by Key Vault references** in Azure. Never committed. |
| Anonymous rooms and facilitator token | **Replaced.** Sign-in is required to create or join. |
| Facilitator | **Any room member, one click to take over**, current facilitator can assign to an online player, SignalR broadcast, audit line, no confirmation, exactly one at a time. |
| Name and avatar | From GitHub (`name`, else `login`; `avatar_url`), shown in the header and the Players list. |
| Story model | New columns for repo id, owner, repo, issue number, state, cached sanitized body, ETag. Reuse `ExternalKey` and `ExternalUrl`. **Free-text stories stay** as a second tab in "+ New". |
| Adding stories | Paste a link (several accepted formats) or **many links at once** (up to 50), per-link result. Only issues in the configured org (default). Duplicates in a room are refused. |
| Private-repo privacy | **Bodies are cached and shown to everyone in the room**; all members can read the repos anyway. Served by an authenticated, room-members-only endpoint, not in the snapshot or SignalR payloads. Install the app only on repositories every member may read. |
| Rendering | GitHub-rendered HTML (`application/vnd.github.html+json`), re-sanitized on the server, in a scrollable, collapsible region under the title. Title is an external link with `rel="noopener noreferrer"`. |
| Images | **v1: placeholder link** ("image, open on GitHub"). Optional later: same-origin image proxy (G8) because private-repo image URLs are short-lived. |
| Freshness | "Refresh from GitHub" button plus an automatic conditional refresh when a story is selected for voting. **Webhooks off** (public endpoint needed; Azure only, optional chunk). |
| Write-back of the estimate | **Optional, default off, needs approval**; requires Issues *write*, which the org owner must re-approve. |
| Cost | No new paid Azure service. Key Vault secret reads are about $0.03 per 10,000 operations. |

---

## 2. Authentication and access

### 2.1 GitHub App or OAuth App

Facts from the official docs ("Differences between GitHub Apps and OAuth apps", "Scopes for OAuth apps",
"Generating a user access token for a GitHub App"):

| | GitHub App | OAuth App |
| --- | --- | --- |
| Access to issues | Permission **Issues** (read or write), nothing else needed | Scope **`repo`** is required for private issues, which "grants full access to public and private repositories including read and write access to code..." |
| Organization membership | Organization permission **Members: read** (see 2.2) | Scope `read:org` or `user` (verify exact scope names if ever chosen) |
| Repository control | Account owners choose which repositories the app is **installed** on | Token reaches everything the user can reach, limited by scope |
| Token lifetime | User token expiring by default: **access token 8 hours, refresh token 6 months**; installation token **1 hour** | Long-lived by default; expiring is an opt-in |
| Rate limit | User token: the user's own **5,000/hour**. **Installation token: minimum 5,000/hour, scaling up to 12,500** with repositories (over 20) and org users (over 20); 15,000 on Enterprise Cloud | The user's own 5,000/hour |
| Callback URLs | Up to **10**; wildcard matching is configurable | Wildcard matching on for apps created before 3 Aug 2026; `redirect_uri` must match |
| Restrict to one org | **Private registration: "can only be installed on the account that owns the app. Only members of the organization that owns it can authorize it."** | Org policies can restrict, but anyone can still authorise unless the org blocks it |
| Webhooks | Built in, app-level (optional) | Per repository, extra scope |

**Recommendation: GitHub App, owned by the organization, registered "Only on this account".** The deciding facts:
an OAuth App can only read private issues by holding `repo` (read and write on all code the user can reach); a
GitHub App asks for Issues read-only on repositories the org owner chose, and GitHub says apps are preferred
("fine-grained permissions, give more control over which repositories the app can access, and use short-lived
tokens"). A leaked secret exposes issue text and the member list only, for installed repositories only.

Consequences the team must understand (repeated in the README when the feature lands):

1. **The app must be installed on the org** with the repositories selected. "The app can only access resources in
   an account where it is installed." For a private app only "organization owners and app managers" see the
   Install button (official wording), so an org owner does this once.
2. **A user authorises the app once** (GitHub shows a consent screen on first sign-in): "each member will need to
   authorize the app before the app can act on their behalf."
3. **SAML SSO organisations:** users must start an active SAML session before authorising, otherwise org
   resources are invisible; the 403 page mentions it (2.2).
4. A **user token** is the intersection of user and app access; an **installation token** is "all repositories
   the installation was granted access to" regardless of who asks. Section 2.4 explains why using the installation
   token for reads is acceptable *here*.

Not recommended: personal access tokens (GitHub: never use a PAT or password to authenticate an app).

### 2.2 Membership gate: only org members may use the app

**Three layers, so one mistake is not enough:**

1. **Registration.** The app is private and owned by the org. GitHub's documented effect: only members of the
   owning organization can authorise it, so a stranger cannot even complete the consent step. (This is the
   outermost gate, but it is not enough alone: it is checked when authorising, not on every later request, and
   membership can be removed afterwards.)
2. **Sign-in check (authoritative).** In `OnCreatingTicket`, with the user's fresh token, call
   `GET /user/memberships/orgs/{org}` (`{org}` is `GitHub:Organization`).
   - Verified from the docs: "Get an organization membership for the authenticated user"; accepted token types
     per the permissions table: **user access token only** (not installation token), required permission
     **Organization "Members": read**, no additional permissions; statuses `200`, `403`, `404`; "If the authenticated
     user is an active or pending member of the organization, this endpoint will return the user's membership.
     If the authenticated user is not affiliated with the organization, a 404 is returned. This endpoint will
     return a 403 if the request is made by a GitHub App that is blocked by the organization."
   - Response fields used: `state` (`active` or `pending`), `role` (`admin`, `member`, `billing_manager`),
     `organization.login`.
   - **Decision table (fail closed):**

     | Response | Result |
     | --- | --- |
     | `200`, `state = active`, `role` in `admin`, `member`, and `organization.login` equals the configured org (case-insensitive) | allowed |
     | `200`, `state = pending` | refused: "You have been invited to {org}; accept the invitation on GitHub, then sign in again." |
     | `200`, `role = billing_manager` | refused by default (a billing manager is not a code member; Q23; **verify in spike** what repository access that role has) |
     | `404` | refused: not a member of {org} |
     | `403` | refused: the org blocks the app, or SAML SSO needs an active session; message names both |
     | network error, `5xx`, rate limit | refused with "GitHub could not be reached, try again"; never allowed by default |

   - Why this endpoint and not `GET /orgs/{org}/members/{username}`: the latter also takes user tokens and needs
     Members read, but its doc defines `204` (requester is a member and the user is a member), **`302` "if requester
     is not an organization member"** and `404` ("requester is an organization member and user is not"). The
     `/user/memberships` call needs no username and has a clearer `404`. Both need the same permission.
3. **Re-check while signed in (revocation).** The session cookie is absolute-8-hours; additionally a background
   service re-checks every **15 minutes** each user with a recent session or a live SignalR connection, using the
   **installation token**: `GET /orgs/{org}/members/{login}` (documented for installation tokens too, Members: read).
   `204` keeps the user, `404` revokes, **anything else (302, 403, 5xx, rate limit) is "unknown": keep, log, and
   retry on the next tick**. A user last confirmed more than 2 hours ago who cannot be re-confirmed must sign in
   again. **(verify in spike)** what an installation token gets from this endpoint for a concealed (private) member and
   whether `302` appears; the endpoint doc defines `302` and `404` in terms of "requester is an organization
   member", which is not spelled out for an app installation. The `HttpClient` for this call does not follow
   redirects.
   - **If the spike shows installation tokens cannot answer this**, the fallback (default) is no periodic check:
     the 8-hour absolute session is the revocation bound (a removed member loses access at the latest at the next
     sign-in, within 8 hours). The heavier alternative (store encrypted user tokens and call
     `GET /user/memberships/orgs/{org}` with each member's own token every 15 minutes, as the first version of this
     plan did) is *not* recommended unless crowndog wants minutes-level revocation without installation tokens (Q29).
   - Renamed accounts: the periodic check uses the stored `login`; a renamed user gets `404`, is revoked and signs
     in again, which refreshes the login. That fails closed and is acceptable.

**What "revoked" does:** `User.MembershipState = Revoked`; the cookie's `OnValidatePrincipal` rejects the session on
the next request (it reads the user's state from a 60-second in-memory cache backed by the database); hub
connections receive `accessRevoked` and are closed, and every hub method re-checks the state (**verify in
implementation**: the supported way to abort a SignalR connection from the server is to track connections per user
and call `Context.Abort()` from a hub call or to reject on next invoke). Their participant rows stay (history,
votes) and show as offline. If the revoked user was the facilitator, nothing special happens: anyone takes over
(3.3). Re-joining the org and signing in again restores access and the same participant.

**What a non-member sees:** the callback redirects to `/access-denied?reason=...`, and the server serves that
route (the Angular shell) **with HTTP status 403**, no session cookie issued. The page says, in plain words:
"This app is only for members of the {org} GitHub organization. You are signed in to GitHub as @{login}, who
isn't an active member." with the reason-specific line from the decision table, "Sign in with a different account"
and "Try again". `/api/*` calls without a valid session return `401`, with a revoked session `403` and a problem
type `not-an-org-member`. The org name shown comes from configuration (public, not secret).

**Configuration and startup guard:** `GitHub:Organization` must be set and match `^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$`;
in `Production` startup fails if it is empty (no default, no guess). Tests use the obviously fake `fake-org`.

### 2.3 ASP.NET Core flow

- **Schemes.** Default scheme `Cookie` (the app's own session), challenge scheme `GitHub`.
  `builder.Services.AddAuthentication(...).AddCookie(...).AddOAuth("GitHub", ...)`. The existing
  `ParticipantTokenHandler` stays until chunk G2 removes it.
- **Built-in handler, not a package.** The Microsoft docs list third-party packages for other providers
  (AspNet.Security.OAuth.Providers, OpenIddict). `AspNet.Security.OAuth.GitHub` 10.1.0 (8 Nov 2026, targets
  .NET 10) exists, but its own README now says "developers are encouraged to use the OpenIddict client for new
  applications". GitHub's endpoints are three URLs and two JSON calls, so the built-in `AddOAuth` is enough and
  adds no dependency. Alternative is Q11.
  - `AuthorizationEndpoint = https://github.com/login/oauth/authorize`
  - `TokenEndpoint = https://github.com/login/oauth/access_token`
  - `UserInformationEndpoint = https://api.github.com/user`
  - **`UsePkce = true`.** Microsoft documents the default as `false`; GitHub says PKCE is "strongly recommended"
    and only `S256` is supported (ASP.NET Core's handler sends S256).
  - `CallbackPath = /api/auth/github/callback`
  - No `Scope` entries: GitHub Apps do not take scopes; permissions come from the app registration.
  - **`SaveTokens = false`** and the tokens are **not stored anywhere**.
  - `OnCreatingTicket` (the only place the user's token exists): (1) `GET /user` (works with a scope-less token;
    returns `id`, `login`, `name`, `avatar_url`); (2) the **membership check of 2.2**; (3) if allowed, upsert the
    `User` row **by the numeric `id`** (GitHub: "never use identifiers that can change over time, including user
    handles... or email addresses"); (4) best-effort revoke the user token (`DELETE /applications/{client_id}/token`;
    **verify in spike**; otherwise it simply expires after 8 hours) and drop it; (5) issue the cookie with claims
    `sub` (our user id) only. If refused, no cookie is issued and the user is redirected to the 403 page.
  - No email is requested (no account permission), so no email is stored.
- **Endpoints (all under `/api/auth`):**
  - `GET /github/login?returnUrl=/r/ABC234`: challenge. `returnUrl` must be a local path (rejects `//`, `\`,
    schemes); this is the open-redirect check. A plain link navigation, so the CSP `form-action 'self'` does not
    interfere with the redirect to github.com.
  - `GET /github/callback`: handled by the handler.
  - `GET /me`: `{ id, login, name, avatarUrl, organization }`.
  - `POST /logout`: delete the cookie. Nothing to delete at GitHub. Logout does not remove the user's
    authorisation of the app; that stays in their GitHub settings.
- **Cookie session.** `HttpOnly`, `Secure` (always in Azure; the repo already has the `RequireHttps` setting),
  `SameSite=Lax` (the OAuth callback is a top-level GET, which Lax allows), **absolute 8 hours, no sliding** (Q24).
  Name `pp_session`. The per-room `pp_<code>` participant cookies are removed in G2. When the session ends the
  app shows "Your session ended, sign in again" and returns to the same room.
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

### 2.4 The app's own credential: installation access token

Used for **issue fetches and the 15-minute membership re-check**, never for anything a user typed beyond a parsed
`owner/repo/number`.

- **Flow (official docs, "Generating a JSON Web Token" and "Authenticating as a GitHub App installation"):**
  1. Sign a JWT with the app private key, **RS256**, claims `iat` (60 seconds in the past, for clock drift), `exp`
     (**no more than 10 minutes** ahead) and `iss` (the app's **client ID**, which GitHub recommends over the app
     ID). `Authorization: Bearer <jwt>` is mandatory for JWTs.
  2. Find the installation once: `GET /orgs/{org}/installation` (documented) with the JWT; cache the id. Verify the
     installation's `account.login` equals `GitHub:Organization` and log `repository_selection`.
  3. `POST /app/installations/{id}/access_tokens` with the JWT returns a token that "will expire after 1 hour".
  4. Cache the token **in memory only**, refresh when under 5 minutes remain, single-flight (one `SemaphoreSlim`;
     there is one instance), and regenerate once on a `401`.
  - Signing needs only `System.Security.Cryptography.RSA` and base64url: about 30 lines and no new package; tests
    verify the JWT against the public key.
- **Optional narrowing:** the token request accepts `repositories` and `permissions` to narrow a token. Not used by
  default (more parameters, little gain); an easy hardening if the install is ever broader than needed.
- **Why an installation token is acceptable for reads here.** GitHub's best practices say an app acting for a user
  "should always use a user access token instead of an installation access token", because otherwise a user may
  see what they should not. That risk is the one crowndog removed: **every org member may read every repository
  where these issues live.** The remaining control is the install itself, so: install on the **selected
  repositories that hold estimation issues** (not "All repositories") and accept only links whose owner is the
  configured org (Q22, Q25). Anyone who pastes a link to an installed repo gets its issue; that equals what GitHub
  already allows them.
- **Why not the facilitator's token** (the first plan): it needed encrypted token storage, refresh with a
  single-use refresh token, a reconnect state, and a decision for every facilitator swap. **Why not "any
  member's token":** same costs, plus a per-viewer failure mode when someone's token expired.
- **Rate limit:** the installation has its own bucket: minimum 5,000 requests/hour, shared by the whole org's use of
  the app, rising with repositories and users up to 12,500 (15,000 on Enterprise Cloud). A 30-story session costs
  about 30 requests, `304`s are free. The shared bucket means one noisy user could starve the others, so the
  per-user limiter on add, bulk and refresh matters (section 9).
- **SAML:** user tokens are subject to SAML sign-in; whether installation tokens are affected is **not confirmed
  in a doc I read (verify in spike)**.
- Never log tokens, `Authorization` headers, the JWT, or the OAuth `code` and `state` query values (G1 test checks
  the request-logging middleware).

### 2.5 Secrets and callback URLs

- **Two separate GitHub App registrations**, both owned by the org: *dev* (callbacks for localhost) and *prod*
  (callbacks for Azure). A leaked dev secret then cannot sign anyone into production, and production never needs
  `localhost` callbacks. (An org can own several apps; names must be unique, for example `<org>-planning-poker-dev`.)
- **Configuration keys** (non-secret defaults in `appsettings.json` are empty): `GitHub:Organization`,
  `GitHub:ClientId`, `GitHub:ClientSecret`, `GitHub:PrivateKey` (the PEM text, or its base64), plus (tests only)
  `GitHub:AuthorizeEndpoint`, `GitHub:TokenEndpoint`, `GitHub:ApiBaseUrl`. The installation id is discovered, not
  configured.
- **Local:** `dotnet user-secrets set "GitHub:ClientId" ...`, `"GitHub:ClientSecret"`, `"GitHub:PrivateKey"` and
  `"GitHub:Organization"` on the API project (same mechanism as the connection string). README gets the commands
  with placeholders only; a helper reads the PEM from a file path you pass so the key is never pasted into a
  shell history line. `.env.example` is not touched (secrets never go in `.env`, which is for the database).
- **Azure:** App Service application settings `GitHub__Organization`, `GitHub__ClientId`, `GitHub__ClientSecret`,
  `GitHub__PrivateKey`. Microsoft's recommendation for production secrets is Key Vault, via a reference such as
  `@Microsoft.KeyVault(VaultName=<vault>;SecretName=<secret>)` with the app's managed identity holding the
  *Key Vault Secrets User* role. If a reference fails to resolve, the literal reference text is used as the value,
  so a startup check (`CheckProductionSettings`, already present) must fail when the client secret or private key
  is empty or starts with `@Microsoft.KeyVault(`. Storing a multi-line PEM as a Key Vault secret is expected to work
  (**verify in spike**, including the secret size limit); base64 on one line is the fallback.
- **Callback URLs to register** (GitHub allows up to 10; leave wildcard matching **off**; GitHub warns it lets an
  attacker send codes to any subdomain or subdirectory; fragments in callback URLs stop being accepted on
  1 Feb 2027, so none are used):
  - dev app: `http://localhost:4200/api/auth/github/callback` (through the Angular proxy) and
    `http://localhost:5080/api/auth/github/callback` (API directly). GitHub's OAuth docs recommend the loopback
    literal `127.0.0.1` over `localhost`; if `localhost` is rejected in the spike, switch to `127.0.0.1`.
  - prod app: `https://<app-name>.azurewebsites.net/api/auth/github/callback`, and the custom domain's equivalent
    when one exists.
- **Webhook "Active" unchecked** on both registrations unless the optional webhook chunk is approved. Private key
  generated once per app (the registration page offers "Generate a private key"); rotate by adding a second key,
  switching the secret, deleting the old key.
- **No tunnels, ever, from the box.** GitHub redirects the *user's browser* to the callback, so a real sign-in
  needs a browser on the user's own machine, `localhost` works there, and nothing is exposed. The box has no
  browser and holds no real secret, so **every automated test uses a fake GitHub (section 8)** and a real
  end-to-end sign-in is a manual check by crowndog (section 13).

### 2.6 The G1 spike: what was settled, and what only real GitHub can settle

Chunk G1 was built without any real GitHub access (the box has no browser and no secrets, and unauthenticated calls
to `api.github.com` from it are limited to 60 an hour). Each item below is either **settled** (by the official docs
re-read on 4 December 2026, or by a test that runs in the repository) or **open** (needs crowndog's real dev app).
The code handles every open item fail-safe, so none of them can let a non-member in.

| # | Item | Status | Finding |
| - | ---- | ------ | ------- |
| 1 | What an installation token gets from `GET /orgs/{org}/members/{login}` for a public member, a concealed member and a non-member | **Open** | The docs say: `204` if the requester is an organization member and the user is a member; `302` if the requester is not an organization member; `404` if the requester is a member and the user is not. Whether an installation token counts as "the requester is a member" is not stated. The code treats `204` as confirmed, `404` as removed and **everything else (including `302`) as unknown**: the user keeps the session until the 2-hour grace ends, then signs in again. Worst case if installation tokens always get `302`: everyone is asked to sign in again every 2 hours, nobody is let in wrongly. **Manual check in the README (step 6): the log line after one re-check.** If it is `Redirected`, the fallback is Q29 (accept the 8-hour bound) and the grace rule is switched off for that case. |
| 2 | Are installation tokens affected by SAML SSO enforcement? | **Open** | Not stated in the docs read. At sign-in, a SAML-protected organization that has not authorized the session makes the membership call answer `403`, which is shown as "did not allow this sign-in" (reason `blocked`); the re-check treats `403` as unknown. Ask crowndog whether the organization uses SAML. |
| 3 | `role` values for billing managers and outside collaborators on `GET /user/memberships/orgs/{org}` | **Settled (docs), outside collaborators open** | The response schema's `role` enum is `admin`, `member`, `billing_manager`; `state` is `active` or `pending`. Billing managers get their own refusal page; any other value is refused as "could not check". An outside collaborator is not an organization member; the endpoint is expected to answer `404`, which is refused as "not a member". Either way the result is a refusal. |
| 4 | `DELETE /applications/{client_id}/token` revokes a GitHub App user token | **Settled (docs), live call open** | Docs: Basic authentication with the client ID and client secret (an `Authorization: Bearer` header would replace it), JSON body `{"access_token": ...}`, `204` on success, `422` when spammed; the page says the endpoint works for both `gho_` (OAuth app) and `ghu_` (GitHub App) tokens. The client sends exactly that and never fails the sign-in if it errors (best effort; the token expires in 8 hours anyway because "Expire user authorization tokens" is on). The fake GitHub verifies the Basic header and the body. |
| 5 | Fields returned with `application/vnd.github.html+json` (section 5.1) | **Settled (docs and fake), live call open; done in G4** | Docs ("Get an issue", re-read 4 December 2026): `raw+json` (the default) returns `body`, `html+json` returns `body_html` **instead of** `body`, `full+json` returns both. Required response fields are `id`, `node_id`, `number`, `state`, `html_url`, `title`, `updated_at` (and others the app ignores); a pull request is an issue that has a `pull_request` key, and `repository` is **not** guaranteed, so duplicates are keyed on the issue `id`. Status codes: `200`, `301` (transferred), `304` (`If-None-Match` matched the `ETag`), `404`, `410` (deleted). The fake GitHub answers all of these and records the request headers; Playwright and xUnit assert that the app sends `Accept: application/vnd.github.html+json`, `X-GitHub-Api-Version`, a `User-Agent`, the installation token, and `If-None-Match` on refresh. Open for the real app: whether an issue in a private repository the installation can see returns `body_html` with image URLs that carry a `jwt` (section 6.3; G4 does not show images). |
| 6 | The `redirect_uri` through the Angular dev proxy, `localhost` versus `127.0.0.1`, and the avatar host | **Settled by test; avatar host open** | The proxy does not rewrite the `Host` header, so the API builds `http://localhost:4200/api/auth/github/callback` and GitHub is sent exactly that (Playwright asserts the `redirect_uri` the fake received). Behind a TLS-terminating proxy the scheme comes from `X-Forwarded-Proto` when `Security:ForwardedHeaders` is on (xUnit asserts `https://...`). GitHub matches callbacks exactly, so register `localhost` URLs and always browse at `localhost`, never `127.0.0.1`. Avatar host: `avatars.githubusercontent.com` (community posts; the docs show the field but not the host). The CSP allows only that host, the UI uses an `<img>` only for URLs under it, and a failed load falls back to a letter avatar, so a wrong guess costs a letter, not a broken page. |
| 7 | Multi-line PEM in a Key Vault secret | **Settled (docs)** | Key Vault secrets can be 25 KB; multi-line values need `--file` and come back with literal `\n`. `GitHub:PrivateKey` therefore accepts the PEM, the PEM with literal `\n`, or the **base64 of the `.pem` file** (the documented way; about 2 KB), all covered by tests. Production refuses to start when a value is still an unresolved `@Microsoft.KeyVault(...)` reference. |
| 8 | SignalR server-side abort of a user's connections | **Deferred to G2** | Hub connections are still bound to participant tokens, not users, so there is nothing to abort yet. G1 ships the seam (`ISessionRevocationListener`, called when the re-check revokes someone, nothing registered); G2 registers the listener that sends `accessRevoked` and closes the connections. |

Two things the G1 build found that the plan had not foreseen:

- ASP.NET Core's own request logging (`Microsoft.AspNetCore.Hosting.Diagnostics`) writes the full URL of every
  request at Information level, which includes the one-time `code` and the `state` of the OAuth callback. G1 turns
  that category down to Warning in `appsettings.json` and `appsettings.Development.json`; the app's own request log
  line has the path only. A test signs in with a logger attached and asserts that no code, state, token, client
  secret or key text appears anywhere.
- The OAuth handler's correlation cookie defaults to `SameSite=None`, which browsers drop on plain `http://localhost`,
  so sign-in would loop. G1 sets it to `Lax` (the callback is a top-level GET navigation, which carries Lax cookies).

---

## 3. Identity in rooms

### 3.1 What happens to anonymous rooms and the facilitator token

Options:

- **A. Replace (recommended).** Sign-in is required to create or join. The facilitator token, the per-room
  participant cookie, the "save your token" panel, the `Authorization: Bearer <token>` path and the anonymous
  join form are removed. One identity path, one test matrix, and recovery on a new browser comes free (sign in
  again). With "only org members may use the app" (2.2) this is also the only option that keeps the rule true:
  an anonymous join path would be a way around the gate.
- **B. Keep as an option** (anonymous join for people without GitHub accounts). Rejected: it contradicts the
  org-only rule, and every feature (name, avatar, issue fetching) would need a second branch.

Nothing is deployed yet (`docs/plan.md`: "No deploy until you ask"), so there is no production data to migrate.
Q17 asks crowndog to confirm; the default is that local development databases are throwaway.

**Staged so nothing breaks mid-way:** G1 adds sign-in beside the existing token flow (both work); G2 and G3 switch
rooms to identity and delete the token path together.

### 3.2 Model changes (EF Core migration in G1 and G2)

```text
User               Id (guid), GitHubUserId (bigint, unique), Login, Name?, AvatarUrl,
                   OrgRole (Member | Admin), MembershipState (Active | Revoked), MembershipCheckedAt,
                   CreatedAt, LastLoginAt
Room               + CreatedByUserId (FK User, nullable only for legacy rows; informational, NOT authority)
Participant        + UserId (FK User, nullable only for legacy rows)
                   unique (RoomId, UserId) where UserId is not null
                   TokenHash becomes nullable, then is dropped in the cleanup migration
                   unique (RoomId) where Role = Facilitator        -> exactly one facilitator per room
FacilitatorChange  Id, RoomId, At, Kind (Created | Assigned | TookOver), FromParticipantId?, ToParticipantId,
                   ByParticipantId                                  -> the audit trail (3.3)
```

There is **no token table** any more (changes since fc7163c, item 4).

- **Facilitator** = the participant whose `Role` is `Facilitator` and whom `Room.FacilitatorParticipantId` points
  at (both exist today). The role is set for the creator at room creation and then **moves** (3.3). Permission code
  and tests keep using `Participant.Role`, so they change very little. The creator has no special standing after
  creation; `CreatedByUserId` is only for the "my rooms" idea and history.
- **Join** is `POST /api/rooms/{code}/join` by a signed-in org member with `{ role: Voter | Observer, passphrase? }`.
  The display-name field disappears. Joining again resumes the same participant (unique `(RoomId, UserId)`),
  replacing today's "voting from a second browser needs the token". The optional room passphrase keeps working
  unchanged (a room can still be limited to people who were given the passphrase; Q30).
- **Display name and avatar.** `DisplayName` is refreshed from GitHub at each sign-in: `name` if set, else `login`.
  `ParticipantInfo` and `YouInfo` gain `login` and `avatarUrl`; the header shows avatar plus name (it already
  shows an avatar letter), and the Players list shows the avatar with the name, `login` in a tooltip and
  `aria-label`, so two people called "Alex" are distinguishable. Q5: no manual name override.
- **Avatar images** come from GitHub's avatar host; CSP `img-src` gains exactly that host **(verify in spike which
  host `avatar_url` uses; expected `avatars.githubusercontent.com`)**.
- **History and export** keep working: votes already point at participants; exports gain GitHub login and the
  facilitator changes. The existing `DisplayName` stays on the participant row as a snapshot for history.
- **Legacy rows** (rooms and participants created before G2): the migration keeps them, `UserId` and
  `CreatedByUserId` stay null, and such rooms answer "This room was created before sign-in with GitHub and is
  archived" (no one can authenticate as a legacy participant). Data stays in the database for manual inspection,
  consistent with the "keep indefinitely" decision.
- **Retention** (indefinite, decided earlier) applies to users, rooms, votes and cached issue text. There are no
  tokens to delete. A "delete my data" action is listed as a follow-up.
- **Optional later:** a "My rooms" list on the landing page. Not in scope; it is the natural next feature once
  identity exists.

### 3.3 Facilitator: anyone, easy to swap

Requirement from crowndog: the facilitator can be anyone and should be easy to swap between. The users are all
trusted org members, so the design is the **simplest one that cannot leave a room without a facilitator**.

**Rules**

1. Exactly one facilitator per room, always (the filtered unique index in 3.2 is the last guard).
2. **Take over:** any participant of an open room can become the facilitator with **one click**, at any time,
   whether the current facilitator is online or not. No approval from the current facilitator, **no confirmation
   dialog**. Voters and observers alike; an observer who takes over becomes a facilitator, and facilitators vote
   (as today: "Facilitator may also vote").
3. **Assign:** the current facilitator can make **another online player** the facilitator with one click
   ("Make facilitator" on that player's row). Only the current facilitator may assign others; everyone may take
   over for themselves. The target must be online (a handover to someone away would strand the room until they
   notice); the server answers `409` if the target went offline meanwhile.
4. The previous facilitator becomes a **Voter** (their votes in the current round are untouched; they lose the
   facilitator controls immediately). They get the same one-click "Take over" to undo it.
5. A change is allowed in any round state (voting, revealed, between stories), but not in a **closed** room.
6. **Idempotent:** taking over when you already are the facilitator is a `200` no-op with no event.
7. **Concurrency:** the change runs in one transaction that locks the room row (the existing per-room gate
   pattern), so two simultaneous take-overs resolve to a clear last-writer-wins, both are logged, and the
   database never holds two facilitators (the swap demotes before it promotes, in two saves in one transaction,
   because the unique index is checked per statement).
8. **Offline facilitator:** nothing happens automatically (no auto-promotion, no timers, no election). Players see
   "Ada is offline" on the facilitator row and the **Take over** button gets primary emphasis and the text
   "Facilitator is offline. Take over". Anyone may click. This also covers a revoked member (2.2) and a closed
   laptop.
9. **Rate limit:** one change per user per 3 seconds (stops accidental double-clicks and ping-pong), reusing the
   existing rate limiter.

**API and realtime**

- `POST /api/rooms/{code}/facilitator` with `{}` (take over) or `{ participantId }` (assign). Authorised by room
  participation and the rules above; antiforgery as for all POSTs. Returns the new snapshot.
- SignalR event `facilitatorChanged { fromParticipantId, toParticipantId, byParticipantId, kind, at, revision }` to
  the room group, and the snapshot's `facilitatorParticipantId` and roles update, so every client flips its
  controls without reloading. Clients re-render on the event even if a request of the old facilitator was in
  flight: that request fails with `403` and the UI shows "{Name} is now the facilitator".
- The **audit line** is stored (`FacilitatorChange`) and shown in the room: a short "Activity" list under the
  Players panel with the last few entries ("10:42 Grace took over from Ada", "10:31 Ada made Grace the
  facilitator"), plus a screen-reader announcement (`aria-live="polite"`) for everyone at the moment of change.
  Exported with the room data.

**UX**

- **Players panel:** the facilitator row carries a "Facilitator" badge (already designed). For the current
  facilitator, every other **online** player row gets a text button **Make facilitator** (accessible name "Make
  {name} the facilitator"). For everyone else, a **Take over as facilitator** button sits at the top of the Players
  panel. On a phone the same buttons are in the Players sheet; no hidden hover-only controls.
- After a change the focus stays on the control that was used or moves to the new facilitator row; the "Activity"
  list updates and the live region announces it.
- No modal, no countdown, no "are you sure". Reversing a mistake is the same single click for the other person
  (the audit line shows who to ask).
- Facilitator-only UI (Flip, Re-vote, Clear votes, + New, deck, timer, Close) appears and disappears reactively.
  An open delete confirmation or add-dialog on the old facilitator's screen is closed with a short message.

**Interaction with other parts of this plan**

- Fetching uses the app's installation token (2.4), so **a swap never changes whose GitHub access is used**.
  `Story.FetchedByUserId` just records who clicked Refresh or Add.
- Add, refresh, delete and bulk paste check `Role == Facilitator` at call time, so a former facilitator's stale
  tab cannot keep adding stories.
- Membership revocation of the facilitator (2.2) needs no special case.

Q4 and Q26 to Q28 in section 12 cover the defaults.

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
                   BodyHtml          nvarchar(max)?   sanitized, capped at 256 KB (Q19)
                   BodyTruncated     bit
                   BodyVersion       int              bumps when the body changes (client cache key)
                   IssueEtag         nvarchar(200)?
                   IssueUpdatedAt    datetimeoffset?  from GitHub
                   FetchedAt         datetimeoffset?
                   FetchedByUserId   guid?            who clicked Add or Refresh (audit only)
                   FetchStatus       Ok | NotFound | Gone | Error   (+ message)
       unique index (RoomId, GitHubRepoId, IssueNumber) where Source = GitHubIssue   -> duplicate detection
```

(`IsPrivateRepo` and the `NoAccess` status from the first version are gone: with the org-wide access rule there is
no per-viewer difference to record.)

- `ExternalKey` = `owner/repo#123`, `ExternalUrl` = GitHub's own `html_url` from the response (GitHub: don't build
  or parse URLs yourself; use `html_url` and `number`). `Title` is the issue title, refreshed on refresh.
- Store **sanitized HTML only**, not the raw markdown (smaller, and exactly what is displayed). Raw markdown is
  re-fetchable.
- **The body is cached once and shown to the whole room** (crowndog's privacy decision, 5.3). It is still **not**
  part of `RoomSnapshot` or any SignalR payload (a 256 KB body times 30 stories would bloat every reconnect).
  `StoryInfo` gains `source`, `externalKey`, `externalUrl`, `issueState`, `issueKind`, `hasBody`, `bodyVersion`,
  `fetchStatus`. The body is loaded with `GET /api/rooms/{code}/stories/{id}/body`, authorised by "the caller is a
  participant of that story's room", with `ETag` = `bodyVersion`. SignalR events carry `bodyVersion` so clients
  refetch only when it changes.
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
| a github.com link whose owner is **not the configured organization** | rejected: "Only issues in {org} can be added" (default; Q25) |

- **Never fetch a user-supplied URL.** The server extracts `owner`, `repo`, `number` with strict patterns (owner:
  `^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$`; repo: `^[A-Za-z0-9._-]{1,100}$`, not `.` or `..`; number: positive int32)
  and builds `https://api.github.com/repos/{owner}/{repo}/issues/{n}` itself. That removes SSRF and path
  injection by construction.
- **Validation order** (single add, current facilitator only, room open): parse, check room limits (max 500 stories per
  room), check duplicate by `(owner, repo, number)` before any network call (case-insensitive slug match; the
  unique index on repo id is the final guard after fetch), fetch, store, broadcast `storiesChanged`.
- **Duplicates:** refused with "Already in this room as story N" and a button to select that story. The same issue
  in two *different* rooms is fine.
- **Errors, in plain words:** not found *or the app cannot see that repository* (GitHub returns 404 for private
  resources the token cannot see, so the two are indistinguishable: the message says "Not found, or the app is not
  installed on {repo}. Ask an org owner to add the repository to the app's installation."); `410` deleted or
  issues disabled; `301` moved (follow it, record the new slug); rate limited (show the reset time from
  `x-ratelimit-reset`); GitHub unavailable.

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
- Cost per bulk add: one REST call per link against the installation's shared budget (5,000 per hour or more, 2.4). A GraphQL variant (one
  query with 30 aliased issues) is a possible optimisation if the limit ever matters; not planned.
- The request also counts toward the app's own per-user rate limit (`Security:RateLimits`) so one member cannot use
  up the org's shared budget.

**Reordering, deleting, skipping, Clear votes** are unchanged; Delete still requires "no votes". Deleting an issue
story removes the cached body.

---

## 5. Fetching issues

### 5.1 Whose credential, and what it means

Every add and refresh uses **the app's installation access token** (2.4), not a person's token. It can read the
issues of the repositories the org owner selected when installing the app, public or private. The facilitator
(whoever it is this minute) only *triggers* the call. Request shape (the API version value is the one the current
docs show; **verify** it when implementing):

```http
GET https://api.github.com/repos/{owner}/{repo}/issues/{number}
Authorization: Bearer <installation access token>
Accept: application/vnd.github.html+json
X-GitHub-Api-Version: 2026-03-10
User-Agent: planning-poker
If-None-Match: <stored etag>        (on refresh)
```

- Docs: the `html+json` media type "returns HTML rendered from the body's markdown. Response will include
  `body_html`"; `full+json` returns `body`, `body_text`, `body_html`. Chosen: **`html+json`** (smaller than full).
  **(verify in spike)** which other fields come with it (`title`, `number`, `html_url`, `state`, `pull_request`,
  `updated_at`, `repository`).
- Required permission for this endpoint (docs table "Permissions required for GitHub Apps"): **Issues: read**.
- Status handling is the one documented for "Get an issue": `301` transferred (follow, update slug), `304` not
  modified, `404` not found or not visible to the installation, `410` gone. `403`/`429` with
  `x-ratelimit-remaining: 0` or `retry-after` are rate limits.
- `FetchedByUserId` is recorded for audit.
- **Facilitator-only authority stays**: only the current facilitator adds or refreshes, which keeps the shared
  rate-limit budget from being spent by every participant, and the server only ever requests
  `api.github.com/repos/{owner}/{repo}/issues/{n}` for a parsed, org-restricted `owner/repo/number`.
- **Fallback if the spike is unhappy with installation tokens** (for example, SAML blocks them): use the acting
  facilitator's user token for fetches, which brings back the token store of the first plan. Not expected, not
  planned.

### 5.2 Rate limits, ETags, refresh versus webhooks

Facts (docs "Rate limits for the REST API", "Best practices for using the REST API"):

- An **installation token has its own budget: minimum 5,000 requests per hour**, scaling up with repositories
  (more than 20) and org users (more than 20) to at most 12,500; 15,000 on Enterprise Cloud. The budget is
  **shared by the whole org's use of the app**.
- Secondary limits: no more than **100 concurrent requests**; **900 points per minute** per REST endpoint (most
  GETs cost 1 point, writes 5); content creation is limited to about 80 per minute and 500 per hour. Honour
  `retry-after`, then `x-ratelimit-reset`, otherwise wait at least a minute.
- **Conditional requests:** a `304 Not Modified` response "does not count against your primary rate limit" when
  sent with proper authorisation. Every refresh therefore sends `If-None-Match` with the stored ETag, so an
  unchanged issue costs nothing.
- **Plan:** a 30-story session costs about 30 requests to add, then at most one conditional request per story
  per refresh; the 15-minute membership re-check (2.2) adds about one request per active user per tick (roughly
  100 per hour for 25 people). Far below 5,000.
- **Refresh model (default):** a **Refresh** button per issue story (facilitator) plus an automatic conditional
  refresh when a story is **selected for voting** if `FetchedAt` is older than 5 minutes (so the room votes on
  the current text). Both broadcast `storiesChanged` when the body or title actually changed (`BodyVersion`
  bump), and the board shows "Updated from GitHub 2 min ago".
- **Webhooks (optional, Azure only, default off, Q13).** A GitHub App can receive `issues` events for installed
  repositories, but the endpoint must be reachable from the internet, so it can only run on Azure (never from the
  box, no tunnels). It would need a public `POST /api/github/webhook`, `X-Hub-Signature-256` verification
  (HMAC-SHA256 over the raw UTF-8 body, constant-time compare, per GitHub's "Validating webhook deliveries"),
  `X-GitHub-Delivery` de-duplication, the 25 MB payload cap in mind, and a webhook secret in Key Vault. The
  **installation token needed to re-fetch the rendered HTML already exists** (2.4), so this is cheaper than in the
  first version, but it is still a public endpoint for little gain at this scale: chunk G10, optional.

### 5.3 Privacy of issue text

crowndog's decision: **every member of the organization can read the repositories where these issues live, and only
members can use the app.** So the privacy question reduces to two rules:

1. **Only org members reach the cached text.** Enforced by the membership gate (2.2) on every request plus the
   body endpoint's "caller is a participant of this room" check. Not available anonymously, not through the
   snapshot or SignalR (so a room code alone, or a leaked link, gives nothing), not in exports.
2. **Everything else in the room sees the same body.** No per-viewer GitHub check, no access cache, no
   "you don't have access" state, no viewer tokens, no facilitator confirmation, no private-repository notice.

What still needs saying plainly:

- **The installation is the access boundary.** The app reads whatever the org owner installed it on. Install it on
  **selected repositories that every member may read**, not on "All repositories" (Q22). If a repository restricted
  to a team is installed later, any member could paste a link to its issue and read it here although GitHub would
  refuse them. README and the manual checklist (section 13) say so.
- **The cached copy persists in Azure SQL indefinitely** (the retention decision), including after the issue is
  deleted or the app is uninstalled. Mitigation: automatic clearing of the body when a refresh returns `410`, or
  `404` after a previous success (the title stays so history stays readable), and a README note. (The manual
  "Remove cached text" button of the first version is dropped; it can be added in one small change if wanted.)
  Whether Azure SQL Database encrypts data at rest by default should be **verified in the Azure docs** before it
  is stated to users.
- Members who leave the org lose access at once for new requests and within 15 minutes on open sessions (2.2);
  what they already saw cannot be recalled.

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
   - every `<a>` gets `target="_blank"`, `rel="noopener noreferrer nofollow"` (`noreferrer` already withholds the referrer, and a `referrerpolicy` attribute would only make Angular's own sanitizer complain);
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

**Is the image proxy still needed after the privacy change? Yes for inline private images, but no longer for v1.**
What got simpler: authorising an image request is just "the caller is a participant of the room" (same as the
body), and the proxy fetches with the **installation token** (2.4), so there is no per-viewer token and no
per-viewer check. What did not change: signed private URLs still expire, so a stored URL cannot be embedded.

Options: (a) loosen `img-src` to the GitHub image hosts and accept expiry (private images break, third parties see
IPs); (b) same-origin image proxy; (c) an "image, open on GitHub" placeholder only.

**Default: (c) in v1, (b) as optional chunk G8 once crowndog says images matter** (Q12; flipped from the first
version, where the proxy was core). Reasons: the proxy is the largest piece of new attack surface in the plan
(an outbound fetcher), and an estimate rarely hinges on a screenshot you cannot open with one click; the title
link and "View on GitHub" are right there. The sanitizer already turns `<img>` into a link with the alt text, so
nothing external loads in v1 and the **CSP only gains the avatar host**.

**Image proxy (optional G8), if approved:**
- The sanitizer rewrites each `<img src>` to `/api/rooms/{code}/stories/{id}/media/{index}` and records the
  original URLs in a `StoryMedia` table (`StoryId`, `Index`, `OriginalUrl`).
- The endpoint requires room participation. If the stored URL is a `private-user-images` URL whose `jwt` is expired
  or fails, it re-fetches the issue HTML with the installation token (and `If-None-Match`) to obtain fresh signed
  URLs, then streams the bytes. For public-repo attachments it follows GitHub's redirect.
- **SSRF and abuse limits:** hosts allowlisted by exact name (`github.com`, `user-images.githubusercontent.com`,
  `private-user-images.githubusercontent.com`, `camo.githubusercontent.com`, `raw.githubusercontent.com`,
  `avatars.githubusercontent.com`), HTTPS only, redirects followed manually with the allowlist re-checked at every
  hop, 10 s timeout, 10 MB cap, no credentials sent to any host except `api.github.com`; response only if
  `Content-Type` is `image/png|jpeg|gif|webp` (**SVG is not served**); response headers `X-Content-Type-Options:
  nosniff`, `Content-Security-Policy: default-src 'none'; sandbox`, `Cache-Control: private, max-age=300`; the
  per-user rate limiter applies.
- **CSP result:** unchanged (`img-src 'self' data: https://avatars.githubusercontent.com`, avatar host to be
  confirmed; `connect-src 'self'` and `form-action 'self'` unchanged).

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
- **States:** loading skeleton; empty body ("No description provided."); gone or not found (each with the right
  next step, for example "ask an org owner to add the repository to the app"); truncated notice; image
  placeholders (6.3).
- Everyone in the room sees the same panel (voters and observers included; there is no per-viewer variant, 5.3).
  The result and voting UI below it is unchanged.
- History and exports include `externalKey` and `externalUrl` per story (CSV and JSON), never the body.

---

## 7. Optional: write the estimate back to the issue

**Not in v1, default off, needs approval before any work** (Q14).

- Mechanisms: add a comment (for example "Planning poker: **5** (consensus), 5 voters, room ABC234") or apply a
  label such as `estimate:5`. Both need the app permission **Issues: write** (docs permissions table:
  `POST .../comments`, `POST .../labels`, `PATCH .../issues/{n}`, `write`). Creating a label that does not exist
  needs the same.
- **Consequence for every installation:** when an app adds a permission, the org owner "will receive an email
  prompting them to review the new permissions. Until the user approves... their app installation will only
  receive the old permissions." So write-back means a second approval round by the org owner, and the read-only app
  is the one that is easy to approve. Recommendation if ever built: a **second GitHub App** (write) so the
  read-only app stays minimal, or a clearly separate opt-in.
- Settings: per room `WriteBack: None | Comment | Label` (default `None`), chosen by the facilitator, applied when
  the facilitator records a final estimate, written with the installation token, so the comment or label is **attributed to the app, not to a person** (attributing it to the facilitator would need a user token, which this plan deliberately does not keep), idempotent through a hidden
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
- **Test keys are generated per run** (an RSA key pair created in the test process; the fake GitHub holds the public
  half). No key, secret or PEM is committed, and fixtures use obviously fake values and the org `fake-org`.
- **xUnit** (with Testcontainers SQL as today):
  - URL and shorthand parser (table-driven valid and hostile inputs: other hosts, `@` tricks, unicode lookalikes,
    path traversal, huge numbers, newlines, markdown links, **owner not equal to the configured org**).
  - **Membership decision table** (2.2) through `WebApplicationFactory` and a stub GitHub handler: active member,
    admin, pending, billing manager, `404`, `403`, `5xx`, rate limit, mismatching `organization.login`, org name
    case differences; refusal leaves **no cookie** and redirects to the 403 route; the 403 route returns HTTP 403.
  - **Revocation:** the periodic checker with a fake clock and fake GitHub: `204` keeps, `404` revokes, `302`, `403`,
    `5xx` and rate limit are "unknown" (kept, logged), two hours without confirmation forces re-sign-in, a revoked
    user's cookie is rejected on the next request, hub connections get `accessRevoked` and are closed, a revoked
    facilitator's room can still be taken over.
  - **Installation-token client:** JWT header and claims (RS256, `iss` is the client id, `iat` in the past, `exp` at most 10 minutes
    ahead, signature verifies with the public key), installation discovery and org check, token cached until 5 minutes
    before expiry, **single-flight** under N parallel callers, one regeneration on `401`, token never logged.
  - `GitHubApiClient` with a mock `HttpMessageHandler`: `200/301/304/403+rate-limit/404/410/5xx`, request headers
    (`Accept`, `X-GitHub-Api-Version`, `User-Agent`, `If-None-Match`), `Retry-After` and `x-ratelimit-reset`
    handling, no redirect to another host.
  - Auth integration: sign-in creates a `User` by numeric id, cookie flags, no token in the cookie or the database,
    `returnUrl` open-redirect cases, state and PKCE present, forwarded-proto redirect URI, CSRF (a POST without the
    header is refused), absolute session expiry.
  - **Facilitator swap:** take over by voter and by observer; assign by the facilitator; assign by a non-facilitator
    refused; assign to an offline player refused (`409`); closed room refused; idempotent no-op; **two simultaneous
    take-overs leave exactly one facilitator** (and the filtered unique index rejects a manual second one); the former
    facilitator cannot add, flip or delete any more; audit rows and the `facilitatorChanged` hub event
    (contents and recipients); rate limit; facilitator offline then taken over; exports contain the changes.
  - Story endpoints: add, duplicate, non-facilitator refused, closed room refused, bulk partial results and
    order, **body endpoint: participant of the room gets it, member of another room and signed-out caller do not,
    `If-None-Match` works**, body is absent from the snapshot and hub payloads, refresh bumps `BodyVersion` only on
    change, `410` clears the body.
  - Sanitizer corpus (OWASP samples). If G8 is approved: image-proxy rules (host allowlist, redirect re-validation,
    content-type allowlist, size cap, SVG refused, expired JWT triggers re-fetch).
  - Migration tests: apply to a database containing legacy rooms; legacy rooms read as archived; unique-facilitator
    index applied to existing data.
- **Vitest:** access-denied page (each reason, no secrets in the text), auth service and route guard, session-ended
  flow, header avatar and name, Players avatars, **facilitator controls (Make facilitator on online non-self rows
  only, Take over for everyone else, offline emphasis, reactive appearance and disappearance of facilitator-only UI,
  live-region text, keyboard operation, focus after change, activity list)**, add-story dialog (single and bulk
  parse, preview counts, per-link result list, retry), story rows (external link `rel` and `target`, key and state
  chips), issue-body component (sanitized HTML rendered inert, collapse and expand, scroll region a11y attributes,
  each state).
- **Playwright with a fake GitHub:** a small Node server in `web/e2e/fake-github/` (started by the Playwright
  `webServer` config on a fixed localhost port; the API is started with the endpoint overrides) that implements:
  `/login/oauth/authorize` (auto-approves as a user chosen by a query parameter, then redirects back with
  `code` and `state`), `/login/oauth/access_token`, `/user`, **`/user/memberships/orgs/{org}`** (active member,
  admin, pending, billing manager, non-member, blocked), **`/orgs/{org}/members/{login}`** (`204`, `404`, `302`),
  `/orgs/{org}/installation`, **`/app/installations/{id}/access_tokens`** (verifying the JWT), and
  `/repos/{o}/{r}/issues/{n}` with fixture issues (public, private, PR, closed, huge body, XSS payload body, task
  lists, tables, images with expiring `private-user-images`-style URLs, `ETag`/`304`, `404` for repositories the
  installation does not cover, `301` transfer, `410` deleted, rate-limit `403` with a reset header).
  Scenarios: sign in as two members, **a non-member is shown the 403 page and gets no session**, **removing a member
  in the fake (shortened check interval) ends their open session**, create a room, join, **take over the
  facilitator role by keyboard, assign it to another player, see the audit line and the other browser's controls
  switch without reload, offline facilitator hint**, paste one link, paste a bulk list with a bad line and a
  duplicate, **every participant sees the body**, Refresh and auto-refresh update the text, the XSS payload does
  nothing, images show as placeholders, title link attributes, keyboard path through the add dialog and body
  region, axe in both themes on the new states, and screenshots (light, dark, mobile). A guard test fails the run
  if any request leaves for a non-local host.
- **Existing e2e** helpers `createRoom` and `joinRoom` change to sign in through the fake GitHub in G2/G3; the
  number of tests is unchanged or higher.
- Same gates as every chunk: 0 build warnings, format and lint clean, all suites green (xUnit, Vitest,
  Playwright including axe), no secrets committed, no workflow files.

---

## 9. Security review items

Checked at design time here and re-checked as a dedicated chunk (G7) against the finished code.

1. OAuth: `state` validated, PKCE `S256` on, exact `redirect_uri`, **no wildcard callbacks**, no fragments in
   callbacks (rejected by GitHub from 1 Feb 2027), separate dev and prod apps.
2. **Access control:** membership checked at sign-in (fail closed), `organization.login` compared to
   configuration, role allowlist, periodic re-check with revocation, 403 page and `403` API responses, hub
   re-check; the org setting is mandatory in Production and never defaulted.
3. Identity: users keyed by GitHub numeric `id`, never by login or email (login is used only for display and the
   membership re-check, with fail-closed behaviour on rename).
4. Session: cookie flags, absolute 8-hour lifetime, new cookie on sign-in (fixation), antiforgery on all unsafe
   methods, hub origin check.
5. Open redirect: `returnUrl` local-path only.
6. **Credential confidentiality:** user tokens exist only inside the sign-in callback and are revoked best-effort;
   the **private key is the crown jewel** (read access to issues of the installed repositories and the member
   list): Key Vault only, never logged, never in the database, never in the browser, rotation steps documented,
   startup refuses unresolved Key Vault references; installation tokens in memory only.
7. Least privilege: Issues read-only, Members read-only, no write, no Contents, no account permissions, no email;
   install on selected repositories; owner restricted to the org.
8. SSRF: only parsed `owner/repo/number` reach `api.github.com`; if G8 is built, host allowlist with manual redirect
   re-validation and no credentials to image hosts.
9. XSS: server allowlist sanitizer, Angular sanitizer, no `bypassSecurityTrust*`, CSP unchanged for scripts,
   optional Trusted Types, external links `noopener noreferrer`.
10. Authorisation: facilitator-only add, refresh and delete (checked at call time, so a swap takes effect at
    once); body endpoint limited to room participants; body absent from broadcasts and exports; facilitator
    change rules (3.3) enforced on the server, never by the UI.
11. Abuse: per-user rate limits on add, bulk, refresh, facilitator changes, body and auth endpoints; 50-link bulk
    cap; body size cap; the **shared installation budget** protected by those limits; GitHub rate-limit headers
    honoured; backoff.
12. Privacy: cached copy retention, auto-clearing on `404`/`410`, SAML guidance, org-wide visibility stated in the
    README, installation scope guidance.
13. Supply chain: one new package (`HtmlSanitizer`); no `DataProtection.EntityFrameworkCore`, no JWT library, no
    `AspNet.Security.OAuth.GitHub`; pinned centrally.
14. Secrets handling: client secret and private key only in user-secrets locally and Key Vault-backed App Service
    settings in Azure; startup check refuses an empty or unresolved `@Microsoft.KeyVault(` value; secret scanning
    of the diff before each push (including a pattern for PEM headers); nothing real in fixtures; the fake GitHub
    uses per-run generated keys and obviously fake values.
15. Webhooks (only if G10): signature verification, delivery de-duplication, secret in Key Vault.
16. Logging and monitoring: sign-in outcomes (without secrets), refused non-members (login only), revocations,
    facilitator changes, rate-limit hits, installation-token refresh failures (GitHub's best-practices list asks for
    authentication events, object reads and writes).

### G7 security review (results)

Every item above was walked against the finished code in chunk G7 (4 December 2026). "Pass" means the code already
did it and a test or the named file shows it; "Fixed" means the review found a gap and it was closed in G7;
"Accepted" means a known, reasoned limit that stays. Test names are in `tests/PlanningPoker.Api.Tests` unless noted.

| # | Item | Result | Evidence and what changed |
| - | ---- | ------ | ------------------------- |
| 1 | OAuth: `state`, PKCE `S256`, exact `redirect_uri`, no wildcard or fragment callbacks, separate dev and prod apps | **Pass** | The built-in handler validates `state` with the correlation cookie (`A_callback_without_the_matching_correlation_cookie_is_refused`), PKCE `S256` is on (`Starting_a_sign_in_redirects_to_GitHub_with_PKCE_state_and_a_lax_correlation_cookie`), the code cannot be replayed, and the `redirect_uri` is built from the request host (https behind the proxy: `Behind_a_TLS_terminating_proxy_the_redirect_uri_is_https`) and must equal a URL registered on the app. The README registers one callback URL on the production app and none on `localhost`, and tells the maintainers to use two separate apps. |
| 2 | Access control: fail-closed membership at sign-in, exact organization, role allowlist, re-check with revocation, 403 page and API, hub re-check, mandatory organization in Production | **Pass**, one ordering gap **fixed** | `MembershipPolicy` is a pure function with its own tests (`GitHubPureTests`: only `active` `admin` or `member` of exactly the configured organization, everything else refused; `When_GitHub_is_down_nobody_is_let_in`); the re-check (`RecheckApiTests`); every hub connect re-reads the user's state (`RoomMemberHandler`, `AccessRevokedHubTests`); `Production_refuses_to_start_with_a_missing_or_unresolved_GitHub_setting`; `There_is_no_default_organization`. **Found:** `POST` and `PATCH /api/rooms/{code}/stories` validated the body before they checked the session, so a signed-out caller got `400` instead of `401`. They check first now. New `SecurityReviewTests.Every_api_route_except_the_public_ones_refuses_a_caller_without_a_session` enumerates the routes the running app maps and calls each one without a session; a new route that forgets the check fails it. |
| 3 | Identity keyed by GitHub numeric id; login only for display and the re-check | **Pass** | Unique index on `GitHubUserId` (`UserPersistenceTests`); `Signing_in_again_updates_the_profile_and_a_renamed_account_is_still_the_same_user`. A renamed login fails the re-check with `404` and is revoked: fail closed, as designed, and the person signs in again. |
| 4 | Session: cookie flags, absolute 8 hours, fresh cookie at sign-in, anti-forgery on unsafe methods, hub origin check | **Pass**, hub origin **fixed** | `pp_session` is `HttpOnly`, `SameSite=Lax`, `Secure` when `RequireHttps`, never sliding (`The_session_ends_at_an_absolute_time_even_while_in_use`); there is no pre-sign-in session, so there is nothing to fixate, and each sign-in issues a new ticket. Anti-forgery: `Signing_out_needs_the_CSRF_header_and_then_ends_the_session`, `A_cross_site_form_post_cannot_sign_the_member_out`, and new `Every_unsafe_api_route_refuses_a_request_without_the_anti_forgery_header` (every `POST`, `PUT`, `PATCH` and `DELETE` route, enumerated from the app). **Found:** the hub had no origin check and relied on `SameSite=Lax` alone (a sibling host name is the same site). `/hubs` now answers `403` to a request whose `Origin` is not the site's own or listed in `Security:AllowedOrigins` (`The_hub_refuses_a_page_from_another_origin_even_with_a_valid_session`, `The_hub_accepts_an_origin_listed_in_the_settings_and_nothing_else`). |
| 5 | Open redirect | **Pass** | `ReturnUrl.Sanitize` keeps only a local path (`The_return_address_cannot_send_the_browser_off_site`, `GitHubPureTests`: `//`, `\`, control characters, schemes, `/api/` and `/hubs/` all become `/`). |
| 6 | Credential confidentiality: user tokens only in the callback, revoked; private key never logged, stored, sent to the browser; unresolved Key Vault references refused; installation tokens in memory only | **Pass** | `The_users_GitHub_token_is_never_stored_and_is_revoked_at_GitHub`; the private key is read in one place (`InstallationTokenProvider`) and appears in no DTO, log or table (`Nothing_secret_reaches_the_logs_during_a_sign_in`, `Logs_never_contain_a_session_a_github_token_or_a_passphrase`, `An_unreadable_key_fails_without_echoing_what_was_given`); `An_unresolved_key_vault_reference_is_a_problem_even_outside_production`; installation tokens live in the provider's memory with a five-minute margin. Rotation steps are now in the README (Azure, step 6). |
| 7 | Least privilege | **Fixed** (documentation) | The code calls only `GET /user`, `GET /user/memberships/orgs/{org}`, `GET /orgs/{org}/members/{login}`, `GET /orgs/{org}/installation`, the installation-token exchange and `GET /repos/{o}/{r}/issues/{n}`: **Issues (read)** and **Members (read)**. **Found:** the README's privacy note told people to also grant *Pull requests: read-only*. GitHub's reference for "Get an issue" lists only *Issues (read)* and says the endpoint also returns pull requests, so the extra permission was removed from the README. Webhook off, "only on this account" and "only select repositories" are in both registration guides. |
| 8 | SSRF | **Pass** | Only `owner`, `repo` and a number reach `api.github.com`, and the path is built in code from parts the parser validated (103 parser tests, including `.` and `..`, user info, other hosts and ports); the HTTP client never follows redirects, and the one `301` the issue API can return is followed once, only to an issue path on the same API host; `html_url` must match `https://github.com/o/r/(issues|pull)/n`. The default repository goes through the same repository rules. No image or other URL is fetched (G8 is not built). |
| 9 | XSS | **Pass** | Server allowlist sanitizer with the hostile corpus (G5), Angular's sanitizer not bypassed (`bypassSecurityTrust*` appears nowhere in `web/src`; `[innerHTML]` is used once, in `app-issue-body`), `script-src 'self'`, external links `noopener noreferrer`, avatars limited by `img-src`. Trusted Types was evaluated in G5 and stays an opt-in setting; the README now gives the staging checklist and the recommendation to switch it on in production once staging is clean. |
| 10 | Authorisation of facilitator actions and the body endpoint | **Pass** | Facilitator checks run at call time, so a swap takes effect at once (`FacilitatorApiTests`, `GitHubStoryApiTests`); the body endpoint is for participants of that room only and the body is in no snapshot, hub message or export (G5 tests); the new route sweep guards the session check on every route. |
| 11 | Abuse limits | **Fixed**, two limits **accepted** | Existing: 50-link cap and one-per-person facilitator limit (3 s), body cap (256 KB), the per-user fetch limit, GitHub's `retry-after` and `x-ratelimit-reset` honoured with a stop in a bulk run. **Found:** (a) the sign-in endpoints shared the general budget of 600 requests a minute, and each finished sign-in makes three GitHub calls: they now have their own `SignInRequestsPerMinute` (120, which is 60 sign-ins a minute so a team behind one office address can start a meeting together; `The_sign_in_endpoints_have_their_own_small_budget`; a first value of 30 broke the existing suite, which signs in a dozen test users in a few seconds, and would have locked out an office); (b) the fetch limit was per minute only, so one member could spend 3,600 of the organization's shared hourly GitHub requests: there is now also `GitHubFetchesPerUserPerHour` (600; `GitHubFetchLimiterTests`), and the message says which limit was reached. **Accepted:** the body endpoint has only the general per-client limit (it reads the database, never GitHub); a signed-in member may open many real-time connections (the hub has no method a client can call, every connection is an authenticated, room-bound member). |
| 12 | Privacy | **Pass** | The stored body is deleted when GitHub answers `404`, `403` or `410` (`ClearBodyAsync`, G4 and G5 tests); the README states that any member can put any issue of an installed repository in front of a room and explains installation scope; SAML is covered in the README; retention follows crowndog's decision 9 (nothing is purged automatically). |
| 13 | Supply chain | **Pass**, dev-only advisories **accepted** | One package was added for the whole feature (`HtmlSanitizer`, pinned in `Directory.Packages.props`); none of `DataProtection.EntityFrameworkCore`, a JWT library or `AspNet.Security.OAuth.GitHub`. On 4 December 2026 `dotnet list package --vulnerable --include-transitive` and `--deprecated` were clean for all five projects, and `npm audit --omit=dev` found 0 vulnerabilities. `npm audit` reports 7 moderate advisories, all `minimatch` inside `typescript-eslint` (the linter, which is not shipped); the offered fix is a forced downgrade, so it waits for the next `typescript-eslint` release. |
| 14 | Secrets handling | **Pass**, scanning **fixed** | Startup refuses an empty or unresolved `@Microsoft.KeyVault(` value; the fake GitHub in tests and Playwright uses per-run generated keys and obviously fake values. **Found:** the planned secret scan of the diff was a manual habit, and `docs/plan.md` named a local clone path. `scripts/scan-secrets.sh` now checks all tracked and new files for PEM headers, GitHub and Azure credentials, local paths and personal e-mail addresses (a short allowlist covers the deliberately fake test fixtures); it found only that path, which was removed. Production also logs a warning when the test-only `GitHub:AllowCustomEndpoints` is on. |
| 15 | Webhooks | **Not applicable** | G10 is not built, and the registration guides leave webhooks off. |
| 16 | Logging and monitoring | **Fixed** | Revocations, installation-token failures and GitHub call outcomes were logged. **Found:** sign-in outcomes, refused non-members, facilitator changes and rate-limit hits were not. They are now (`Sign_ins_refusals_facilitator_changes_and_rate_limits_are_logged_with_a_login_and_nothing_secret`, `A_rejected_request_is_logged_by_route_and_not_by_address`): public logins and our own ids only, never a token, a code or an address. |

**Left open after G7**, none of which blocks the plan:

- What only real GitHub can show is still manual (section 13, plan 2.6): the membership re-check with an installation
  token for concealed and public members, outside collaborators and SAML organizations, the production app's
  callback, and a first real sign-in.
- Whether the sign-in cookie survives an App Service restart (the key ring is expected under `/home`) is a check in
  the README's Azure steps; nothing in the repository can prove it.
- Trusted Types stays **off by default**; staging first, then production (README, Azure step 5).
- The seven moderate `npm audit` advisories in the linter's dependencies (see item 13).
- The two accepted limits of item 11.

---

## 10. Cost impact

- **App Service B1 and Azure SQL Basic** (from `docs/plan.md`, about $17 per month): unchanged. No new
  always-on service. The 15-minute re-check is an in-process hosted service.
- **Azure Key Vault** (optional but recommended): Standard secret operations are **$0.03 per 10,000 operations**
  (Azure Retail Prices API, East US, 4 Dec 2026). Two secrets (client secret, private key); App Service resolves
  references, so reads are a handful per day; cents per month.
- **Azure SQL storage:** stored issue HTML is at most 256 KB per story, typically a few KB; a 30-story session is
  well under 1 MB. The 2 GB Basic limit is not at risk from this feature. New tables (`User`, `FacilitatorChange`)
  are tiny.
- **Image proxy egress (only if G8):** images stream through App Service; negligible at team scale.
- **GitHub:** free. The installation budget (5,000 per hour or more, shared) is far above the plan's use
  (about 100 to 200 per hour in a busy session); no plan upgrade needed.
- **Webhook chunk (optional):** no added Azure cost, but extra operational work.

---

## 11. Chunks

Each chunk is a separate fast-forward push to `main`, commits as crounial, tests and gates green, a report after
each. Chunk numbers start at G1 (the original build used 1 to 12 and the redesign 1 to 4). **Core path: G1 to G7.**
Compared with the first version: the token store, refresh logic and reconnect UI vanished from G1, the per-viewer
gate vanished from G5, the image proxy left the core, facilitator swap was added to G2 and G3, and the security pass
moved from G8 to G7.

**G1. Org-gated sign-in and GitHub client foundation (side by side with the token flow)  - DONE**
- Scope: `User` table and migration; cookie + `AddOAuth("GitHub")` with PKCE; **membership check at sign-in with the
  decision table, 403 route and page**; `/api/auth/*` endpoints; installation-token service (JWT signing, discovery,
  cache, single-flight) and the typed `GitHubApiClient` shell; the **periodic membership re-check hosted service**
  and revocation (cookie validation, hub `accessRevoked`); antiforgery for unsafe methods (applied to the new
  endpoints; the old token endpoints are untouched until G2); configuration (`GitHub:Organization` and secrets),
  `CheckProductionSettings` guards, README setup (user-secrets, dev GitHub App registration steps, callback URLs);
  fake GitHub server (OAuth, membership, installation, JWT check) and Playwright `signIn` helper; Angular auth
  service, `/login` landing with "Sign in with GitHub", access-denied page, header avatar and name, route guard
  (not yet enforced on room pages). **Spike items: section 2.6**, resolved with crowndog's real dev app before
  the rest is built.
- Tests: xUnit (membership decision table, revocation, installation-token client, auth integration, open
  redirect, CSRF, logging redaction, production guards, migration); Vitest (auth service, guard, header,
  access-denied page); Playwright (sign in, non-member 403 page, member removed, sign out, session expiry, axe
  light and dark).
- No behaviour change for existing rooms.

**G1 status (done).** Built exactly as scoped, with these differences:
- *Deferred to G2:* the hub's `accessRevoked` message and closing connections (there is no user on a hub connection
  yet); G1 has the `ISessionRevocationListener` seam and a test that it is called. The antiforgery filter is on the
  one new unsafe endpoint (`POST /api/auth/logout`); the old token endpoints are untouched, as scoped.
- *Added:* `GET /api/auth/github/login?select=1`, which adds `prompt=select_account` so the 403 page can offer "Sign in
  with a different account" (unverified against real GitHub; the parameter is documented for the web flow, and the
  fake GitHub shows an account picker for it). After a removal is detected, the one `403` that `/api/auth/me`
  answers also clears the session cookie, so that person can sign in with another account.
- *Spike:* section 2.6 above; items 1, 2 and part of 3, 4 and 6 are open until crowndog does README step 6.
- *Tests added:* xUnit (see the report for counts), Vitest, Playwright (a fake GitHub in Node with a per-run RSA key,
  14 specs including axe in both themes). Nothing in any test reaches github.com.


**G2/G3 status (done, pushed together as two fast-forward commits).** Built as scoped, with these differences:
- *Combined:* G2 and G3 went to `main` in one push (server and xUnit first, then UI, e2e and docs), because the
  server change removes the token endpoints the old UI used, so G2 alone would have left `main` with a broken UI.
- *Migration:* `AddIdentityToRooms` (after `AddUsers`). It adds `Rooms.CreatedByUserId`, `Participants.UserId`,
  the `FacilitatorChanges` table and two filtered unique indexes (`(RoomId, UserId)` where `UserId` is not null,
  and one facilitator per room), and drops `TokenHash`. Legacy rooms keep all their data and read as archived
  (no creator, participants without a user); `Down` restores a `TokenHash` column (a SHA-256 of the id, which
  matches no real token) and the old unique display-name index. A migration test with legacy rows covers both ways.
- *Deviations:* the facilitator rate limit (1 change per 3 seconds per person) is a small in-memory limiter, not
  the ASP.NET rate limiter (it must release the turn when a change is refused); the unique display-name index is
  dropped (two people may share a name; the snapshot carries `login` and the UI shows `@login` for duplicates);
  `facilitatorChanged` nests the change as `{ revision, change }` instead of a flat object, and the revision is
  the number of `FacilitatorChange` rows; a repeat join answers `200` (resume) instead of the old `409`
  duplicate-name; rooms do not work without GitHub settings, so local development needs the fake GitHub or the
  real app; the header identity block is gone (the account chip shows who you are); the landing and room routes are
  behind the sign-in guard; the avatar component only loads pictures from `avatars.githubusercontent.com`.
- *Added:* an anti-forgery check on every unsafe `/api` call (the double-submit cookie G1 introduced for logout);
  the accessible name of "Make facilitator" is the visible text plus the person's name (axe's label-in-name rule);
  the fake GitHub creates unknown logins on demand and fixes their ids per login; every Playwright browser refuses
  non-local requests and fails its test when one is attempted.
- *Hub revocation (deferred from G1):* `accessRevoked` is sent to the person's connections, which are closed after
  300 ms; both the periodic check and a refused sign-in of a known user trigger it.
- *Tests:* see the push report for counts. xUnit: facilitator matrix (take over, assign, concurrent, rate limit,
  index backstop, push, history, exports), hub revocation, legacy migration, CSRF on every unsafe route; Vitest for
  each changed component; Playwright: the whole suite on the new helpers plus the facilitator specs and axe.

**G2. Identity replaces tokens in rooms; movable facilitator (server)**
- Scope: `Room.CreatedByUserId`, `Participant.UserId`, unique `(RoomId, UserId)`; create, join and resume by
  signed-in user; hub authentication by cookie; remove participant tokens, per-room cookies, the bearer path,
  `TokenHash` (nullable then dropped), the anonymous display-name join; legacy rooms archived; `login` and
  `avatarUrl` on participants; **`FacilitatorChange`, the unique-facilitator index, `POST /facilitator` (take over
  and assign), `facilitatorChanged` event, activity data in the snapshot, rate limit**; exports gain login and the
  facilitator changes; README and `docs/plan.md` decision 4 updated.
- Tests: xUnit rewritten for identity (all existing permission tests keep their meaning); hub auth tests; the
  facilitator-swap matrix of section 8; migration test with legacy data.
- The largest and riskiest chunk (touches every endpoint's auth). It is developed together with G3 so `main`
  never has a server without a matching UI (see next).

**G3. Identity and facilitator swap in the UI; e2e migration**
- Scope: Angular create and join flows without name or token fields (name and avatar from GitHub; role choice on
  join), Players list with avatars, **Make facilitator and Take over controls, offline hint, activity list,
  live-region announcements, reactive facilitator-only UI**, removal of the token panel and token-based UX, route
  guards enforced, session-ended flow, e2e helpers moved to the fake GitHub, screenshots refreshed.
- Tests: Vitest for each changed component; the whole Playwright suite on the new helpers (same coverage as
  today) plus the swap scenarios and axe in both themes.
- G2 and G3 are pushed as two fast-forward commits only when both are green locally, so `main` always has a
  working app.

**G4. Issue stories: add one link**
- Scope: story columns and migration; `GitHubApiClient` issue calls (headers, API version, ETag cache, redirect and
  status handling, rate-limit handling); URL parser with the org restriction; `POST /stories/github` (single link),
  duplicate detection, `POST /stories/{id}/refresh`; sanitizer (images become placeholder links); `StoryInfo`
  additions; "+ New" dialog with GitHub tab and Text-only tab; story rows with key chips, title links and the
  adjacent GitHub icon link; error messages (not found or app not installed there, SAML, rate limit).
- Tests: xUnit (parser, client with mock handler, endpoints, sanitizer corpus); Vitest (dialog, rows); Playwright
  (paste one link, duplicate, bad link, repository not installed, other org refused, refresh, link attributes,
  axe).

**G4 status (done, pushed as two fast-forward commits: server and xUnit, then UI, e2e and docs).** Built as scoped,
with these differences:

- _Migration:_ `AddGitHubIssueStories`. New `Stories` columns: `Source` (`Manual` default, so every existing row is
  a manual story), `GitHubIssueId`, `GitHubOwner`, `GitHubRepo`, `IssueNumber`, `IssueKind`, `IssueState`,
  `BodyTruncated`, `BodyVersion`, `HasBody`, `IssueEtag`, `IssueUpdatedAt`, `FetchedAt`, `FetchedByUserId`,
  `FetchStatus`; `ExternalKey` widens from 100 to 200. A unique filtered index `(RoomId, GitHubIssueId)` where the id
  is not null is the last line of defence against duplicates.
- _The body lives in its own table._ The plan put `BodyHtml` on `Stories`; that would load up to 256 KB per row in
  every listing and every `UPDLOCK` read of the story list. `StoryBodies (StoryId, Html)` (cascade delete) holds the
  sanitized HTML, and the story has `HasBody` and `BodyVersion`. Nothing reads the body yet: the endpoint and the
  UI are G5, and a test asserts the body is in no snapshot, hub message or response.
- _Duplicates are keyed on the GitHub issue `id`_ (not on owner, repo and number, which change when an issue is
  renamed or transferred). A case-insensitive check of the parsed owner/repo#number runs first so a repeated paste
  does not cost a GitHub call.
- _Stale means older than 5 minutes._ Selecting a story (Estimate this story) quietly checks GitHub again when its
  copy is older than that, at most once a minute per story, and only broadcasts when something changed. The
  Refresh button on the board always asks (conditionally) and always answers with the result. Both send
  `If-None-Match` with the stored ETag; a `304` only moves `FetchedAt`.
- _Per-user fetch limit:_ `Security:RateLimits:GitHubFetchesPerUserPerMinute` (default 30) guards GitHub calls per
  signed-in user; Playwright raises it.
- _Failure handling:_ `404`/`403` (not visible to the app) and `410` keep the title, clear the body, set
  `FetchStatus` to `NotFound` or `Gone` and show a chip; rate limit and outage keep the stored copy, leave
  `FetchedAt` alone and report `429`/`502` with `Retry-After`. One `301` is followed, only to an issue path on the
  same API host.
- _Sanitizer:_ HtmlSanitizer 11 defaults allowed `form`, `button`, `textarea` and `style`, which the hostile-payload
  corpus caught, so the allowlists are built from empty sets. Images and media become "open on GitHub" links
  (images are G8); the stored body is capped at 256 KB at a block boundary.
- _Dialog:_ "+ New" now opens on the **GitHub issue** tab (focus in the link field); the typed-in form is the
  **Text only** tab, and editing a story shows no tabs. The existing Playwright flows click the Text only tab first.
- _Deferred:_ `externalKey` and `externalUrl` in the history and the export (G6), the body endpoint and its UI (G5),
  refresh-on-select is covered by xUnit with a manual clock (a Playwright test would have to wait 5 minutes).
- _Incidental:_ removed the unused `RouterLink` import from the login page, which was the one Angular warning left.
- Spike item 5 is settled (section 2.6).

**G5. Issue body on the board**
- Scope: `GET /stories/{id}/body` (room participants only, ETag); body component (title link, chips, scrollable
  collapsible region, states, `.issue-body` styles in both themes, mobile default collapsed); auto-refresh on
  select; "Updated N min ago"; auto-clear on `404`/`410`; Trusted Types evaluation.
- Tests: xUnit (endpoint authorisation, body absent from broadcasts, change detection); Vitest (component states,
  a11y attributes); Playwright (every participant sees the body, refresh, XSS inert, keyboard, axe light and dark,
  screenshots desktop and mobile).

**G5 status (done, pushed as two fast-forward commits: server and xUnit, then UI, e2e and docs).** Built as scoped,
with these differences:
- *No migration.* G4 already stored the body, its version and the truncation flag.
- *Endpoint:* `GET /api/rooms/{code}/stories/{id}/body` returns `{ storyId, bodyVersion, html, truncated }` to any
  participant of the room (`401` signed out, `403` not in the room, `404` for a typed-in story or another room's
  story). `ETag` is `"<bodyVersion>"`, `Cache-Control: private, no-cache` (so the browser keeps a copy but must
  revalidate; the API group's usual `no-store` is overridden on purpose), `If-None-Match` gets `304`. It never calls
  GitHub. A story with no description, or whose issue is gone or hidden, answers an empty `html` with its version.
- *Auto-refresh:* there is no new hub message. The board loads the body again when the current story's
  `bodyVersion` changes in the story list that a refresh already broadcasts; an unchanged refresh (`304` from
  GitHub) downloads nothing (Playwright asserts no `/body` request).
- *Component:* `app-issue-body` under the title and chips: loading skeleton, "No description provided.", deleted
  and not-visible messages (the latter says to ask an org owner to add the repository to the app's installation),
  a retry on a failed load, a truncated notice, and a **Collapse / Expand** toggle (`aria-expanded`,
  remembered in `localStorage` under `pp-issue-body`, collapsed to about six lines on a phone by default). The
  scrollable region is `role="region"`, `aria-label="Issue description"`, `tabindex="0"` (axe passes in both
  themes). The "View on GitHub" link sits in the panel's header row; the Refresh button and "Updated N min ago"
  stay in the chips line from G4.
- *Sanitizer changes found while building the UI:* task-list checkboxes become `<span class="task-state"
  role="img" aria-label="Done|Not done">☑|☐</span>` (a disabled checkbox with no label fails axe, and Angular's
  own sanitizer strips `<input>` anyway); headings are demoted by two levels (h1 becomes h3, capped at h6) so the
  description does not read as new sections of the page next to the board's single h2; `referrerpolicy` is no
  longer added to links (`rel` already has `noreferrer`, and Angular's sanitizer drops the attribute with a
  console warning in development).
- *Two sanitizers:* the HTML is rendered with `[innerHTML]`, so Angular's sanitizer runs on top of the server's. It
  is not bypassed. A Vitest case feeds it hostile markup.
- *Trusted Types (evaluated):* `Security:RequireTrustedTypes` (default **off**) appends `require-trusted-types-for
  'script'` to the page's CSP. The app with a description on screen runs under it with no violation (Playwright
  `trusted-types.e2e.ts`, which also proves the policy is enforced), and the production bundle served by the API
  with the real header was checked by hand the same way. It stays off by default because only the paths exercised
  there were checked; switch it on in staging first.
- *Test robustness (asked for in the G5 brief):* SQL migrations in the xUnit suite are queued three at a time with a
  two-minute command timeout, and the hub tests wait up to 45 seconds for a message (a passing run never waits
  that long). Earlier full runs had timeouts under load that passed when run alone.
- *Deferred as planned:* images stay "open on GitHub" placeholders (G8 is the optional proxy), export and history
  columns are G6 (done there).

**G6. Bulk paste and shorthand**
- Scope: multi-link parsing (newline, commas, markdown links), preview counts, `links[]` endpoint with per-link
  results, serial fetch with progress, ordered insert, "Retry failed", per-user limits, room default repository
  and `#123` shorthand, export columns.
- Tests: xUnit (50-link cap, partial failure, order, duplicates within and against the room, rate limit
  mid-batch); Vitest (parser, preview, results UI); Playwright (30-link paste with failures, retry).

**G6 status (done, pushed as two fast-forward commits: server and xUnit, then UI, e2e and docs).** Built as scoped,
with these differences:
- *Migration* `AddRoomDefaultGitHubRepository`: one nullable column on `Rooms` (140 characters).
- *One route, not two:* `POST /api/rooms/{code}/stories/github` takes `{ link }` (as in G4) or `{ links }` (1 to 50;
  both together, none, or more than 50 is a `400`). With `links` it answers `200` `{ results[], added, change }`
  and each link has a status (`added`, `duplicate`, `invalid`, `notFound`, `gone`, `rateLimited`, `error`) with a
  message, plus the story's id, key and title when it was added. The hub sends `storiesChanged` after **each**
  added story, so the board fills while the request is still running (the dialog shows progress from that).
- *Serial and in order:* each link goes through the same `AddAsync` as a single add, so duplicates (in the room, and
  repeated inside the paste), the story limit and the checks are the same. A link that failed with not found,
  gone or unavailable is remembered for the rest of the paste, so a repeat is not fetched twice.
- *Stop rules:* GitHub's own rate limit, the per-user fetch limit, two unavailable answers in a row, or a room-level
  refusal (story limit, closed, not the facilitator, not configured) stops the run; the remaining links are
  reported as "Not tried" (never added), so they can be retried. Invalid links are always reported and never stop
  the run.
- *Retry failed* resends only the failed and not-tried links. **Deviation:** retried stories join the end of the
  list, because the pasted order holds inside one request.
- *Per-user fetch limit raised from 30 to 60 per minute* (`GitHubFetchesPerUserPerMinute`) so that a 50-link paste
  fits inside one minute. **Deviation** from the 30 of G4.
- *Default repository:* `PUT /api/rooms/{code}/github-repository` (facilitator; empty clears it; the owner must be
  `GitHub:Organization`), stored on the room, part of the room info, and pushed to the room as
  `gitHubRepositoryChanged`. With one set `#123` works alone and inside a paste. Without one the message says how to
  write the link or set a default.
- *Dialog:* the textarea takes a paste; with several links Enter adds a line and **Ctrl/Cmd+Enter** adds them
  (**deviation:** the plan only said Enter); a live count and preview list (not recognised and repeated links are
  marked) before sending; per-link results with "Retry failed" and "Done"; a default-repository row. Both scrolling
  lists are keyboard-focusable (axe flagged the preview, `scrollable-region-focusable`, and it was fixed).
- *History and export:* `externalKey` and `externalUrl` on the history stories and the JSON export. **Deviation:** the
  two CSV columns, `StoryKey` and `StoryUrl`, sit right after `StoryTitle` rather than at the end. The history list
  shows the key as a chip linking to GitHub.
- *Gates:* see the final report of the chunk; Playwright adds `github-bulk.e2e.ts` (a 30-link paste with failures and a
  retry and order check, shorthand with history and export, the 51-link refusal, a mid-paste limit, axe in both
  themes, and a phone) and screenshots `docs/screenshots/github-g6-{light,dark}-*.png`.

**G7. Security pass, docs, deployment notes - DONE**
- Scope: walk section 9 against the code; fix findings; README (GitHub App registration steps for dev and prod,
  installation guidance, org and privacy notes, key rotation); Azure settings and Key Vault references
  documented; `docs/plan.md` updated (auth decision, hosting notes); screenshots in `docs/screenshots/`.
- Tests: any added regression tests; full suites twice.

**G7 status (done, pushed as two fast-forward commits: security fixes with tests, then docs).** The review is the table in
section 9. Built, with these differences from the scope above:
- *Code changes found by the review:* the hub origin check and `Security:AllowedOrigins`; `SignInRequestsPerMinute`
  and `GitHubFetchesPerUserPerHour`; the story add and edit routes check the session before the body; security
  events are logged; a Production warning for `GitHub:AllowCustomEndpoints`. Settings added: `Security:AllowedOrigins`
  (empty), `Security:RateLimits:SignInRequestsPerMinute` (120), `Security:RateLimits:GitHubFetchesPerUserPerHour`
  (600). No migration.
- *Tests added:* `SecurityReviewTests` (8: route sweep for the session check and for the anti-forgery header, the hub
  origin rules, the sign-in limit, the log lines) and `GitHubFetchLimiterTests` (8). The Playwright configuration
  relaxes the two new limits like the others.
- *Docs:* the README gained "Security review (chunk G7)" and "GitHub sign-in in Azure (chunk G7)": registering the
  production GitHub App (one HTTPS callback URL, no `localhost`), a Key Vault with two secrets and a managed identity
  with the *Key Vault Secrets User* role, `GitHub__ClientSecret` and `GitHub__PrivateKey` as Key Vault references (the
  base64 of the `.pem`, written from a file), `GitHub__Organization` and `GitHub__ClientId` as plain settings, what
  Production refuses, the checks after the first start, key and secret rotation, and the staged Trusted Types
  recommendation. `docs/plan.md` was brought up to date (status, sign-in no longer "later", hosting addendum).
- *Deviation:* the plan said "full suites twice"; each suite was run once in full after the last change, in
  sequence, because the box is short on memory.
- *Not done, by design:* the optional chunks G8, G9 and G10.

**Optional, each needs separate approval (not started):**

- **G8. Image proxy and CSP** (section 6.3): `StoryMedia`, `/media/{index}` endpoint, host allowlist and redirect
  validation, expiring-URL re-fetch, size and type caps, headers, removal of image placeholders. Tests: xUnit
  (allowlist, redirects, caps, SVG refused, JWT expiry path); Playwright (images show for public and private
  fixtures, an expired URL recovers, no console CSP errors).
- **G9. Write the estimate back** (section 7): default off, a separate permission decision.
- **G10. Webhooks** (section 5.2): public endpoint, signature verification; Azure only, not before the app is
  deployed.

---

## 12. Open questions, with recommended defaults

"Settled" means crowndog's review decided it; the default is recorded so the plan stays consistent.

| # | Question | Status | Default if you say "go" |
| --- | --- | --- | --- |
| Q1 | GitHub App or OAuth App? | unchanged | **GitHub App**, owned by the org. |
| Q2 | Registration visibility? | **settled** | **Private, "Only on this account", owned and installed by the org** (only org members can authorise it). |
| Q3 | Replace anonymous rooms or keep them as an option? | unchanged (now required by org-only access) | **Replace.** |
| Q4 | Facilitator hand-over? | **changed** | **Anyone can take over with one click; the current facilitator can assign to an online player; no confirmation; audit line plus live announcement; no auto-promotion.** |
| Q5 | Allow overriding the display name? | unchanged | **No**; GitHub `name`, else `login`. |
| Q6 | Keep free-text stories? | unchanged | **Yes**, as the "Text only" tab. |
| Q7 | Accept pull request links too? | unchanged | **Yes**, shown with a PR chip. |
| Q8 | GitHub Enterprise Server or other hosts? | unchanged | **github.com only.** |
| Q9 | Private-repo privacy? | **settled** | **Cache the body and show it to the whole room**; endpoint limited to room participants; install only on repositories every member may read. No per-viewer check. |
| Q10 | Token storage? | **changed** | **No user tokens stored.** Used once at sign-in, then dropped; fetches use the installation token. |
| Q11 | Built-in `AddOAuth` or `AspNet.Security.OAuth.GitHub` 10.1.0? | unchanged | **Built-in `AddOAuth`**, no new dependency. |
| Q12 | Images? | **default flipped** | **Placeholders in v1**; same-origin proxy only as optional G8 (needs your answer on screenshots). |
| Q13 | Webhooks? | unchanged | **Off.** Refresh button plus refresh-on-select. Optional chunk G10 on Azure only. |
| Q14 | Write the estimate back to the issue? | unchanged | **Off; read-only app.** Separate approval and permission if ever wanted; it would be attributed to the app. |
| Q15 | Bulk limit and shorthand? | unchanged | **50 links per paste; a room default repository enables `#123`.** |
| Q16 | Restrict who may sign in? | **settled** | **Members of `GitHub:Organization` only**, checked at sign-in and every 15 minutes. |
| Q17 | Is any existing local or production data worth keeping? | unchanged | **No**: nothing is deployed; dev databases are throwaway; legacy rows are archived, not deleted. |
| Q18 | Data Protection key ring in SQL? | **moot** | **Not built.** Nothing encrypted needs to survive a restart; losing keys only signs people out. |
| Q19 | Body cap and what is stored? | unchanged | **256 KB of sanitized HTML**, no raw markdown. |
| Q20 | Chunk order OK? | **changed** | **As listed in section 11** (G1 to G7 core; G8 to G10 optional). |
| Q21 | **Organization login** for `GitHub:Organization`? | **new, you supply** | None. No default exists; Production refuses to start without it. |
| Q22 | Install on all repositories or selected ones? | new | **Selected repositories** that hold estimation issues and that every member can read. |
| Q23 | Which org roles may use the app? | new | **`admin` and `member`**; `billing_manager` refused; outside collaborators refused (not org members). |
| Q24 | Session length and re-check interval? | new | **8 hours absolute, re-check every 15 minutes**, 2 hours without a successful re-check forces sign-in. |
| Q25 | May stories come from repositories outside the org (for example a public upstream)? | new | **No**; only owner = the configured org. Add an allowlist later if needed. |
| Q26 | Does taking over the facilitator role need a confirmation or the current facilitator's consent? | new | **No.** One click, reversible by one click, audit line. |
| Q27 | After a swap, what role does the former facilitator get, and can an observer take over? | new | **Voter.** Yes, an observer may take over and then votes as facilitators do today. |
| Q28 | Can the facilitator assign the role to someone offline? | new | **No** (online players only); taking over for yourself is always allowed. |
| Q29 | If installation tokens cannot answer the membership check (spike, 2.6), accept 8-hour revocation or store user tokens? | new | **Accept the 8-hour bound** (no token store). |
| Q30 | Keep the optional room passphrase now that only org members can reach the app? | new | **Keep, unchanged.** It limits a room to people who were given it; it no longer protects the app itself. |

---

## 13. What crowndog must supply and do by hand (the box cannot)

The agent box has no browser, holds no real secret and must not run a tunnel, so these are manual and happen on
your own machine and GitHub account. The plan is approved and chunks G1 to G7 are built; the README sections "GitHub sign-in" (development) and "GitHub sign-in in Azure (chunk G7)" (production) have the exact steps and commands, and they supersede the summary below.

**crowndog must supply (decisions and values):**

1. **The GitHub organization login** (the `https://github.com/<login>` slug) for `GitHub:Organization`. The plan
   never guesses it.
2. **Who the organization owner is** and whether you can act as one (steps 1 to 3 below need an owner, or a member the
   owners made a GitHub App manager).
3. **Which repositories hold the estimation issues** (to install the app on, selected, not "all").
4. Whether the org uses **SAML SSO** and whether it is on **GitHub Enterprise Cloud** (affects the sign-in
   message and rate limits).
5. Your answer on **screenshots in issues** (decides whether G8 is ever built).

**Org-owner and manual steps (after approval; the README will carry the exact clicks):**

1. **Register a dev GitHub App owned by the organization** (organization Settings, Developer settings, GitHub Apps,
   New GitHub App; the docs page "Registering a GitHub App" has the screens). Settings: a unique name; homepage URL
   (the repo URL is fine); callback URLs `http://localhost:4200/api/auth/github/callback` and
   `http://localhost:5080/api/auth/github/callback`; leave **Expire user authorization tokens** selected; leave
   *Request user authorization (OAuth) during installation* and *Enable Device Flow* off; **uncheck Webhook
   Active**; permissions: **Repository: Issues, Read-only** and **Organization: Members, Read-only**, nothing
   else; **"Where can this GitHub App be installed?": Only on this account.**
2. **Generate a client secret and a private key** (the `.pem` download) and store them with `dotnet user-secrets` on the
   API project (the README will show the commands with placeholders). Never paste either into chat, a file in the
   repo, a screenshot or a commit.
3. **Install the app on the organization**, choosing **Only select repositories** and picking the repositories from
   supply item 3. (Only org owners and app managers see the Install button.)
4. **Manual sign-in check** after G1: sign in with your real account at `http://localhost:4200`; check that a
   non-member account (a second GitHub account you control, or a teammate who is not in the org) gets the 403 page;
   and run the spike checks of section 2.6 (they are a few `curl` calls with your own token, or a captured
   response pasted without secrets).
5. For Azure: a second (prod) GitHub App owned by the org, a Key Vault, the client secret and the private key as
   secrets and Key Vault references in the App Service settings, `GitHub__Organization` and `GitHub__ClientId` as plain
   settings, and the Azure callback URL registered on the prod app. The exact clicks and commands, the checks after
   the first start, rotation and the Trusted Types staging steps are in the README ("GitHub sign-in in Azure").
6. **After the first real sign-in (G7 leftovers, section 9):** the real-GitHub checks of section 2.6, and that you
   stay signed in after an App Service restart.

---

## 14. Sources

Read on 4 December 2026.

GitHub:
- Differences between GitHub Apps and OAuth apps: <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/differences-between-github-apps-and-oauth-apps>
- About creating GitHub Apps: <https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/about-creating-github-apps>
- **Making a GitHub App public or private** (private apps: only on the owning account, "Only members of the organization that owns it can authorize it", Install button only for org owners and app managers): <https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/making-a-github-app-public-or-private>
- **Installing your own GitHub App**: <https://docs.github.com/en/apps/using-github-apps/installing-your-own-github-app>
- Registering a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/registering-a-github-app>
- About the user authorization callback URL: <https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/about-the-user-authorization-callback-url>
- Generating a user access token for a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-user-access-token-for-a-github-app>
- Refreshing user access tokens: <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/refreshing-user-access-tokens>
- Authenticating with a GitHub App on behalf of a user (each member authorises; user token is the intersection of user and app access): <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-with-a-github-app-on-behalf-of-a-user>
- **Generating a JSON Web Token (JWT) for a GitHub App** (RS256; `iat`, `exp` at most 10 minutes, `iss` client ID): <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-json-web-token-jwt-for-a-github-app>
- **Authenticating as a GitHub App installation** (installation token expires after 1 hour; `GET /orgs/{org}/installation`; `POST /app/installations/{id}/access_tokens`): <https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-as-a-github-app-installation>
- Choosing permissions for a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/setting-up-a-github-app/choosing-permissions-for-a-github-app>
- Best practices for creating a GitHub App: <https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/best-practices-for-creating-a-github-app>
- Authorizing OAuth apps (redirect URLs, loopback, expiring tokens): <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/authorizing-oauth-apps>
- Scopes for OAuth apps: <https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/scopes-for-oauth-apps>
- **Permissions required for GitHub Apps** (organization "Members" read: `GET /user/memberships/orgs/{org}` user tokens only; `GET /orgs/{org}/members/{username}` and `/orgs/{org}/memberships/{username}` user and installation tokens): <https://docs.github.com/en/rest/authentication/permissions-required-for-github-apps>
- **REST API endpoints for organization members** ("Get an organization membership for the authenticated user", "Check organization membership for a user", status codes and response fields): <https://docs.github.com/en/rest/orgs/members>
- REST API endpoints for issues (Get an issue, media types): <https://docs.github.com/en/rest/issues/issues>
- REST API endpoints for users (Get the authenticated user): <https://docs.github.com/en/rest/users/users>
- Getting started with the REST API (media types, headers, version): <https://docs.github.com/en/rest/using-the-rest-api/getting-started-with-the-rest-api>
- **Rate limits for the REST API** (installation limits scale from 5,000 to 12,500; 15,000 on Enterprise Cloud): <https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api>
- Best practices for using the REST API (conditional requests, polling, serial requests): <https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api>
- Validating webhook deliveries: <https://docs.github.com/en/webhooks/using-webhooks/validating-webhook-deliveries>
- Webhook events and payloads (headers, 25 MB cap): <https://docs.github.com/en/webhooks/webhook-events-and-payloads>

Microsoft and Angular:
- Using external login providers with Identity in ASP.NET Core (secrets, forwarded headers, third-party providers): <https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/?view=aspnetcore-10.0>
- Persist additional claims and tokens from external providers: <https://learn.microsoft.com/en-us/aspnet/core/security/authentication/social/additional-claims?view=aspnetcore-10.0>
- `OAuthOptions.UsePkce` (default false): <https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.authentication.oauth.oauthoptions.usepkce?view=aspnetcore-10.0>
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
