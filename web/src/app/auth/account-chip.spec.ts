import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ada, click, settle } from '../../testing/test-helpers';
import { AccountChip } from './account-chip';
import { Account, AuthService } from './auth.service';

@Component({
  imports: [AccountChip],
  template: '<app-account-chip [account]="account" />',
})
class Host {
  account: Account = ada;
}

describe('AccountChip', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Host],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  async function render(account: Account = ada) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.account = account;
    await settle(fixture);
    return { fixture, root: fixture.nativeElement as HTMLElement };
  }

  it('shows the GitHub avatar, the name and a Sign out button', async () => {
    const { root } = await render();

    const photo = root.querySelector<HTMLImageElement>('img.avatar-photo');
    expect(photo?.getAttribute('src')).toBe(ada.avatarUrl);
    expect(photo?.getAttribute('alt')).toBe('');
    expect(photo?.getAttribute('referrerpolicy')).toBe('no-referrer');
    expect(root.querySelector('.who-name')?.textContent).toBe('Ada Lovelace');
    expect(root.querySelector('.who')?.getAttribute('title')).toBe('Signed in with GitHub as ada');
    expect(root.querySelector('button')?.textContent).toContain('Sign out');
  });

  it('falls back to a letter avatar when the picture cannot load', async () => {
    const { fixture, root } = await render();

    root.querySelector('img')?.dispatchEvent(new Event('error'));
    await settle(fixture);

    expect(root.querySelector('img')).toBeNull();
    expect(root.querySelector('app-avatar')?.textContent).toContain('A');
  });

  it('never uses an image from any host other than GitHub avatars', async () => {
    const { root } = await render({ ...ada, avatarUrl: 'https://evil.example/pixel.png' });

    expect(root.querySelector('img')).toBeNull();
    expect(root.querySelector('app-avatar')).not.toBeNull();
  });

  it('signs out through the API', async () => {
    const http = TestBed.inject(HttpTestingController);
    const { fixture, root } = await render();

    click(root, 'button');
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await settle(fixture);

    expect(TestBed.inject(AuthService).account()).toBeNull();
    http.verify();
  });

  it('says so when signing out fails', async () => {
    const http = TestBed.inject(HttpTestingController);
    const { fixture, root } = await render();

    click(root, 'button');
    http.expectOne('/api/auth/logout').flush(null, { status: 400, statusText: 'Bad Request' });
    await settle(fixture);

    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not sign out');
    expect(root.querySelector('button')?.disabled).toBe(false);
  });
});
