import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { App } from './app';
import { routes } from './app.routes';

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
});
