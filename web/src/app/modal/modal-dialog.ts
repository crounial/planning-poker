import { Directive, ElementRef, effect, inject, input, output } from '@angular/core';

/**
 * Turns a native `<dialog>` into a modal one that follows a boolean. While `appModal` is true the dialog is
 * shown with `showModal()` (so the page behind is inert, Escape closes it, and focus returns to the opener);
 * `dismissed` fires when the dialog closes by Escape or by a click on the backdrop, so the owner can reset its
 * flag. jsdom (unit tests) has no `showModal`; the `open` attribute is enough to render there.
 */
@Directive({
  selector: 'dialog[appModal]',
  host: { '(close)': 'dismissed.emit()' },
})
export class ModalDialog {
  readonly appModal = input(false);
  readonly dismissed = output<void>();

  private readonly element = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;

  constructor() {
    // A click on the backdrop (the dialog element itself, outside its content) closes it. This is a pointer
    // convenience only: Escape and the dialog's own buttons are the keyboard routes.
    effect((onCleanup) => {
      const onClick = (event: MouseEvent): void => {
        if (event.target === this.element) {
          this.dismissed.emit();
        }
      };
      this.element.addEventListener('click', onClick);
      onCleanup(() => this.element.removeEventListener('click', onClick));
    });

    effect(() => {
      if (this.appModal()) {
        if (!this.element.open) {
          if (typeof this.element.showModal === 'function') {
            this.element.showModal();
          } else {
            this.element.setAttribute('open', '');
          }
        }
      } else if (this.element.open) {
        if (typeof this.element.close === 'function') {
          this.element.close();
        } else {
          this.element.removeAttribute('open');
        }
      }
    });
  }
}
