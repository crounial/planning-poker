/**
 * What a pasted GitHub link means, checked in the browser for instant feedback. The server parses it again, strictly,
 * and is the authority: it never fetches anything a person typed, it builds the API address itself from the owner,
 * repository and number found here. These rules mirror the server's `GitHubIssueLinkParser`.
 */
export type GitHubLinkCheck =
  | { readonly ok: true; readonly owner: string; readonly repo: string; readonly number: number }
  | { readonly ok: false; readonly message: string };

const OWNER = /^[A-Za-z0-9][A-Za-z0-9-]{0,38}$/;
const REPO = /^[A-Za-z0-9._-]{1,100}$/;
const NUMBER = /^[0-9]{1,10}$/;
const SHORTHAND = /^([A-Za-z0-9-]{1,39})\/([A-Za-z0-9._-]{1,100})#([0-9]{1,10})$/;
const NUMBER_ONLY = /^#?[0-9]{1,10}$/;
const MAX_INPUT = 2048;
const MAX_ISSUE_NUMBER = 2_147_483_647;

/** The most links one paste may add (the server's limit too). */
export const MAX_BULK_LINKS = 50;

const NEEDS_REPOSITORY =
  'Name the repository too: paste the link, or write it as owner/repo#123. Or set a default repository for this room and write just #123.';

const NOT_A_LINK =
  'That is not a link to a GitHub issue or pull request. It should look like https://github.com/owner/repo/issues/123.';

function fail(message: string): GitHubLinkCheck {
  return { ok: false, message };
}

function hasForbiddenCharacter(text: string): boolean {
  for (const character of text) {
    const code = character.codePointAt(0) ?? 0;
    if (
      /\s/u.test(character) ||
      code <= 0x1f ||
      (code >= 0x7f && code <= 0x9f) ||
      (code >= 0x202a && code <= 0x202e)
    ) {
      return true;
    }
  }
  return false;
}

function build(owner: string, repo: string, digits: string): GitHubLinkCheck {
  const number = Number(digits);
  if (
    !OWNER.test(owner) ||
    !REPO.test(repo) ||
    repo === '.' ||
    repo === '..' ||
    !NUMBER.test(digits) ||
    number < 1 ||
    number > MAX_ISSUE_NUMBER
  ) {
    return fail(NOT_A_LINK);
  }
  return { ok: true, owner, repo, number };
}

/** Checks the shape of a link. Whether the owner is the organization is the server's call. */
export function checkGitHubLink(input: string, defaultRepository?: string | null): GitHubLinkCheck {
  const text = input.trim();
  if (text.length === 0) {
    return fail('Paste a link to a GitHub issue or pull request.');
  }
  // One link only: no whitespace or control characters inside it.
  if (text.length > MAX_INPUT || hasForbiddenCharacter(text)) {
    return fail(NOT_A_LINK);
  }
  if (NUMBER_ONLY.test(text)) {
    const slash = defaultRepository?.indexOf('/') ?? -1;
    return defaultRepository && slash > 0
      ? build(
          defaultRepository.slice(0, slash),
          defaultRepository.slice(slash + 1),
          text.replace('#', ''),
        )
      : fail(NEEDS_REPOSITORY);
  }
  const shorthand = SHORTHAND.exec(text);
  if (shorthand) {
    return build(shorthand[1], shorthand[2], shorthand[3]);
  }

  let candidate = text;
  if (!text.includes('://')) {
    if (!/^(www\.)?github\.com\//i.test(text)) {
      return /^[^/?#]*\./.test(text)
        ? fail('Only github.com issue links are supported.')
        : fail(NOT_A_LINK);
    }
    candidate = `https://${text}`;
  }

  let url: URL;
  try {
    url = new URL(candidate);
  } catch {
    return fail(NOT_A_LINK);
  }
  const host = url.hostname.toLowerCase();
  if (
    (host !== 'github.com' && host !== 'www.github.com') ||
    (url.protocol !== 'https:' && url.protocol !== 'http:') ||
    url.username !== '' ||
    url.password !== '' ||
    url.port !== ''
  ) {
    return fail('Only github.com issue links are supported.');
  }

  const segments = url.pathname.split('/').filter((segment) => segment.length > 0);
  if (segments.length < 4) {
    return fail(NOT_A_LINK);
  }
  const [owner, repo, kind, digits, tail, ...rest] = segments;
  const shapeOk =
    kind === 'issues'
      ? tail === undefined
      : kind === 'pull' &&
        rest.length === 0 &&
        (tail === undefined || tail === 'files' || tail === 'commits' || tail === 'checks');
  return shapeOk ? build(owner, repo, digits) : fail(NOT_A_LINK);
}

/**
 * The address to put in a link, or null. Only an https://github.com/ address is ever linked, whatever the server
 * sent, so a surprise in the data cannot become a link to somewhere else.
 */
export function safeGitHubUrl(url: string | null | undefined): string | null {
  if (typeof url !== 'string' || !url.startsWith('https://github.com/')) {
    return null;
  }
  try {
    const parsed = new URL(url);
    return parsed.origin === 'https://github.com' && parsed.username === '' ? parsed.href : null;
  } catch {
    return null;
  }
}

/** "just now", "3 min ago", "2 h ago" or "5 d ago". */
export function agoText(from: string | null, nowMs: number): string {
  if (from === null) {
    return 'never';
  }
  const then = Date.parse(from);
  if (Number.isNaN(then)) {
    return 'never';
  }
  const minutes = Math.floor(Math.max(0, nowMs - then) / 60_000);
  if (minutes < 1) {
    return 'just now';
  }
  if (minutes < 60) {
    return `${minutes} min ago`;
  }
  const hours = Math.floor(minutes / 60);
  return hours < 24 ? `${hours} h ago` : `${Math.floor(hours / 24)} d ago`;
}

/** One thing found in a paste. */
export interface PastedLink {
  /** The text as it will be sent. */
  readonly text: string;
  readonly check: GitHubLinkCheck;
  /** `owner/repo#123` in lower case when the link is understood: what makes two links the same issue. */
  readonly key: string | null;
  /** True when an earlier link in the paste is the same issue (so this one is left out). */
  readonly repeat: boolean;
}

export interface PastedLinks {
  readonly items: readonly PastedLink[];
  /** The links to send, in pasted order, without the unrecognised ones and the repeats. */
  readonly toAdd: readonly string[];
  readonly unrecognised: number;
  readonly repeats: number;
}

const BULLET = /^\s*(?:[-*+\u2022]|\d{1,3}[.)])\s+/u;
const MARKDOWN_LINK = /\[[^\]]*\]\(\s*<?([^)\s>]+)>?[^)]*\)/gu;

/**
 * Splits a paste into links the way a person writes them: one per line or separated by spaces or commas, with
 * bullets, `- [Title](url)` markdown links and `<url>` wrappers tolerated. Order is kept; the same issue written two
 * ways counts once. The server parses every link again and is the authority.
 */
export function parseGitHubLinks(text: string, defaultRepository?: string | null): PastedLinks {
  const tokens: string[] = [];
  for (const line of text.split(/\r\n|\r|\n/u)) {
    const plain = line.replace(BULLET, '').replace(MARKDOWN_LINK, ' $1 ');
    for (const piece of plain.split(/[\s,;]+/u)) {
      const token = piece.replace(/^[<(["'`]+/u, '').replace(/[>)\]"'`.:]+$/u, '');
      if (token.length > 0) {
        tokens.push(token);
      }
    }
  }

  const seen = new Set<string>();
  const items: PastedLink[] = [];
  const toAdd: string[] = [];
  let unrecognised = 0;
  let repeats = 0;
  for (const token of tokens) {
    const check = checkGitHubLink(token, defaultRepository);
    if (!check.ok) {
      unrecognised++;
      items.push({ text: token, check, key: null, repeat: false });
      continue;
    }
    const key = `${check.owner}/${check.repo}#${check.number}`.toLowerCase();
    const repeat = seen.has(key);
    seen.add(key);
    if (repeat) {
      repeats++;
    } else {
      toAdd.push(token);
    }
    items.push({ text: token, check, key, repeat });
  }
  return { items, toAdd, unrecognised, repeats };
}

/** "27 links found, 2 not recognised, 1 repeated" */
export function pasteSummary(pasted: PastedLinks): string {
  const parts = [`${pasted.items.length} ${pasted.items.length === 1 ? 'link' : 'links'} found`];
  if (pasted.unrecognised > 0) {
    parts.push(`${pasted.unrecognised} not recognised`);
  }
  if (pasted.repeats > 0) {
    parts.push(`${pasted.repeats} repeated`);
  }
  return parts.join(', ');
}
