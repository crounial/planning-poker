import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { settle } from '../../testing/test-helpers';
import { ModalDialog } from './modal-dialog';

@Component({
  imports: [ModalDialog],
  template: `<dialog [appModal]="open()" (dismissed)="dismissals = dismissals + 1; open.set(false)">
    <p>Body</p>
  </dialog>`,
})
class Host {
  readonly open = signal(false);
  dismissals = 0;
}

describe('ModalDialog', () => {
  it('shows and hides the dialog as the flag changes', async () => {
    const fixture = TestBed.createComponent(Host);
    const dialog = (fixture.nativeElement as HTMLElement).querySelector('dialog')!;
    await settle(fixture);
    expect(dialog.hasAttribute('open')).toBe(false);

    fixture.componentInstance.open.set(true);
    await settle(fixture);
    expect(dialog.hasAttribute('open')).toBe(true);

    fixture.componentInstance.open.set(false);
    await settle(fixture);
    expect(dialog.hasAttribute('open')).toBe(false);
  });

  it('reports a click on the backdrop but not a click on its content', async () => {
    const fixture = TestBed.createComponent(Host);
    const root = fixture.nativeElement as HTMLElement;
    fixture.componentInstance.open.set(true);
    await settle(fixture);

    root.querySelector('p')!.click();
    expect(fixture.componentInstance.dismissals).toBe(0);

    root.querySelector('dialog')!.click();
    expect(fixture.componentInstance.dismissals).toBe(1);
  });

  it('reports the native close event (Escape)', async () => {
    const fixture = TestBed.createComponent(Host);
    const root = fixture.nativeElement as HTMLElement;
    fixture.componentInstance.open.set(true);
    await settle(fixture);

    root.querySelector('dialog')!.dispatchEvent(new Event('close'));
    expect(fixture.componentInstance.dismissals).toBe(1);
  });
});
