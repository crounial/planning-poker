import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { githubStory, person, settle, snapshot, text } from '../../testing/test-helpers';
import { RevealedResult, RoomSnapshot } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { Board } from './board';

const near: RevealedResult = {
  storyId: 's-1',
  round: 1,
  votes: [
    { participantId: 'p-1', displayName: 'Ada', card: '5' },
    { participantId: 'p-2', displayName: 'Grace', card: '8' },
  ],
  stats: {
    count: 2,
    distribution: [
      { card: '5', count: 1 },
      { card: '8', count: 1 },
    ],
    numericCount: 2,
    average: 6.5,
    median: 6.5,
    consensus: 'Near',
    consensusCard: null,
    nearCards: ['5', '8'],
  },
  finalEstimate: null,
};

describe('Board', () => {
  let fixture: ComponentFixture<Board>;
  let root: HTMLElement;

  async function show(overrides: Partial<RoomSnapshot>): Promise<void> {
    const room: RoomSnapshot = {
      ...snapshot,
      participants: [person('p-1', 'Ada', true), person('p-2', 'Grace', true)],
      ...overrides,
    };
    TestBed.inject(RoomLive).start('ABC234', room);
    fixture = TestBed.createComponent(Board);
    fixture.componentRef.setInput('snapshot', room);
    root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        RoomLive,
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: () => ({
            on: () => undefined,
            onreconnecting: () => undefined,
            onreconnected: () => undefined,
            onclose: () => undefined,
            start: () => Promise.resolve(),
            stop: () => Promise.resolve(),
          }),
        },
      ],
    });
  });

  it('shows the deck as playing cards with the value in each corner, named for screen readers', async () => {
    await show({});

    const cards = [...root.querySelectorAll('.deck[role="group"] button.playing-card')];
    expect(
      cards.map((card) => card.querySelector('.visually-hidden')?.textContent?.trim()),
    ).toEqual(['S', 'M', 'L']);
    const first = cards[0];
    expect(first.querySelectorAll('.pc-corner')).toHaveLength(2);
    expect(first.querySelector('.pc-face')?.textContent?.trim()).toBe('S');
    // The picture is decorative: the button's name is its visually hidden text.
    expect(first.querySelectorAll('[aria-hidden="true"]').length).toBeGreaterThanOrEqual(3);
    expect(root.querySelector('#board-heading')?.textContent).toContain('Story 1');
  });

  it('shows the coffee card as a cup and calls it the coffee break', async () => {
    await show({ room: { ...snapshot.room, cards: ['5', '\u2615'] } });

    const cup = root.querySelectorAll('.playing-card')[1];
    expect(cup.querySelector('.visually-hidden')?.textContent?.trim()).toBe('Coffee break');
    expect(cup.querySelector('svg.pc-cup')).not.toBeNull();
    expect(cup.querySelector('.pc-corner')?.textContent).toBe('C');
  });

  it('marks the picked card and says what to do', async () => {
    await show({ you: { ...snapshot.you, vote: 'M' } });

    const pressed = [...root.querySelectorAll('.playing-card')].map((card) =>
      card.getAttribute('aria-pressed'),
    );
    expect(pressed).toEqual(['false', 'true', 'false']);
    expect(text(fixture)).toContain('You picked M');
  });

  it('shows the story description under the title', async () => {
    await show({ stories: [{ ...snapshot.stories[0], description: 'As a user I can sign in.' }] });

    expect(root.querySelector('.board-description')?.textContent).toContain('sign in');
  });

  it('replaces the cards with how many votes each card got once revealed', async () => {
    await show({ result: near, room: { ...snapshot.room, cards: ['3', '5', '8'] } });

    expect(root.querySelector('.deck[role="group"]')).toBeNull();
    const results = [...root.querySelectorAll('.deck-results li')];
    expect(results).toHaveLength(3);
    expect(results.map((li) => li.classList.contains('has-votes'))).toEqual([false, true, true]);
    expect(results[1].querySelector('.pc-count')?.textContent).toBe('1');
    expect(results[0].querySelector('.pc-count')).toBeNull();
    expect(results[0].textContent).toContain('3: 0 votes');
    expect(results[1].textContent).toContain('5: 1 vote');
    expect(root.querySelector('.round-tag')?.textContent).toContain('Revealed');
  });

  it('does not offer cards when the room is closed', async () => {
    await show({ room: { ...snapshot.room, status: 'Closed' } });

    expect(root.querySelector('.deck')).toBeNull();
    expect(text(fixture)).toContain('voting has ended');
  });

  it('shows no cards to an observer, only the result after a reveal', async () => {
    const observer = {
      you: {
        participantId: 'p-3',
        displayName: 'Linus',
        role: 'Observer' as const,
        vote: null,
        login: null,
        avatarUrl: null,
      },
    };
    await show(observer);
    expect(root.querySelector('.deck')).toBeNull();
    expect(text(fixture)).toContain('You are observing');

    await show({ ...observer, result: near, room: { ...snapshot.room, cards: ['5', '8'] } });
    expect(root.querySelector('.deck[role="group"]')).toBeNull();
    expect(root.querySelector('.deck-results')).not.toBeNull();
    expect(root.querySelector('button')).toBeNull();
  });

  it('says so when there is no current story, and what to do about it', async () => {
    await show({ stories: [], currentStoryId: null });
    expect(root.querySelector('.deck')).toBeNull();
    expect(text(fixture)).toContain('No story is being estimated. The facilitator will open one.');

    const facilitator = {
      you: {
        participantId: 'p-1',
        displayName: 'Ada',
        role: 'Facilitator' as const,
        vote: null,
        login: null,
        avatarUrl: null,
      },
    };
    fixture.destroy();
    await show({ ...facilitator, stories: [], currentStoryId: null });
    expect(text(fixture)).toContain('Add one with + New, or pick one in the list below.');

    fixture.destroy();
    await show({
      ...facilitator,
      stories: [],
      currentStoryId: null,
      room: { ...snapshot.room, status: 'Closed' },
    });
    expect(text(fixture)).toContain('This room is closed, so voting has ended.');
  });

  describe('keyboard', () => {
    const cardButtons = (): HTMLButtonElement[] => [
      ...root.querySelectorAll<HTMLButtonElement>('.deck button.playing-card'),
    ];
    const press = (key: string): void => {
      (document.activeElement as HTMLElement).dispatchEvent(
        new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }),
      );
    };

    it('moves focus between the cards with the arrow keys, wrapping at the ends', async () => {
      await show({});
      const [s, m, l] = cardButtons();
      s.focus();

      press('ArrowRight');
      expect(document.activeElement).toBe(m);
      press('ArrowDown');
      expect(document.activeElement).toBe(l);
      press('ArrowRight');
      expect(document.activeElement).toBe(s);
      press('ArrowLeft');
      expect(document.activeElement).toBe(l);
      press('ArrowUp');
      expect(document.activeElement).toBe(m);
      press('Home');
      expect(document.activeElement).toBe(s);
      press('End');
      expect(document.activeElement).toBe(l);
    });

    it('leaves other keys alone, and moving focus does not pick a card', async () => {
      await show({});
      const [s] = cardButtons();
      s.focus();
      const event = new KeyboardEvent('keydown', { key: 'a', bubbles: true, cancelable: true });

      s.dispatchEvent(event);
      press('ArrowRight');

      expect(event.defaultPrevented).toBe(false);
      expect(cardButtons().every((card) => card.getAttribute('aria-pressed') === 'false')).toBe(
        true,
      );
    });
  });
  describe('a story from GitHub', () => {
    const onBoard = (overrides = {}, you: Partial<RoomSnapshot['you']> = {}) => {
      const story = githubStory({ id: 's-1', status: 'Voting', sortOrder: 1, ...overrides });
      return {
        stories: [story],
        currentStoryId: 's-1',
        you: { ...snapshot.you, ...you },
      } satisfies Partial<RoomSnapshot>;
    };

    it('makes the title an external link, with the key and state beside it', async () => {
      await show(onBoard());

      const link = root.querySelector<HTMLAnchorElement>('#board-heading a')!;
      expect(link.getAttribute('href')).toBe('https://github.com/acme/app/issues/12');
      expect(link.getAttribute('target')).toBe('_blank');
      expect(link.getAttribute('rel')).toBe('noopener noreferrer');
      expect(link.textContent).toContain('Fix the login page');
      expect(link.querySelector('.visually-hidden')?.textContent).toBe(
        '(opens GitHub in a new tab)',
      );
      expect(link.querySelector('svg')?.getAttribute('aria-hidden')).toBe('true');
      const chips = Array.from(root.querySelectorAll('.board-source .chip')).map((c) =>
        c.textContent?.trim(),
      );
      expect(chips).toEqual(['acme/app#12', 'Open']);
    });

    it('says it is a pull request, and closed', async () => {
      await show(
        onBoard({
          externalUrl: 'https://github.com/acme/app/pull/5',
          issueKind: 'PullRequest',
          issueState: 'Closed',
        }),
      );

      const chips = Array.from(root.querySelectorAll('.board-source .chip')).map((c) =>
        c.textContent?.trim(),
      );
      expect(chips).toEqual(['acme/app#12', 'Pull request', 'Closed']);
    });

    it('warns when the issue is no longer visible or was deleted, and keeps the title', async () => {
      await show(onBoard({ fetchStatus: 'NotFound' }));
      expect(root.querySelector('.board-source .chip-warn')?.textContent).toContain(
        'Not visible on GitHub',
      );
      expect(root.querySelector('#board-heading')?.textContent).toContain('Fix the login page');
    });

    it('does not link anything that is not on github.com', async () => {
      await show(onBoard({ externalUrl: 'https://evil.example/x' }));

      expect(root.querySelector('#board-heading a')).toBeNull();
      expect(root.querySelector('#board-heading')?.textContent).toContain('Fix the login page');
    });

    it('does not link a story typed in by hand', async () => {
      await show({});
      expect(root.querySelector('#board-heading a')).toBeNull();
      expect(root.querySelector('.board-source')).toBeNull();
    });

    it('says how long ago the copy was checked', async () => {
      vi.useFakeTimers({ toFake: ['Date'] });
      try {
        vi.setSystemTime(new Date('2026-12-04T03:05:00+00:00'));
        await show(onBoard());
        expect(root.querySelector('.board-updated')?.textContent).toBe(
          'Updated from GitHub 5 min ago',
        );
      } finally {
        vi.useRealTimers();
      }
    });

    it('offers Refresh to the facilitator only, and applies the answer', async () => {
      await show(onBoard({}, { role: 'Voter' }));
      expect(root.querySelector('.board-refresh')).toBeNull();
      fixture.destroy();

      await show(onBoard({}, { role: 'Facilitator' }));
      const http = TestBed.inject(HttpTestingController);
      root.querySelector<HTMLButtonElement>('.board-refresh')!.click();
      await settle(fixture);
      expect(root.querySelector<HTMLButtonElement>('.board-refresh')?.disabled).toBe(true);

      const request = http.expectOne('/api/rooms/ABC234/stories/s-1/refresh');
      expect(request.request.method).toBe('POST');
      request.flush({
        stories: [githubStory({ id: 's-1', status: 'Voting', title: 'Renamed on GitHub' })],
        storyCounts: { active: 1, completed: 0, all: 1 },
        currentStoryId: 's-1',
        result: null,
      });
      await settle(fixture);
      fixture.componentRef.setInput('snapshot', TestBed.inject(RoomLive).snapshot());
      await settle(fixture);

      expect(root.querySelector('#board-heading')?.textContent).toContain('Renamed on GitHub');
      expect(root.querySelector('[role="status"]')?.textContent).toContain('Checked GitHub');
      // (the description under the title loads from its own endpoint; its own spec covers that)
      http.match((request) => request.url.endsWith('/body'));
      http.verify();
    });

    it('shows why a refresh failed', async () => {
      await show(onBoard({}, { role: 'Facilitator' }));
      const http = TestBed.inject(HttpTestingController);
      root.querySelector<HTMLButtonElement>('.board-refresh')!.click();
      await settle(fixture);
      http.expectOne('/api/rooms/ABC234/stories/s-1/refresh').flush(
        {
          type: 'urn:planning-poker:github-gone',
          title: 'Deleted on GitHub',
          detail: 'That issue was deleted on GitHub.',
        },
        { status: 410, statusText: 'Gone' },
      );
      await settle(fixture);

      expect(root.querySelector('[role="alert"]')?.textContent).toContain('deleted on GitHub');
      expect(root.querySelector<HTMLButtonElement>('.board-refresh')?.disabled).toBe(false);
    });
  });
});
