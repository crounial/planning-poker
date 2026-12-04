import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { BREAK_CARD } from '../rooms/room-view';

/**
 * The picture on a playing card: the label in the top-left corner, the big value in an inner panel, and the
 * value upside down in the bottom-right corner. The coffee-break card shows a cup. Purely visual: the element
 * that contains it carries the accessible name.
 */
@Component({
  selector: 'app-card-face',
  templateUrl: './card-face.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CardFace {
  readonly card = input.required<string>();

  protected readonly isBreak = computed(() => this.card() === BREAK_CARD);
  /** The corner shows "C" for the coffee card, as on a real deck, and the value otherwise. */
  protected readonly corner = computed(() => (this.isBreak() ? 'C' : this.card()));
}
