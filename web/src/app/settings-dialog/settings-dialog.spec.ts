import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { fakeHubFactory, settle, snapshot } from '../../testing/test-helpers';
import { RoomSnapshot } from '../rooms/models';
import { HUB_CONNECTION_FACTORY } from '../rooms/room-hub';
import { RoomLive } from '../rooms/room-live';
import { RoomsApi } from '../rooms/rooms-api';
import { SettingsDialog } from './settings-dialog';

@Component({
  imports: [SettingsDialog],
  template: `<app-settings-dialog [snapshot]="room()" [(open)]="open" />`,
  providers: [RoomLive],
})
class Host {
  readonly room = signal<RoomSnapshot>(snapshot);
  readonly open = signal(false);
}

describe('SettingsDialog', () => {
  function show(role: 'Facilitator' | 'Voter' = 'Facilitator') {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: HUB_CONNECTION_FACTORY, useValue: fakeHubFactory().factory },
      ],
    });
    vi.spyOn(TestBed.inject(RoomsApi), 'getHistory').mockReturnValue(
      of({
        room: {
          code: 'ABC234',
          name: 'Sprint 42',
          deckKind: 'Custom',
          customDeck: ['S', 'M', 'L'],
          cards: ['S', 'M', 'L'],
          status: 'Open',
          createdAt: snapshot.room.createdAt,
          closedAt: null,
        },
        stories: [],
        facilitatorChanges: [],
      }),
    );
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.room.set({ ...snapshot, you: { ...snapshot.you, role } });
    const root = fixture.nativeElement as HTMLElement;
    const dialog = () => root.querySelector('dialog') as HTMLDialogElement;
    return { fixture, root, dialog, host: fixture.componentInstance };
  }

  it('creates nothing inside until it is opened, then shows the facilitator settings', async () => {
    const { fixture, root, dialog, host } = show();
    await settle(fixture);
    expect(root.querySelector('app-deck-picker')).toBeNull();
    expect(dialog().hasAttribute('open')).toBe(false);

    host.open.set(true);
    await settle(fixture);

    expect(dialog().hasAttribute('open')).toBe(true);
    expect(root.querySelector('#settings-heading')?.textContent).toBe('Settings');
    expect(dialog().getAttribute('aria-labelledby')).toBe('settings-heading');
    expect(root.querySelector('app-deck-picker')).not.toBeNull();
    expect(root.querySelector('app-round-timer')).not.toBeNull();
    expect(root.querySelector('app-room-history')).not.toBeNull();
  });

  it('shows only the history to a voter', async () => {
    const { fixture, root, host } = show('Voter');
    host.open.set(true);
    await settle(fixture);

    expect(root.querySelector('#settings-heading')?.textContent).toBe('Room history');
    expect(root.querySelector('app-deck-picker')).toBeNull();
    expect(root.querySelector('app-round-timer')).toBeNull();
    expect(root.querySelector('app-room-history')).not.toBeNull();
  });

  it('closes from the Done button and removes its content', async () => {
    const { fixture, root, dialog, host } = show();
    host.open.set(true);
    await settle(fixture);

    (root.querySelector('.settings-head button') as HTMLButtonElement).click();
    await settle(fixture);

    expect(host.open()).toBe(false);
    expect(dialog().hasAttribute('open')).toBe(false);
    expect(root.querySelector('app-deck-picker')).toBeNull();
  });

  it('closes when the native close event fires (Escape) and on a backdrop click', async () => {
    const { fixture, dialog, host } = show();
    host.open.set(true);
    await settle(fixture);
    dialog().dispatchEvent(new Event('close'));
    await settle(fixture);
    expect(host.open()).toBe(false);

    host.open.set(true);
    await settle(fixture);
    dialog().click();
    await settle(fixture);
    expect(host.open()).toBe(false);
  });

  it('keeps open when the click is inside the dialog content', async () => {
    const { fixture, root, host } = show();
    host.open.set(true);
    await settle(fixture);

    (root.querySelector('#settings-heading') as HTMLElement).click();
    await settle(fixture);

    expect(host.open()).toBe(true);
  });
});
