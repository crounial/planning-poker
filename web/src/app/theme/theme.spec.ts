import { TestBed } from '@angular/core/testing';
import { THEME_STORAGE_KEY, ThemeService } from './theme';

class FakeQuery {
  readonly listeners = new Set<(event: MediaQueryListEvent) => void>();

  constructor(public matches: boolean) {}

  addEventListener(_type: string, listener: (event: MediaQueryListEvent) => void): void {
    this.listeners.add(listener);
  }

  removeEventListener(_type: string, listener: (event: MediaQueryListEvent) => void): void {
    this.listeners.delete(listener);
  }

  /** The operating system switches between light and dark. */
  emit(matches: boolean): void {
    this.matches = matches;
    for (const listener of [...this.listeners]) {
      listener({ matches } as MediaQueryListEvent);
    }
  }
}

describe('ThemeService', () => {
  let query: FakeQuery;
  const root = document.documentElement;

  function start(systemDark: boolean): ThemeService {
    query = new FakeQuery(systemDark);
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      writable: true,
      value: vi.fn().mockReturnValue(query),
    });
    return TestBed.inject(ThemeService);
  }

  afterEach(() => {
    delete (window as { matchMedia?: unknown }).matchMedia;
    window.localStorage.clear();
    root.removeAttribute('data-theme');
    root.removeAttribute('data-theme-preference');
    vi.restoreAllMocks();
  });

  it('follows a light system by default and stores nothing', () => {
    const theme = start(false);

    expect(theme.preference()).toBe('system');
    expect(theme.resolved()).toBe('light');
    expect(root.getAttribute('data-theme')).toBe('light');
    expect(root.getAttribute('data-theme-preference')).toBe('system');
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
  });

  it('follows a dark system by default', () => {
    const theme = start(true);

    expect(theme.resolved()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
  });

  it('reacts live when the system changes while on System', () => {
    const theme = start(false);

    query.emit(true);
    expect(theme.resolved()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');

    query.emit(false);
    expect(theme.resolved()).toBe('light');
    expect(root.getAttribute('data-theme')).toBe('light');
  });

  it('lets a person pick dark or light and ignores the system after that', () => {
    const theme = start(false);

    theme.set('dark');
    expect(theme.preference()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
    query.emit(true);
    query.emit(false);
    expect(theme.resolved()).toBe('dark');

    theme.set('light');
    query.emit(true);
    expect(theme.resolved()).toBe('light');
    expect(root.getAttribute('data-theme')).toBe('light');
  });

  it('can go back to following the system, and then reacts again', () => {
    const theme = start(true);
    theme.set('light');
    expect(theme.resolved()).toBe('light');

    theme.set('system');
    expect(theme.resolved()).toBe('dark');
    expect(root.getAttribute('data-theme-preference')).toBe('system');
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBeNull();
    query.emit(false);
    expect(theme.resolved()).toBe('light');
  });

  it('remembers the preference, and only the preference', () => {
    const theme = start(false);

    theme.set('dark');

    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark');
    expect(window.localStorage.length).toBe(1);
  });

  it('starts from the remembered preference, even when the system disagrees', () => {
    window.localStorage.setItem(THEME_STORAGE_KEY, 'dark');

    const theme = start(false);

    expect(theme.preference()).toBe('dark');
    expect(theme.resolved()).toBe('dark');
  });

  it('ignores a stored value it does not know', () => {
    window.localStorage.setItem(THEME_STORAGE_KEY, 'purple');

    const theme = start(false);

    expect(theme.preference()).toBe('system');
  });

  it('picks up a change made in another tab', () => {
    const theme = start(false);

    window.localStorage.setItem(THEME_STORAGE_KEY, 'dark');
    window.dispatchEvent(new StorageEvent('storage', { key: THEME_STORAGE_KEY }));

    expect(theme.preference()).toBe('dark');
    expect(root.getAttribute('data-theme')).toBe('dark');
  });

  it('still works for this visit when storage is blocked', () => {
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    const theme = start(false);

    theme.set('dark');

    expect(theme.resolved()).toBe('dark');
  });

  it('works without matchMedia', () => {
    const theme = TestBed.inject(ThemeService);

    expect(theme.resolved()).toBe('light');
    theme.set('dark');
    expect(theme.resolved()).toBe('dark');
  });

  it('stops listening to the system when the app is destroyed', () => {
    start(false);
    expect(query.listeners.size).toBe(1);

    TestBed.resetTestingModule();

    expect(query.listeners.size).toBe(0);
  });
});
