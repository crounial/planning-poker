import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ApiError } from '../rooms/api-error';
import { customDeckProblem, formatCustomDeck, parseCustomDeck } from '../rooms/custom-deck';
import { ChangeDeckRequest, DeckKind, RoomSnapshot } from '../rooms/models';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';

/**
 * Lets the facilitator change the room's card deck. Hidden from other roles. The existing mid-round
 * policy is shown here and the controls are disabled once anyone has voted, or while a result is showing.
 */
@Component({
  selector: 'app-deck-picker',
  imports: [ReactiveFormsModule],
  templateUrl: './deck-picker.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DeckPicker {
  private readonly api = inject(RoomsApi);
  private readonly live = inject(RoomLive);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly snapshot = input.required<RoomSnapshot>();

  protected readonly form = this.fb.group({
    deckKind: this.fb.control<DeckKind>('Fibonacci'),
    customDeck: [''],
  });

  protected readonly deckKind = toSignal(this.form.controls.deckKind.valueChanges, {
    initialValue: this.form.controls.deckKind.value,
  });
  protected readonly formValue = toSignal(this.form.valueChanges, {
    initialValue: this.form.getRawValue(),
  });

  protected readonly busy = signal(false);
  protected readonly problem = signal<string[]>([]);
  protected readonly customDeckAttempted = signal(false);
  protected readonly customDeckMessage = signal<string | null>(null);

  /** Why a change is refused right now, or null when the facilitator may save a new deck. */
  protected readonly blockedReason = computed<string | null>(() => {
    const snapshot = this.snapshot();
    if (snapshot.room.status === 'Closed') {
      return 'This room is closed, so the deck cannot change.';
    }
    if (snapshot.result !== null) {
      return 'The deck cannot change while a result is showing. Start a re-vote first.';
    }
    if (snapshot.participants.some((person) => person.hasVoted)) {
      return 'The deck cannot change once anyone has voted. Start a re-vote after the reveal, or change it before the first vote.';
    }
    return null;
  });

  protected readonly canChange = computed(() => this.blockedReason() === null);

  protected readonly unchanged = computed(() => {
    const room = this.snapshot().room;
    const value = this.formValue();
    const kind = value.deckKind ?? room.deckKind;
    if (kind !== room.deckKind) {
      return false;
    }
    if (kind !== 'Custom') {
      return true;
    }
    return (
      formatCustomDeck(parseCustomDeck(value.customDeck ?? '')) ===
      formatCustomDeck(room.customDeck)
    );
  });

  constructor() {
    // Keep the form in step with the room (a save, a live push, or opening the page), without
    // wiping what the facilitator is typing in between.
    effect(() => {
      const room = this.snapshot().room;
      const custom = formatCustomDeck(room.customDeck);
      untracked(() => this.applyFromRoom(room.deckKind, custom));
    });

    effect(() => {
      const locked = !this.canChange() || this.busy();
      untracked(() => {
        const opts = { emitEvent: false };
        if (locked) {
          this.form.controls.deckKind.disable(opts);
          this.form.controls.customDeck.disable(opts);
        } else {
          this.form.controls.deckKind.enable(opts);
          this.form.controls.customDeck.enable(opts);
        }
      });
    });
  }

  protected save(): void {
    if (this.busy() || !this.canChange()) {
      return;
    }

    const kind = this.form.controls.deckKind.value;
    const custom = kind === 'Custom';
    const cards = custom ? parseCustomDeck(this.form.controls.customDeck.value) : [];
    const deckProblem = custom ? customDeckProblem(cards) : null;
    this.customDeckAttempted.set(true);
    this.customDeckMessage.set(deckProblem);
    this.problem.set([]);
    if (deckProblem !== null) {
      return;
    }

    const request: ChangeDeckRequest = custom
      ? { deckKind: kind, customDeck: cards }
      : { deckKind: kind };

    this.busy.set(true);
    this.api.changeDeck(this.snapshot().room.code, request).subscribe({
      next: (change) => {
        this.busy.set(false);
        this.live.applyDeckChanged(change);
      },
      error: (error: ApiError) => {
        this.busy.set(false);
        this.problem.set(error.lines);
      },
    });
  }

  private appliedKind: DeckKind | null = null;
  private appliedCustom: string | null = null;

  private applyFromRoom(kind: DeckKind, custom: string): void {
    if (this.appliedKind === kind && this.appliedCustom === custom) {
      return;
    }
    this.appliedKind = kind;
    this.appliedCustom = custom;
    this.form.setValue({ deckKind: kind, customDeck: custom });
    this.customDeckAttempted.set(false);
    this.customDeckMessage.set(null);
    this.problem.set([]);
  }
}
