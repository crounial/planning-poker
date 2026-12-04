import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { session, snapshot } from '../../testing/test-helpers';
import { ApiError } from './api-error';
import { RoomsApi, normalizeCode } from './rooms-api';

describe('RoomsApi', () => {
  let api: RoomsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(RoomsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('creates a room with POST /api/rooms', async () => {
    const result = firstValueFrom(
      api.createRoom({ name: 'Sprint', displayName: 'Ada', deckKind: 'Fibonacci' }),
    );

    const request = http.expectOne('/api/rooms');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'Sprint',
      displayName: 'Ada',
      deckKind: 'Fibonacci',
    });
    request.flush(session);

    expect(await result).toEqual(session);
  });

  it('joins with POST /api/rooms/{code}/join', async () => {
    const result = firstValueFrom(
      api.joinRoom('ABC234', { displayName: 'Grace', role: 'Observer', passphrase: 'pw' }),
    );

    const request = http.expectOne('/api/rooms/ABC234/join');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      displayName: 'Grace',
      role: 'Observer',
      passphrase: 'pw',
    });
    request.flush(session);

    expect((await result).code).toBe('ABC234');
  });

  it('reads the snapshot with GET /api/rooms/{code}', async () => {
    const result = firstValueFrom(api.getRoom('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234');
    expect(request.request.method).toBe('GET');
    request.flush(snapshot);

    expect(await result).toEqual(snapshot);
  });

  it('url-encodes the code', async () => {
    const result = firstValueFrom(api.getRoom('a/b c')).catch(() => undefined);

    http.expectOne('/api/rooms/a%2Fb%20c').flush({}, { status: 404, statusText: 'Not Found' });
    await result;
  });

  it('turns problem responses into ApiError', async () => {
    const result = firstValueFrom(api.joinRoom('ABC234', { displayName: 'Grace', role: 'Voter' }));

    http
      .expectOne('/api/rooms/ABC234/join')
      .flush(
        { title: 'Display name already in use', detail: 'Choose a different one.' },
        { status: 409, statusText: 'Conflict' },
      );

    await expect(result).rejects.toMatchObject({
      name: 'ApiError',
      status: 409,
      title: 'Display name already in use',
    });
    await expect(result).rejects.toBeInstanceOf(ApiError);
  });

  it('reports network failures as status 0', async () => {
    const result = firstValueFrom(api.getRoom('ABC234'));

    http.expectOne('/api/rooms/ABC234').error(new ProgressEvent('error'));

    await expect(result).rejects.toMatchObject({ status: 0, title: 'Cannot reach the server' });
  });
});

describe('normalizeCode', () => {
  it('trims and upper-cases', () => {
    expect(normalizeCode('  abc234 ')).toBe('ABC234');
  });
});
