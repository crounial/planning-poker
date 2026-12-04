// A fake GitHub for the end-to-end tests. It speaks just enough of github.com (OAuth) and api.github.com (REST)
// for the app's GitHub sign-in, and never talks to the network. Listens on 127.0.0.1 only.
//
// Settings come from the environment (Playwright sets them; every value is a fake made up per run):
//   FAKE_GITHUB_PORT          default 5090
//   FAKE_GITHUB_ORG           default fake-org
//   FAKE_GITHUB_CLIENT_ID     default fake-client-id
//   FAKE_GITHUB_CLIENT_SECRET default fake-client-secret
//   FAKE_GITHUB_PUBLIC_KEY    PEM public key matching the private key given to the API (verifies the app's JWTs)
//
// Tests steer it through /__control/* (see below). Accounts: ada (member), amy (admin), nora (not in the
// organization), pat (invitation pending), bill (billing manager), blake (organization blocks the app),
// remy (member; the test that removes someone uses this account). Any other login that is asked for becomes a
// member on the spot (display name from `next-user?name=`, or none), so tests can invent as many people as they like.
import { createHash, createPublicKey, createVerify, randomBytes } from 'node:crypto';
import { createServer } from 'node:http';

const port = Number(process.env.FAKE_GITHUB_PORT ?? 5090);
const org = process.env.FAKE_GITHUB_ORG ?? 'fake-org';
const clientId = process.env.FAKE_GITHUB_CLIENT_ID ?? 'fake-client-id';
const clientSecret = process.env.FAKE_GITHUB_CLIENT_SECRET ?? 'fake-client-secret';
const publicKeyPem = process.env.FAKE_GITHUB_PUBLIC_KEY ?? '';
const installationId = 4242;

// The same login always gets the same GitHub id, on every run, so people the database already knows stay themselves.
const idFor = (login) =>
  100_000_000 + (createHash('sha256').update(login).digest().readUInt32BE(0) % 800_000_000);

const seed = () => ({
  ada: { id: 1001, login: 'ada', name: 'Ada Lovelace', membership: 'member', inOrg: true },
  amy: { id: 1002, login: 'amy', name: null, membership: 'admin', inOrg: true },
  nora: { id: 1003, login: 'nora', name: 'Nora North', membership: 'none', inOrg: false },
  pat: { id: 1004, login: 'pat', name: 'Pat Pending', membership: 'pending', inOrg: false },
  bill: {
    id: 1005,
    login: 'bill',
    name: 'Bill Billing',
    membership: 'billing_manager',
    inOrg: false,
  },
  blake: { id: 1006, login: 'blake', name: 'Blake Blocked', membership: 'blocked', inOrg: false },
  remy: { id: 1007, login: 'remy', name: 'Remy Removed', membership: 'member', inOrg: true },
});

let users = seed();
let nextUser = 'ada';
let nextName;
let codes = new Map();
let userTokens = new Map();
let installationTokens = new Map();
let revokedUserTokens = 0;
let lastRedirectUri = null;
let lastAuthorizeQuery = null;
let calls = [];

const json = (res, status, body) => {
  res.writeHead(status, { 'content-type': 'application/json' });
  res.end(JSON.stringify(body));
};
const empty = (res, status, headers = {}) => {
  res.writeHead(status, headers);
  res.end();
};
const base64url = (buffer) => buffer.toString('base64url');
const readBody = (req) =>
  new Promise((resolve) => {
    const chunks = [];
    req.on('data', (chunk) => chunks.push(chunk));
    req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
  });
const bearer = (req) => /^Bearer (.+)$/.exec(req.headers.authorization ?? '')?.[1];
const userJson = (u) => ({
  id: u.id,
  login: u.login,
  name: u.name,
  avatar_url: `https://avatars.githubusercontent.com/u/${u.id}?v=4`,
});

function verifyAppJwt(token) {
  const parts = (token ?? '').split('.');
  if (parts.length !== 3 || !publicKeyPem) return false;
  const verifier = createVerify('RSA-SHA256');
  verifier.update(`${parts[0]}.${parts[1]}`);
  if (!verifier.verify(createPublicKey(publicKeyPem), Buffer.from(parts[2], 'base64url')))
    return false;
  const header = JSON.parse(Buffer.from(parts[0], 'base64url').toString());
  const claims = JSON.parse(Buffer.from(parts[1], 'base64url').toString());
  const now = Math.floor(Date.now() / 1000);
  return (
    header.alg === 'RS256' &&
    claims.iss === clientId &&
    claims.iat <= now &&
    claims.exp > now &&
    claims.exp - now <= 600
  );
}

function approve(res, url, login) {
  const redirectUri = url.searchParams.get('redirect_uri');
  const state = url.searchParams.get('state');
  if (login === '__cancel') {
    return empty(res, 302, {
      location: `${redirectUri}?error=access_denied&state=${encodeURIComponent(state)}`,
    });
  }
  const code = `fake-code-${randomBytes(12).toString('hex')}`;
  codes.set(code, {
    login,
    redirectUri,
    challenge: url.searchParams.get('code_challenge'),
    method: url.searchParams.get('code_challenge_method'),
  });
  return empty(res, 302, {
    location: `${redirectUri}?code=${code}&state=${encodeURIComponent(state)}`,
  });
}

async function handle(req, res) {
  const url = new URL(req.url, `http://127.0.0.1:${port}`);
  const path = url.pathname;
  const method = req.method ?? 'GET';
  if (!path.startsWith('/__control')) calls.push(`${method} ${path}`);

  // --- Test controls ---------------------------------------------------------------------------
  if (path === '/__control/health') return json(res, 200, { ok: true });
  if (path === '/__control/reset' && method === 'POST') {
    users = seed();
    nextUser = 'ada';
    nextName = undefined;
    codes = new Map();
    userTokens = new Map();
    revokedUserTokens = 0;
    lastRedirectUri = null;
    lastAuthorizeQuery = null;
    calls = [];
    return empty(res, 204);
  }
  if (path === '/__control/next-user' && method === 'POST') {
    nextUser = url.searchParams.get('login') ?? 'ada';
    nextName = url.searchParams.get('name') ?? undefined;
    if (!users[nextUser]) {
      users[nextUser] = {
        id: idFor(nextUser),
        login: nextUser,
        name: null,
        membership: 'member',
        inOrg: true,
      };
    }
    if (nextName !== undefined) users[nextUser].name = nextName;
    return empty(res, 204);
  }
  if (path === '/__control/remove-member' && method === 'POST') {
    const user = users[url.searchParams.get('login') ?? ''];
    if (user) Object.assign(user, { membership: 'none', inOrg: false });
    return empty(res, 204);
  }
  if (path === '/__control/state') {
    return json(res, 200, { lastRedirectUri, lastAuthorizeQuery, revokedUserTokens, calls });
  }

  // --- github.com: authorize and token exchange ------------------------------------------------
  if (path === '/login/oauth/authorize' && method === 'GET') {
    lastRedirectUri = url.searchParams.get('redirect_uri');
    lastAuthorizeQuery = Object.fromEntries(url.searchParams);
    if (url.searchParams.get('client_id') !== clientId)
      return json(res, 404, { error: 'unknown client' });
    if (url.searchParams.get('prompt') === 'select_account') {
      // The account picker: one link per account.
      const links = Object.values(users)
        .map((u) => {
          const approveUrl = new URL(url);
          approveUrl.pathname = '/login/oauth/authorize/approve';
          approveUrl.searchParams.set('as', u.login);
          return `<li><a href="${approveUrl.pathname}${approveUrl.search.replaceAll('&', '&amp;')}">${u.login}</a></li>`;
        })
        .join('');
      res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
      return res.end(
        `<!doctype html><title>Choose an account</title><h1>Choose an account</h1><ul>${links}</ul>`,
      );
    }
    return approve(res, url, nextUser);
  }
  if (path === '/login/oauth/authorize/approve' && method === 'GET') {
    return approve(res, url, url.searchParams.get('as') ?? 'ada');
  }
  if (path === '/login/oauth/access_token' && method === 'POST') {
    const form = new URLSearchParams(await readBody(req));
    if (form.get('client_id') !== clientId || form.get('client_secret') !== clientSecret) {
      return json(res, 200, { error: 'incorrect_client_credentials' });
    }
    const issued = codes.get(form.get('code') ?? '');
    codes.delete(form.get('code') ?? '');
    const verifier = form.get('code_verifier') ?? '';
    const challenge = base64url(createHash('sha256').update(verifier).digest());
    if (
      !issued ||
      issued.method !== 'S256' ||
      !verifier ||
      challenge !== issued.challenge ||
      form.get('redirect_uri') !== issued.redirectUri
    ) {
      return json(res, 200, { error: 'bad_verification_code' });
    }
    const token = `ghu_fake${randomBytes(12).toString('hex')}`;
    userTokens.set(token, users[issued.login]);
    return json(res, 200, { access_token: token, token_type: 'bearer', scope: '' });
  }

  // --- api.github.com: signed in as the person ---------------------------------------------------
  if (path === '/user' && method === 'GET') {
    const user = userTokens.get(bearer(req));
    return user ? json(res, 200, userJson(user)) : empty(res, 401);
  }
  const membership = /^\/user\/memberships\/orgs\/([^/]+)$/.exec(path);
  if (membership && method === 'GET') {
    const user = userTokens.get(bearer(req));
    if (!user) return empty(res, 401);
    if (user.membership === 'none') return empty(res, 404);
    if (user.membership === 'blocked') return empty(res, 403);
    return json(res, 200, {
      state: user.membership === 'pending' ? 'pending' : 'active',
      role: user.membership === 'pending' ? 'member' : user.membership,
      organization: { login: membership[1] },
      user: userJson(user),
    });
  }
  if (/^\/applications\/[^/]+\/token$/.test(path) && method === 'DELETE') {
    const expected = Buffer.from(`${clientId}:${clientSecret}`).toString('base64');
    if (req.headers.authorization !== `Basic ${expected}`) return empty(res, 401);
    const { access_token: token } = JSON.parse((await readBody(req)) || '{}');
    if (userTokens.delete(token)) revokedUserTokens += 1;
    return empty(res, 204);
  }

  // --- api.github.com: signed in as the app ------------------------------------------------------
  if (path === `/orgs/${org}/installation` && method === 'GET') {
    if (!verifyAppJwt(bearer(req))) return empty(res, 401);
    return json(res, 200, {
      id: installationId,
      account: { login: org },
      repository_selection: 'selected',
    });
  }
  if (path === `/app/installations/${installationId}/access_tokens` && method === 'POST') {
    if (!verifyAppJwt(bearer(req))) return empty(res, 401);
    const token = `ghs_fake${randomBytes(12).toString('hex')}`;
    const expires = new Date(Date.now() + 60 * 60 * 1000);
    installationTokens.set(token, expires.getTime());
    return json(res, 201, { token, expires_at: expires.toISOString().replace(/\.\d+Z$/, 'Z') });
  }
  const member = new RegExp(`^/orgs/${org}/members/([^/]+)$`).exec(path);
  if (member && method === 'GET') {
    const expires = installationTokens.get(bearer(req));
    if (!expires || expires <= Date.now()) return empty(res, 401);
    const user = users[member[1]];
    return user?.inOrg ? empty(res, 204) : empty(res, 404);
  }

  return empty(res, 404);
}

createServer((req, res) => {
  handle(req, res).catch((error) => {
    console.error('fake github error:', error.message);
    if (!res.headersSent) empty(res, 500);
  });
}).listen(port, '127.0.0.1', () => console.log(`fake GitHub on http://127.0.0.1:${port}`));
