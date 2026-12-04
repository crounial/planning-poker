import { TestBed } from '@angular/core/testing';
import { settle } from '../../testing/test-helpers';
import { Avatar } from './avatar';

describe('Avatar', () => {
  async function show(name: string, dot: 'voted' | 'pending' | 'online' | 'offline' | null = null) {
    const fixture = TestBed.createComponent(Avatar);
    fixture.componentRef.setInput('name', name);
    fixture.componentRef.setInput('dot', dot);
    await settle(fixture);
    return fixture.nativeElement as HTMLElement;
  }

  it('is a decorative round letter, hidden from screen readers', async () => {
    const root = await show('blake');

    const avatar = root.querySelector('.avatar');
    expect(avatar?.textContent?.trim()).toBe('B');
    expect(avatar?.getAttribute('aria-hidden')).toBe('true');
    expect(avatar?.className).toMatch(/avatar-tone-[0-7]/);
    expect(root.querySelector('.avatar-dot')).toBeNull();
  });

  it('draws a status dot when given one', async () => {
    const root = await show('Ada', 'pending');

    expect(root.querySelector('.avatar-dot-pending')).not.toBeNull();
  });
});
