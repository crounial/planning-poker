import {
  agoText,
  checkGitHubLink,
  parseGitHubLinks,
  pasteSummary,
  safeGitHubUrl,
} from './github-link';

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

describe('checkGitHubLink with a default repository', () => {
  it.each(['#12', '12', ' #12 '])('reads %s as the default repository issue', (input) => {
    expect(checkGitHubLink(input, 'acme/app')).toEqual({
      ok: true,
      owner: 'acme',
      repo: 'app',
      number: 12,
    });
  });

  it('still refuses a bare number without one, and a number that is not an issue number', () => {
    expect(checkGitHubLink('#12', null)).toMatchObject({ ok: false });
    expect(checkGitHubLink('#12', undefined)).toMatchObject({ ok: false });
    expect(checkGitHubLink('#0', 'acme/app')).toMatchObject({ ok: false });
    expect(checkGitHubLink('#99999999999', 'acme/app')).toMatchObject({ ok: false });
  });

  it('lets a full link win over the default', () => {
    expect(checkGitHubLink('https://github.com/acme/other/issues/3', 'acme/app')).toEqual({
      ok: true,
      owner: 'acme',
      repo: 'other',
      number: 3,
    });
  });
});

describe('parseGitHubLinks', () => {
  const links = (text: string, repo?: string) => parseGitHubLinks(text, repo).toAdd;

  it('splits on lines, spaces and commas and keeps the pasted order', () => {
    expect(
      links(
        'https://github.com/acme/app/issues/3\nacme/app#1, acme/app#2   https://github.com/acme/app/pull/9/files',
      ),
    ).toEqual([
      'https://github.com/acme/app/issues/3',
      'acme/app#1',
      'acme/app#2',
      'https://github.com/acme/app/pull/9/files',
    ]);
  });

  it('tolerates bullets, numbering, markdown links, angle brackets and trailing punctuation', () => {
    const pasted = [
      '- [Login page](https://github.com/acme/app/issues/1)',
      '* https://github.com/acme/app/issues/2.',
      '1. <https://github.com/acme/app/issues/3>',
      '2) acme/app#4;',
      '• (https://github.com/acme/app/issues/5)',
      '[Title](<https://github.com/acme/app/issues/6> "tooltip")',
    ].join('\r\n');

    expect(links(pasted)).toEqual([
      'https://github.com/acme/app/issues/1',
      'https://github.com/acme/app/issues/2',
      'https://github.com/acme/app/issues/3',
      'acme/app#4',
      'https://github.com/acme/app/issues/5',
      'https://github.com/acme/app/issues/6',
    ]);
  });

  it('counts the same issue written two ways once, keeping the first', () => {
    const pasted = parseGitHubLinks(
      'acme/app#1\nhttps://github.com/ACME/App/issues/1#issuecomment-4\nacme/app#2\nacme/app#1',
    );

    expect(pasted.toAdd).toEqual(['acme/app#1', 'acme/app#2']);
    expect(pasted.repeats).toBe(2);
    expect(pasted.items.map((item) => item.repeat)).toEqual([false, true, false, true]);
  });

  it('reports what it could not read without dropping it from the list', () => {
    const pasted = parseGitHubLinks(
      'acme/app#1\nhello\nhttps://gitlab.com/o/r/issues/1\nhttps://github.com/acme/app/issues/0',
    );

    expect(pasted.unrecognised).toBe(3);
    expect(pasted.toAdd).toEqual(['acme/app#1']);
    expect(pasted.items.map((item) => item.check.ok)).toEqual([true, false, false, false]);
    expect(pasteSummary(pasted)).toBe('4 links found, 3 not recognised');
  });

  it('uses the default repository for bare numbers', () => {
    expect(links('#1\n2\nacme/app#3', 'acme/app')).toEqual(['#1', '2', 'acme/app#3']);
    expect(parseGitHubLinks('#1\n2', null).unrecognised).toBe(2);
  });

  it('summarises counts in plain words', () => {
    expect(pasteSummary(parseGitHubLinks(''))).toBe('0 links found');
    expect(pasteSummary(parseGitHubLinks('acme/app#1'))).toBe('1 link found');
    expect(pasteSummary(parseGitHubLinks('acme/app#1 acme/app#1 nope'))).toBe(
      '3 links found, 1 not recognised, 1 repeated',
    );
  });

  it('handles a long paste of 80 links in order', () => {
    const text = Array.from({ length: 80 }, (_, i) => `acme/app#${i + 1}`).join('\n');
    const pasted = parseGitHubLinks(text);

    expect(pasted.toAdd).toHaveLength(80);
    expect(pasted.toAdd[79]).toBe('acme/app#80');
  });
});
