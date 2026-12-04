import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { App } from './app';
import { HeaderIdentity } from './identity';
import { routes } from './app.routes';

@Component({ template: '<p>Page</p>' })
class Blank {}

describe('App', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
  });

  it('has a brand link home and a skip link to the content', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;

    expect(root.querySelector('a.brand')?.textContent).toContain('Planning Poker');
    expect(root.querySelector('a.skip-link')?.getAttribute('href')).toBe('#main');
    expect(root.querySelector('main#main')).not.toBeNull();
  });

  it('shows your name and avatar in the header only while you are in a room', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.who')).toBeNull();

    TestBed.inject(HeaderIdentity).you.set({ displayName: 'Blake', role: 'Facilitator' });
    await fixture.whenStable();
    expect(root.querySelector('.who-name')?.textContent).toBe('Blake');
    expect(root.querySelector('.who .avatar')?.textContent).toContain('B');
    expect(root.querySelector('.who')?.getAttribute('title')).toBe('Facilitator');
    expect(root.querySelector('.header-end app-theme-toggle')).not.toBeNull();

    TestBed.inject(HeaderIdentity).you.set(null);
    await fixture.whenStable();
    expect(root.querySelector('.who')).toBeNull();
  });

  it('shows the landing page at the root', async () => {
    const harness = await RouterTestingHarness.create();
    const landing = await harness.navigateByUrl('/');

    expect(landing).toBeTruthy();
    expect((harness.routeNativeElement as HTMLElement).textContent).toContain('Start a room');
  });

  it('sends unknown paths back to the landing page', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/nothing/here');

    expect(TestBed.inject(Router).url).toBe('/');
  });

  it('moves focus to the main content after navigating, but not on the first load', async () => {
    const fixture = TestBed.createComponent(App);
    document.body.append(fixture.nativeElement as HTMLElement);
    const router = TestBed.inject(Router);
    router.resetConfig([
      { path: '', component: Blank },
      { path: 'other', component: Blank },
    ]);
    await router.navigateByUrl('/');
    await fixture.whenStable();
    expect(document.activeElement?.id).not.toBe('main');

    await router.navigateByUrl('/other');
    await fixture.whenStable();
    expect(document.activeElement?.id).toBe('main');
    (fixture.nativeElement as HTMLElement).remove();
  });
});
