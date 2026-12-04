import { TestBed } from '@angular/core/testing';
import { settle, text } from '../../testing/test-helpers';
import { THEME_STORAGE_KEY } from './theme';
import { ThemeToggle } from './theme-toggle';

describe('ThemeToggle', () => {
  afterEach(() => {
    window.localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
    document.documentElement.removeAttribute('data-theme-preference');
  });

  async function show() {
    const fixture = TestBed.createComponent(ThemeToggle);
    const root = fixture.nativeElement as HTMLElement;
    await settle(fixture);
    const buttons = () => [...root.querySelectorAll<HTMLButtonElement>('button')];
    return { fixture, root, buttons };
  }

  it('is a labelled group of three buttons, with System pressed by default', async () => {
    const { fixture, root, buttons } = await show();

    expect(root.querySelector('[role="group"]')?.getAttribute('aria-label')).toBe('Colour theme');
    expect(text(fixture).trim()).toBe('');
    expect(
      buttons().map((b) => [b.getAttribute('aria-label'), b.getAttribute('aria-pressed')]),
    ).toEqual([
      ['System', 'true'],
      ['Light', 'false'],
      ['Dark', 'false'],
    ]);
    expect(buttons().every((b) => b.type === 'button')).toBe(true);
    // Icon-only: every button has a title and a decorative icon, and its name comes from aria-label.
    expect(buttons().every((b) => b.title === b.getAttribute('aria-label'))).toBe(true);
    expect(buttons().every((b) => b.querySelector('svg[aria-hidden="true"]') !== null)).toBe(true);
  });

  it('switches to dark, remembers it, and can return to system', async () => {
    const { fixture, buttons } = await show();

    buttons()[2].click();
    await settle(fixture);
    expect(buttons().map((b) => b.getAttribute('aria-pressed'))).toEqual([
      'false',
      'false',
      'true',
    ]);
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark');
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark');

    buttons()[0].click();
    await settle(fixture);
    expect(buttons()[0].getAttribute('aria-pressed')).toBe('true');
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });
});
