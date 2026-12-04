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

  describe('with a GitHub picture', () => {
    async function withPhoto(photo: string | null) {
      const fixture = TestBed.createComponent(Avatar);
      fixture.componentRef.setInput('name', 'Ada');
      fixture.componentRef.setInput('photo', photo);
      await settle(fixture);
      return { fixture, root: fixture.nativeElement as HTMLElement };
    }

    it('shows the picture inside the round avatar, with an empty alt text', async () => {
      const { root } = await withPhoto('https://avatars.githubusercontent.com/u/1001?v=4');

      const image = root.querySelector('img.avatar-img');
      expect(image?.getAttribute('src')).toBe('https://avatars.githubusercontent.com/u/1001?v=4');
      expect(image?.getAttribute('alt')).toBe('');
      expect(image?.getAttribute('referrerpolicy')).toBe('no-referrer');
      expect(root.querySelector('.avatar')?.getAttribute('aria-hidden')).toBe('true');
    });

    it('never loads a picture from any other host', async () => {
      const { root } = await withPhoto('https://evil.example/u/1.png');

      expect(root.querySelector('img')).toBeNull();
      expect(root.querySelector('.avatar')?.textContent?.trim()).toBe('A');
    });

    it('falls back to the letter when the picture cannot load', async () => {
      const { fixture, root } = await withPhoto('https://avatars.githubusercontent.com/u/1001');

      root.querySelector('img')?.dispatchEvent(new Event('error'));
      await settle(fixture);

      expect(root.querySelector('img')).toBeNull();
      expect(root.querySelector('.avatar')?.textContent?.trim()).toBe('A');
    });
  });
});
