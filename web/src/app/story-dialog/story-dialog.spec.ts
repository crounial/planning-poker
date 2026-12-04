import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MANUAL_STORY, settle, typeInto } from '../../testing/test-helpers';
import { StoryDraftRequest, StoryInfo } from '../rooms/models';
import { DuplicateStory, StoryDialog, titleProblem, trimmedOrNull } from './story-dialog';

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
    (linkAdded)="links.push($event)"
    (showDuplicate)="shown.push($event)"
  />`,
})
class Host {
  readonly open = signal(false);
  readonly story = signal<StoryInfo | null>(null);
  readonly busy = signal(false);
  readonly problems = signal<string[]>([]);
  readonly duplicate = signal<DuplicateStory | null>(null);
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
    (root.querySelector('button.secondary') as HTMLButtonElement).click();
    await settle(fixture);
    expect(host.open()).toBe(false);
    expect(root.querySelector('form')).toBeNull();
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
