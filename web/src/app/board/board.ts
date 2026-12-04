import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { CardFace } from '../card-face/card-face';
import { IssueBody } from '../issue-body/issue-body';
import { ApiError } from '../rooms/api-error';
import { agoText, safeGitHubUrl } from '../rooms/github-link';
import { RevealedResult, RoomSnapshot, StoryInfo } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { cardName, currentResult, currentStory } from '../rooms/room-view';

interface ResultCard {
  card: string;
  count: number;
}

/**
 * The estimation table for the room's current story: its title, the deck as playing cards to pick from, and,
 * once the round is revealed, how many votes each card got. Voting status, the Flip button, and the statistics
 * are in the sidebar (`RoomControls`, `Players`). It writes votes through `RoomsApi`; `RoomLive` shows the outcome.
 */
@Component({
  selector: 'app-board',
  imports: [CardFace, IssueBody],
  templateUrl: './board.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Board {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);

  protected readonly story = computed<StoryInfo | null>(() => currentStory(this.snapshot()));

  /** Where the shown story lives on GitHub, only when it really is a github.com address. */
  protected readonly githubUrl = computed(() => {
    const story = this.story();
    return story?.source === 'GitHubIssue' ? safeGitHubUrl(story.externalUrl) : null;
  });

  /** Ticks every 30 seconds so "Updated from GitHub 3 min ago" stays true. */
  private readonly now = signal(Date.now());
  protected readonly updated = computed(() => agoText(this.story()?.fetchedAt ?? null, this.now()));
  protected readonly refreshing = signal(false);
  protected readonly refreshNote = signal('');

  /** The revealed round for the shown story, or null while its cards are still face down. */
  protected readonly result = computed<RevealedResult | null>(() => currentResult(this.snapshot()));

  protected readonly open = computed(() => this.snapshot().room.status === 'Open');

  protected readonly canVote = computed(
    () =>
      this.open() &&
      this.story() !== null &&
      this.result() === null &&
      this.snapshot().you.role !== 'Observer',
  );

  /** Every card in the deck with the votes it got, for the revealed round. */
  protected readonly resultCards = computed<ResultCard[]>(() => {
    const result = this.result();
    if (result === null) {
      return [];
    }
    const counts = new Map(result.stats.distribution.map((entry) => [entry.card, entry.count]));
    return this.snapshot().room.cards.map((card) => ({ card, count: counts.get(card) ?? 0 }));
  });

  protected readonly name = cardName;

  constructor() {
    effect((onCleanup) => {
      const timer = setInterval(() => this.now.set(Date.now()), 30_000);
      onCleanup(() => clearInterval(timer));
    });
  }

  protected readonly facilitator = computed(() => this.snapshot().you.role === 'Facilitator');

  /**
   * Arrow keys, Home and End move between the cards (every card also stays a tab stop). Moving focus, not picking:
   * Enter or Space picks the card that has it.
   */
  protected deckKey(event: KeyboardEvent): void {
    const target = event.target as HTMLElement | null;
    const group = event.currentTarget as HTMLElement;
    if (!target?.classList.contains('playing-card')) {
      return;
    }
    const cards = Array.from(group.querySelectorAll<HTMLElement>('button.playing-card'));
    const at = cards.indexOf(target);
    let next: number;
    switch (event.key) {
      case 'ArrowRight':
      case 'ArrowDown':
        next = (at + 1) % cards.length;
        break;
      case 'ArrowLeft':
      case 'ArrowUp':
        next = (at - 1 + cards.length) % cards.length;
        break;
      case 'Home':
        next = 0;
        break;
      case 'End':
        next = cards.length - 1;
        break;
      default:
        return;
    }
    event.preventDefault();
    cards[next]?.focus();
  }

  /** Asks GitHub whether the issue changed. The room is told through the hub when it did. */
  protected refresh(): void {
    const story = this.story();
    if (!story || this.refreshing() || !this.facilitator() || !this.open()) {
      return;
    }
    this.refreshing.set(true);
    this.refreshNote.set('');
    this.problem.set([]);
    this.api.refreshStory(this.snapshot().room.code, story.id).subscribe({
      next: (change) => {
        this.live.applyStoriesChanged(change);
        this.now.set(Date.now());
        this.refreshing.set(false);
        this.refreshNote.set('Checked GitHub just now.');
      },
      error: (error: ApiError) => {
        this.refreshing.set(false);
        this.problem.set(error.lines);
      },
    });
  }

  protected vote(card: string): void {
    if (this.busy() || !this.canVote()) {
      return;
    }
    this.busy.set(true);
    this.problem.set([]);
    this.api.castVote(this.snapshot().room.code, card).subscribe({
      next: () => {
        this.busy.set(false);
        this.live.recordMyVote(card);
      },
      error: (error: ApiError) => {
        this.busy.set(false);
        this.problem.set(error.lines);
      },
    });
  }
}
