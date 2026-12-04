import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { session, submit, text, typeInto, settle } from '../../testing/test-helpers';
import { Landing } from './landing';

describe('Landing', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Landing],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
  });

  it('offers both creating and joining a room', async () => {
    const fixture = TestBed.createComponent(Landing);
    await settle(fixture);
    const root = fixture.nativeElement as HTMLElement;

    expect(root.querySelector('h1')?.textContent).toContain('Estimate together');
    expect(text(fixture)).toContain('Start a room');
    expect(text(fixture)).toContain('Join a room');
    expect(root.querySelectorAll('form')).toHaveLength(2);
  });

  it('opens the room page after joining with a code', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(Landing);
    await settle(fixture);
    const joinForm = (fixture.nativeElement as HTMLElement).querySelector(
      'app-join-form',
    ) as HTMLElement;

    typeInto(joinForm, '#join-code', 'abc234');
    typeInto(joinForm, '#join-display-name', 'Grace');
    submit(joinForm);
    await settle(fixture);
    http.expectOne('/api/rooms/ABC234/join').flush(session);
    await settle(fixture);

    expect(navigate).toHaveBeenCalledWith(['/r', 'ABC234']);
    http.verify();
  });
});
