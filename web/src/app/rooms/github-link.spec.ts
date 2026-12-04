import { agoText, checkGitHubLink, safeGitHubUrl } from './github-link';

describe('checkGitHubLink', () => {
  it.each([
    ['https://github.com/acme/app/issues/12', 'acme', 'app', 12],
    ['  https://github.com/acme/app/issues/12/  ', 'acme', 'app', 12],
    ['https://github.com/acme/app/issues/12#issuecomment-9', 'acme', 'app', 12],
    ['https://github.com/acme/app/issues/12?x=1', 'acme', 'app', 12],
    ['http://github.com/acme/app/issues/12', 'acme', 'app', 12],
    ['https://www.github.com/acme/app/issues/12', 'acme', 'app', 12],
    ['github.com/acme/app/issues/12', 'acme', 'app', 12],
    ['https://github.com/acme/app/pull/5', 'acme', 'app', 5],
    ['https://github.com/acme/app/pull/5/files', 'acme', 'app', 5],
    ['https://github.com/acme/app/pull/5/commits#diff-1', 'acme', 'app', 5],
    ['acme/app#7', 'acme', 'app', 7],
    ['acme/app.js#7', 'acme', 'app.js', 7],
  ])('understands %s', (input, owner, repo, number) => {
    expect(checkGitHubLink(input)).toEqual({ ok: true, owner, repo, number });
  });

  it.each([
    ['', 'Paste a link'],
    ['   ', 'Paste a link'],
    ['12', 'Name the repository too'],
    ['#12', 'Name the repository too'],
    ['https://api.github.com/repos/acme/app/issues/1', 'Only github.com'],
    ['https://github.com.evil.example/acme/app/issues/1', 'Only github.com'],
    ['https://evil.example/acme/app/issues/1', 'Only github.com'],
    ['https://user:pw@github.com/acme/app/issues/1', 'Only github.com'],
    ['https://github.com:8443/acme/app/issues/1', 'Only github.com'],
    ['ftp://github.com/acme/app/issues/1', 'Only github.com'],
    ['evil.example/acme/app/issues/1', 'Only github.com'],
    ['https://github.com/acme/app', 'not a link'],
    ['https://github.com/acme/app/discussions/1', 'not a link'],
    ['https://github.com/acme/app/issues/0', 'not a link'],
    ['https://github.com/acme/app/issues/abc', 'not a link'],
    ['https://github.com/acme/app/issues/2147483648', 'not a link'],
    ['https://github.com/acme/app/issues/1/extra', 'not a link'],
    ['https://github.com/acme/app/pull/5/files/extra', 'not a link'],
    ['https://github.com/acme/../issues/1', 'not a link'],
    ['https://github.com/acme/%2e%2e/issues/1', 'not a link'],
    ['https://github.com/-acme/app/issues/1', 'not a link'],
    ['acme/..#1', 'not a link'],
    ['javascript:alert(1)', 'not a link'],
    ['just some words', 'not a link'],
    ['https://github.com/acme/app/issues/1 https://github.com/acme/app/issues/2', 'not a link'],
    ['https://github.com/acme/app/issues/1\nhttps://github.com/acme/app/issues/2', 'not a link'],
    [`https://github.com/acme/app/issues/1?${'a'.repeat(3000)}`, 'not a link'],
  ])('refuses %s', (input, reason) => {
    const check = checkGitHubLink(input);
    expect(check.ok).toBe(false);
    expect(check.ok ? '' : check.message).toContain(reason);
  });
});

describe('safeGitHubUrl', () => {
  it('only allows https://github.com addresses', () => {
    expect(safeGitHubUrl('https://github.com/acme/app/issues/1')).toBe(
      'https://github.com/acme/app/issues/1',
    );
    for (const bad of [
      null,
      undefined,
      '',
      'javascript:alert(1)',
      'http://github.com/acme/app/issues/1',
      'https://github.com.evil.example/x',
      'https://github.com@evil.example/x',
      'https://github.com:444/x',
      'https://evil.example/https://github.com/x',
      '//github.com/x',
    ]) {
      expect(safeGitHubUrl(bad)).toBeNull();
    }
  });
});

describe('agoText', () => {
  const now = Date.parse('2026-12-04T12:00:00Z');

  it('says how long ago in words', () => {
    expect(agoText(null, now)).toBe('never');
    expect(agoText('nonsense', now)).toBe('never');
    expect(agoText('2026-12-04T11:59:40Z', now)).toBe('just now');
    expect(agoText('2026-12-04T12:00:30Z', now)).toBe('just now');
    expect(agoText('2026-12-04T11:57:00Z', now)).toBe('3 min ago');
    expect(agoText('2026-12-04T09:30:00Z', now)).toBe('2 h ago');
    expect(agoText('2026-11-29T12:00:00Z', now)).toBe('5 d ago');
  });
});
