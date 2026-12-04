import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { settle, typeInto } from '../../testing/test-helpers';
import { StoryDraftRequest, StoryInfo } from '../rooms/models';
import { StoryDialog, titleProblem, trimmedOrNull } from './story-dialog';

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
};

@Component({
  imports: [StoryDialog],
  template: `<app-story-dialog
    [(open)]="open"
    [story]="story()"
    [busy]="busy()"
    [problems]="problems()"
    (saved)="drafts.push($event)"
  />`,
})
class Host {
  readonly open = signal(false);
  readonly story = signal<StoryInfo | null>(null);
  readonly busy = signal(false);
  readonly problems = signal<string[]>([]);
  readonly drafts: StoryDraftRequest[] = [];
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

  it('starts empty for a new story, with the title field first', async () => {
    const { root } = await show();
    expect(root.querySelector('h2')?.textContent).toBe('New story');
    expect((root.querySelector('#story-title') as HTMLInputElement).value).toBe('');
    expect(root.querySelector('form')?.firstElementChild?.tagName).toBe('H2');
    expect(root.querySelector('input')?.id).toBe('story-title');
    expect(root.querySelector('button[type="submit"]')?.textContent?.trim()).toBe('Add story');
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
    typeInto(root, '#story-title', '  Export  ');
    await settle(fixture);
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await settle(fixture);
    expect(host.drafts).toEqual([{ title: 'Export', description: null }]);
  });

  it('refuses an empty or over-long title without sending', async () => {
    const { fixture, root, host } = await show();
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
