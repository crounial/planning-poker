import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';

/** What the person chose. `system` follows the operating system or browser setting, live. */
export type ThemePreference = 'system' | 'light' | 'dark';
export type ResolvedTheme = 'light' | 'dark';

/** The only thing kept in localStorage: the preference. Never a token. `theme-init.js` reads the same key. */
export const THEME_STORAGE_KEY = 'pp-theme';

const DARK_QUERY = '(prefers-color-scheme: dark)';

function isPreference(value: unknown): value is ThemePreference {
  return value === 'system' || value === 'light' || value === 'dark';
}

/**
 * The colour theme: follows the system setting by default and reacts when it changes, unless the person picked
 * light or dark. The result is written to `<html data-theme>` (the stylesheet keys off it). `theme-init.js` sets
 * the same attribute before Angular starts, so there is no flash of the wrong theme.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly view = this.document.defaultView;
  private readonly query = this.view?.matchMedia?.(DARK_QUERY) ?? null;

  private readonly chosen = signal<ThemePreference>(this.read());
  private readonly systemDark = signal(this.query?.matches ?? false);

  readonly preference = this.chosen.asReadonly();
  readonly resolved = computed<ResolvedTheme>(() =>
    this.chosen() === 'dark' || (this.chosen() === 'system' && this.systemDark())
      ? 'dark'
      : 'light',
  );

  constructor() {
    const onSystemChange = (event: MediaQueryListEvent): void => {
      this.systemDark.set(event.matches);
      this.apply();
    };
    // Another tab changed the preference.
    const onStorage = (event: StorageEvent): void => {
      if (event.key === THEME_STORAGE_KEY || event.key === null) {
        this.chosen.set(this.read());
        this.apply();
      }
    };
    this.query?.addEventListener('change', onSystemChange);
    this.view?.addEventListener('storage', onStorage);
    inject(DestroyRef).onDestroy(() => {
      this.query?.removeEventListener('change', onSystemChange);
      this.view?.removeEventListener('storage', onStorage);
    });

    this.apply();
  }

  /** Remembers the choice. `system` removes the stored value, so the default needs no storage at all. */
  set(preference: ThemePreference): void {
    this.chosen.set(preference);
    try {
      if (preference === 'system') {
        this.view?.localStorage.removeItem(THEME_STORAGE_KEY);
      } else {
        this.view?.localStorage.setItem(THEME_STORAGE_KEY, preference);
      }
    } catch {
      // Storage may be blocked (private mode, policy). The choice still applies for this visit.
    }
    this.apply();
  }

  private read(): ThemePreference {
    try {
      const stored = this.view?.localStorage.getItem(THEME_STORAGE_KEY);
      return isPreference(stored) ? stored : 'system';
    } catch {
      return 'system';
    }
  }

  private apply(): void {
    const root = this.document.documentElement;
    root.setAttribute('data-theme', this.resolved());
    root.setAttribute('data-theme-preference', this.chosen());
  }
}
