import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  computed,
  effect,
  input,
  model,
  viewChild,
} from '@angular/core';
import { DeckPicker } from '../deck-picker/deck-picker';
import { RoomSnapshot } from '../rooms/models';
import { RoomHistory } from '../room-history/room-history';
import { RoundTimer } from '../round-timer/round-timer';

/**
 * The room's settings, in a modal dialog. The facilitator gets the deck, the countdown (pause and length), and
 * the history with export and Close room; everyone else gets the read-only history. The content is created only
 * while the dialog is open, so nothing loads or ticks in the background. Escape and the Close button close it
 * and focus returns to the button that opened it (native `<dialog>` behaviour).
 */
@Component({
  selector: 'app-settings-dialog',
  imports: [DeckPicker, RoundTimer, RoomHistory],
  templateUrl: './settings-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsDialog {
  readonly snapshot = input.required<RoomSnapshot>();
  readonly open = model(false);

  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  protected readonly isFacilitator = computed(() => this.snapshot().you.role === 'Facilitator');

  constructor() {
    // A click on the backdrop (the dialog element itself, outside its content) closes it. This is a pointer
    // convenience only: Escape and the Close button are the keyboard routes.
    effect((onCleanup) => {
      const element = this.dialog().nativeElement;
      const onClick = (event: MouseEvent): void => {
        if (event.target === element) {
          this.close();
        }
      };
      element.addEventListener('click', onClick);
      onCleanup(() => element.removeEventListener('click', onClick));
    });

    effect(() => {
      const element = this.dialog().nativeElement;
      if (this.open()) {
        if (!element.open) {
          // jsdom (unit tests) has no showModal; the attribute is enough to render.
          if (typeof element.showModal === 'function') {
            element.showModal();
          } else {
            element.setAttribute('open', '');
          }
        }
      } else if (element.open) {
        if (typeof element.close === 'function') {
          element.close();
        } else {
          element.removeAttribute('open');
        }
      }
    });
  }

  protected closed(): void {
    this.open.set(false);
  }

  protected close(): void {
    this.open.set(false);
  }
}
