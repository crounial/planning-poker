import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { DeckPicker } from '../deck-picker/deck-picker';
import { ModalDialog } from '../modal/modal-dialog';
import { RoomSnapshot } from '../rooms/models';
import { RoomHistory } from '../room-history/room-history';
import { RoundTimer } from '../round-timer/round-timer';

/**
 * The room's settings, in a modal dialog. The facilitator gets the deck, the countdown (pause and length), and
 * the history with export and Close room; everyone else gets the read-only history. The content is created only
 * while the dialog is open, so nothing loads or ticks in the background. Escape and the Done button close it
 * and focus returns to the button that opened it (native `<dialog>` behaviour).
 */
@Component({
  selector: 'app-settings-dialog',
  imports: [DeckPicker, RoundTimer, RoomHistory, ModalDialog],
  templateUrl: './settings-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsDialog {
  readonly snapshot = input.required<RoomSnapshot>();
  readonly open = model(false);

  protected readonly isFacilitator = computed(() => this.snapshot().you.role === 'Facilitator');

  protected close(): void {
    this.open.set(false);
  }
}
