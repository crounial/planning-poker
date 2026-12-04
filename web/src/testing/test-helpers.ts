import { ComponentFixture } from '@angular/core/testing';
import { ParticipantSession, RoomSnapshot } from '../app/rooms/models';

/** Types into a text/password input the way a user would, so Angular forms see it. */
export function typeInto(root: HTMLElement, selector: string, value: string): void {
  const input = root.querySelector<HTMLInputElement>(selector);
  if (!input) {
    throw new Error(`No input matches ${selector}`);
  }
  input.value = value;
  input.dispatchEvent(new Event('input', { bubbles: true }));
}

export function choose(root: HTMLElement, selector: string, value: string): void {
  const select = root.querySelector<HTMLSelectElement>(selector);
  if (!select) {
    throw new Error(`No select matches ${selector}`);
  }
  select.value = value;
  select.dispatchEvent(new Event('change', { bubbles: true }));
}

export function click(root: HTMLElement, selector: string): void {
  const element = root.querySelector<HTMLElement>(selector);
  if (!element) {
    throw new Error(`No element matches ${selector}`);
  }
  element.click();
}

export function submit(root: HTMLElement): void {
  const form = root.querySelector('form');
  if (!form) {
    throw new Error('No form found');
  }
  form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
}

export function text(fixture: ComponentFixture<unknown>): string {
  return (fixture.nativeElement as HTMLElement).textContent ?? '';
}

export const session: ParticipantSession = {
  code: 'ABC234',
  participantId: 'p-1',
  displayName: 'Ada',
  role: 'Facilitator',
  token: 'token-value-123',
};

export const snapshot: RoomSnapshot = {
  room: {
    code: 'ABC234',
    name: 'Sprint 42',
    deckKind: 'Custom',
    customDeck: ['S', 'M', 'L'],
    timerSecondsDefault: 0,
    status: 'Open',
    hasPassphrase: true,
    createdAt: '2026-12-04T03:00:00+00:00',
    closedAt: null,
  },
  you: { participantId: 'p-2', displayName: 'Grace', role: 'Voter' },
  participants: [
    {
      id: 'p-1',
      displayName: 'Ada',
      role: 'Facilitator',
      isConnected: false,
      joinedAt: '2026-12-04T03:00:00+00:00',
    },
    {
      id: 'p-2',
      displayName: 'Grace',
      role: 'Voter',
      isConnected: false,
      joinedAt: '2026-12-04T03:01:00+00:00',
    },
  ],
  stories: [],
};

/** Lets pending promise continuations and macrotasks run (a request's response, a resource reload). */
export function tick(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, 0));
}

/** Waits until the component has finished everything it started. Do not use while a resource is loading. */
export async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  await fixture.whenStable();
  await tick();
  await fixture.whenStable();
}
