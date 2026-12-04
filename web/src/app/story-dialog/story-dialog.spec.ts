import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MANUAL_STORY, settle, typeInto } from '../../testing/test-helpers';
import { StoryDraftRequest, StoryInfo } from '../rooms/models';
import { BulkView, DuplicateStory, StoryDialog, titleProblem, trimmedOrNull } from './story-dialog';

const existing: StoryInfo = {
  id: 's-1',
  title: 'Login page',
  description: 'Email and password',
  status: 'Pending',
  sortOrder: 1,
  currentRound: 1,
  finalEstimate: null,
  voteCount: 0,
  roundStartedAt: null,
  ...MANUAL_STORY,
};

@Component({
  imports: [StoryDialog],
  template: `<app-story-dialog
    [(open)]="open"
    [story]="story()"
    [busy]="busy()"
    [problems]="problems()"
    [duplicate]="duplicate()"
    (saved)="drafts.push($event)"
    [defaultRepository]="defaultRepository()"
    [repositoryProblem]="repositoryProblem()"
    [bulk]="bulk()"
    (linkAdded)="links.push($event)"
    (linksAdded)="bulkLinks.push($event)"
    (retryFailed)="retried.push($event)"
    (repositoryChanged)="repositories.push($event)"
    (showDuplicate)="shown.push($event)"
  />`,
})
class Host {
  readonly open = signal(false);
  readonly story = signal<StoryInfo | null>(null);
  readonly busy = signal(false);
  readonly problems = signal<string[]>([]);
  readonly duplicate = signal<DuplicateStory | null>(null);
  readonly defaultRepository = signal<string | null>(null);
  readonly repositoryProblem = signal<string | null>(null);
  readonly bulk = signal<BulkView | null>(null);
  readonly bulkLinks: string[][] = [];
  readonly retried: string[][] = [];
  readonly repositories: string[] = [];
  readonly drafts: StoryDraftRequest[] = [];
  readonly links: string[] = [];
  readonly shown: string[] = [];
}

describe('StoryDialog', () => {
  async function show(story: StoryInfo | null = null) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.story.set(story);
    fixture.componentInstance.open.set(true);
    const root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
    return { fixture, root, host: fixture.componentInstance };
  }

  async function textOnly(fixture: ComponentFixture<Host>, root: HTMLElement) {
    root.querySelector<HTMLButtonElement>('#story-mode-text')!.click();
    await settle(fixture);
  }

  it('starts on the GitHub issue tab for a new story, with the link field first', async () => {
    const { root } = await show();
    expect(root.querySelector('h2')?.textContent).toBe('New story');
    expect(root.querySelector('form')?.firstElementChild?.tagName).toBe('H2');
    expect(root.querySelector('#story-mode-github')?.getAttribute('aria-selected')).toBe('true');
    expect(root.querySelector('#story-mode-text')?.getAttribute('aria-selected')).toBe('false');
    expect(root.querySelector('[role="tabpanel"]')?.getAttribute('aria-labelledby')).toBe(
      'story-mode-github',
    );
    expect((root.querySelector('#story-link') as HTMLTextAreaElement).value).toBe('');
    expect(root.querySelector('#story-title')).toBeNull();
    expect(root.querySelector('button[type="submit"]')?.textContent?.trim()).toBe('Add story');
  });

  it('sends the pasted link from Add, and from Enter', async () => {
    const { fixture, root, host } = await show();
    typeInto(root, '#story-link', '  https://github.com/acme/app/issues/12  ');
    await settle(fixture);
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle(fixture);
    expect(host.links).toEqual(['https://github.com/acme/app/issues/12']);

    typeInto(root, '#story-link', 'acme/app#13');
    root
      .querySelector('#story-link')!
      .dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', cancelable: true }));
    await settle(fixture);
    expect(host.links).toEqual(['https://github.com/acme/app/issues/12', 'acme/app#13']);
    expect(host.drafts).toEqual([]);
  });

  it('checks the link before sending it', async () => {
    const { fixture, root, host } = await show();
    for (const [link, message] of [
      ['', 'Paste a link'],
      ['https://evil.example/acme/app/issues/1', 'Only github.com issue links are supported.'],
      ['12', 'Name the repository too'],
      ['https://github.com/acme/app', 'not a link'],
    ]) {
      typeInto(root, '#story-link', link);
      await settle(fixture);
      root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle(fixture);
      expect(root.querySelector('[role="alert"]')?.textContent).toContain(message);
      expect(root.querySelector('#story-link')?.getAttribute('aria-invalid')).toBe('true');
    }
    expect(host.links).toEqual([]);
  });

  it('switches to Text only with the arrow keys or a click, and back', async () => {
    const { fixture, root } = await show();
    root
      .querySelector('#story-mode-github')!
      .dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', cancelable: true }));
    await settle(fixture);
    expect(root.querySelector('#story-mode-text')?.getAttribute('aria-selected')).toBe('true');
    expect(root.querySelector('#story-mode-text')?.getAttribute('tabindex')).toBe('0');
    expect(root.querySelector('#story-mode-github')?.getAttribute('tabindex')).toBe('-1');
    expect(root.querySelector('#story-link')).toBeNull();
    expect(root.querySelector('#story-title')).not.toBeNull();

    root.querySelector<HTMLButtonElement>('#story-mode-github')!.click();
    await settle(fixture);
    expect(root.querySelector('#story-link')).not.toBeNull();
  });

  it('reopens on the GitHub tab', async () => {
    const { fixture, root, host } = await show();
    await textOnly(fixture, root);
    host.open.set(false);
    await settle(fixture);
    host.open.set(true);
    await settle(fixture);
    expect(root.querySelector('#story-mode-github')?.getAttribute('aria-selected')).toBe('true');
  });

  it('offers to show the story a duplicate link is already', async () => {
    const { fixture, root, host } = await show();
    host.problems.set(['Already in this room as story 3.']);
    host.duplicate.set({ storyId: 's-3', position: 3 });
    await settle(fixture);
    const button = root.querySelector<HTMLButtonElement>('.story-show-duplicate')!;
    expect(button.textContent?.trim()).toBe('Show story 3');
    button.click();
    expect(host.shown).toEqual(['s-3']);
  });

  it('has no tabs when editing', async () => {
    const { root } = await show(existing);
    expect(root.querySelector('[role="tablist"]')).toBeNull();
    expect(root.querySelector('#story-link')).toBeNull();
  });

  it('starts from the story being edited, again each time it opens', async () => {
    const { fixture, root, host } = await show(existing);
    expect(root.querySelector('h2')?.textContent).toBe('Edit story');
    expect((root.querySelector('#story-title') as HTMLInputElement).value).toBe('Login page');
    expect((root.querySelector('#story-description') as HTMLTextAreaElement).value).toBe(
      'Email and password',
    );

    typeInto(root, '#story-title', 'Changed');
    host.open.set(false);
    await settle(fixture);
    host.open.set(true);
    await settle(fixture);
    expect((root.querySelector('#story-title') as HTMLInputElement).value).toBe('Login page');
  });

  it('sends a trimmed draft, and null for an empty description', async () => {
    const { fixture, root, host } = await show();
    await textOnly(fixture, root);
    typeInto(root, '#story-title', '  Export  ');
    await settle(fixture);
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle(fixture);
    expect(host.drafts).toEqual([{ title: 'Export', description: null }]);
  });

  it('refuses an empty or over-long title without sending', async () => {
    const { fixture, root, host } = await show();
    await textOnly(fixture, root);
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle(fixture);
    expect(host.drafts).toEqual([]);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Title is required');
    expect(root.querySelector('#story-title')?.getAttribute('aria-describedby')).toBe(
      'story-dialog-error',
    );
  });

  it('shows what the server said and locks the fields while saving', async () => {
    const { fixture, root, host } = await show();
    host.problems.set(['The room is closed.']);
    host.busy.set(true);
    await settle(fixture);
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('The room is closed.');
    expect((root.querySelector('#story-link') as HTMLTextAreaElement).readOnly).toBe(true);
    await textOnly(fixture, root);
    expect((root.querySelector('#story-title') as HTMLInputElement).readOnly).toBe(true);
    expect((root.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it('closes from Cancel', async () => {
    const { fixture, root, host } = await show();
    (root.querySelector('.actions button.secondary') as HTMLButtonElement).click();
    await settle(fixture);
    expect(host.open()).toBe(false);
    expect(root.querySelector('form')).toBeNull();
  });

  describe('several links at once', () => {
    const five = ['acme/app#1', 'acme/app#2', 'acme/app#3', 'acme/app#4', 'acme/app#5'].join('\n');

    async function paste(text: string) {
      const shown = await show();
      typeInto(shown.root, '#story-link', text);
      await settle(shown.fixture);
      return shown;
    }

    const submit = (root: HTMLElement) =>
      root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));

    it('previews what was found before anything is sent', async () => {
      const { root } = await paste(`${five}\nacme/app#2\nhello`);

      expect(root.querySelector('.paste-summary')?.textContent?.trim()).toBe(
        '7 links found, 1 not recognised, 1 repeated',
      );
      const rows = Array.from(root.querySelectorAll('.paste-preview li'));
      expect(rows).toHaveLength(7);
      expect(rows[5].textContent).toContain('repeated, left out');
      expect(rows[6].textContent).toContain('not recognised');
      expect(root.querySelector('button[type="submit"]')?.textContent?.trim()).toBe(
        'Add 5 stories',
      );
    });

    it('sends the links once, in pasted order, without the repeats and the unrecognised ones', async () => {
      const { fixture, root, host } = await paste(
        `acme/app#3\nnope\nacme/app#1\nacme/app#3\nacme/app#2`,
      );
      submit(root);
      await settle(fixture);

      expect(host.bulkLinks).toEqual([['acme/app#3', 'acme/app#1', 'acme/app#2']]);
      expect(host.links).toEqual([]);
    });

    it('lets Enter start a new line once several are pasted, and Ctrl+Enter adds them', async () => {
      const { fixture, root, host } = await paste(five);
      const field = root.querySelector('#story-link')!;

      const plain = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
      field.dispatchEvent(plain);
      await settle(fixture);
      expect(plain.defaultPrevented).toBe(false);
      expect(host.bulkLinks).toEqual([]);

      const control = new KeyboardEvent('keydown', {
        key: 'Enter',
        ctrlKey: true,
        cancelable: true,
      });
      field.dispatchEvent(control);
      await settle(fixture);
      expect(control.defaultPrevented).toBe(true);
      expect(host.bulkLinks).toHaveLength(1);
    });

    it('treats one link as before: Enter adds it and nothing is previewed', async () => {
      const { fixture, root, host } = await paste('acme/app#9');
      expect(root.querySelector('.paste-preview')).toBeNull();
      root
        .querySelector('#story-link')!
        .dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', cancelable: true }));
      await settle(fixture);

      expect(host.links).toEqual(['acme/app#9']);
      expect(host.bulkLinks).toEqual([]);
    });

    it('refuses more than 50 at once and says how many it found', async () => {
      const many = Array.from({ length: 51 }, (_, i) => `acme/app#${i + 1}`).join('\n');
      const { fixture, root, host } = await paste(many);

      expect(root.querySelector('.field-error')?.textContent).toContain('51 links');
      expect((root.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(
        true,
      );
      submit(root);
      await settle(fixture);
      expect(host.bulkLinks).toEqual([]);
    });

    it('says so when nothing pasted looks like a link', async () => {
      const { fixture, root, host } = await paste('hello\nthere');
      submit(root);
      await settle(fixture);

      expect(root.querySelector('#story-dialog-error')?.textContent).toContain('None of those');
      expect(host.bulkLinks).toEqual([]);
    });

    it('shows progress while the server adds them', async () => {
      const { fixture, root, host } = await show();
      host.bulk.set({ phase: 'running', total: 12, added: 5, results: [] });
      await settle(fixture);

      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Adding… 5 of 12 so far');
      const progress = root.querySelector('progress')!;
      expect(progress.max).toBe(12);
      expect(progress.value).toBe(5);
      expect(root.querySelector('#story-link')).toBeNull();
    });

    it('lists a result per link and offers to retry only the ones that may work later', async () => {
      const { fixture, root, host } = await show();
      host.bulk.set({
        phase: 'done',
        total: 6,
        added: 2,
        results: [
          { input: 'acme/app#1', status: 'Added', key: 'acme/app#1', title: 'One' },
          { input: 'acme/app#2', status: 'Duplicate', message: 'Already in this room as story 2.' },
          {
            input: 'acme/hidden#3',
            status: 'NotFound',
            message: 'Not found, or the app is not installed on acme/hidden.',
          },
          { input: 'nope', status: 'Invalid', message: 'That is not a link' },
          { input: 'acme/app#5', status: 'RateLimited', message: 'Not tried yet: slow down' },
          { input: 'acme/app#6', status: 'Added', key: 'acme/app#6', title: 'Six' },
        ],
      });
      await settle(fixture);

      const items = Array.from(root.querySelectorAll('.bulk-item'));
      expect(items.map((item) => item.getAttribute('data-status'))).toEqual([
        'Added',
        'Duplicate',
        'NotFound',
        'Invalid',
        'RateLimited',
        'Added',
      ]);
      expect(items[0].textContent).toContain('acme/app#1 One');
      expect(items[1].textContent).toContain('Already in this room as story 2.');
      expect(root.querySelector('.bulk-summary')?.textContent).toContain('Added 2 of 6');

      const retry = root.querySelector<HTMLButtonElement>('.bulk-retry')!;
      expect(retry.textContent).toContain('Retry failed (2)');
      retry.click();
      await settle(fixture);
      expect(host.retried).toEqual([['acme/hidden#3', 'acme/app#5']]);
      expect(root.querySelector('.actions button.secondary')?.textContent?.trim()).toBe('Done');
    });

    it('has no retry when everything was added', async () => {
      const { fixture, root, host } = await show();
      host.bulk.set({
        phase: 'done',
        total: 1,
        added: 1,
        results: [{ input: 'acme/app#1', status: 'Added', key: 'acme/app#1', title: 'One' }],
      });
      await settle(fixture);

      expect(root.querySelector('.bulk-retry')).toBeNull();
    });
  });

  describe('default repository', () => {
    it('shows what the room has and lets the facilitator set or clear it', async () => {
      const { fixture, root, host } = await show();
      host.defaultRepository.set('acme/app');
      await settle(fixture);
      const input = root.querySelector<HTMLInputElement>('#story-default-repo')!;
      expect(input.value).toBe('acme/app');
      expect(root.querySelector('#story-default-repo-hint')?.textContent).toContain(
        '#123 means acme/app#123',
      );

      typeInto(root, '#story-default-repo', 'other');
      await settle(fixture);
      root.querySelectorAll<HTMLButtonElement>('.default-repo-row button')[0].click();
      await settle(fixture);
      expect(host.repositories).toEqual(['other']);

      root.querySelectorAll<HTMLButtonElement>('.default-repo-row button')[1].click();
      await settle(fixture);
      expect(host.repositories).toEqual(['other', '']);
    });

    it('lets a bare number through once the room has one, and not before', async () => {
      const { fixture, root, host } = await show();
      typeInto(root, '#story-link', '#12');
      await settle(fixture);
      root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle(fixture);
      expect(host.links).toEqual([]);
      expect(root.querySelector('#story-dialog-error')?.textContent).toContain(
        'Name the repository',
      );

      host.defaultRepository.set('acme/app');
      await settle(fixture);
      root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await settle(fixture);
      expect(host.links).toEqual(['#12']);
    });

    it('shows why a repository was refused', async () => {
      const { fixture, root, host } = await show();
      host.repositoryProblem.set('Only issues in acme can be added.');
      await settle(fixture);

      expect(root.querySelector('.default-repo [role="alert"]')?.textContent).toContain(
        'Only issues in acme',
      );
      expect(root.querySelector('#story-default-repo')?.getAttribute('aria-invalid')).toBe('true');
    });
  });
});

describe('story draft helpers', () => {
  it('checks the title length and trims the description', () => {
    expect(titleProblem('')).not.toBeNull();
    expect(titleProblem('x'.repeat(201))).not.toBeNull();
    expect(titleProblem('x'.repeat(200))).toBeNull();
    expect(trimmedOrNull('   ')).toBeNull();
    expect(trimmedOrNull(' hi ')).toBe('hi');
  });
});
