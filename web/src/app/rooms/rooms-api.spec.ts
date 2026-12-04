import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { session, snapshot } from '../../testing/test-helpers';
import { ApiError } from './api-error';
import { RoomsApi, fileNameFromDisposition, normalizeCode } from './rooms-api';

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
    const result = firstValueFrom(api.createRoom({ name: 'Sprint', deckKind: 'Fibonacci' }));

    const request = http.expectOne('/api/rooms');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'Sprint',
      deckKind: 'Fibonacci',
    });
    request.flush(session);

    expect(await result).toEqual(session);
  });

  it('takes over as facilitator with an empty POST body', async () => {
    const result = firstValueFrom(api.changeFacilitator('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/facilitator');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({});
    request.flush(snapshot);

    expect(await result).toEqual(snapshot);
  });

  it('assigns the facilitator role to another participant', async () => {
    const result = firstValueFrom(api.changeFacilitator('ABC234', 'p-2'));

    const request = http.expectOne('/api/rooms/ABC234/facilitator');
    expect(request.request.body).toEqual({ participantId: 'p-2' });
    request.flush(snapshot);

    expect(await result).toEqual(snapshot);
  });

  it('keeps the problem type of a failed call', async () => {
    const result = firstValueFrom(api.changeFacilitator('ABC234'));

    http
      .expectOne('/api/rooms/ABC234/facilitator')
      .flush(
        { type: 'urn:planning-poker:room-archived', title: 'Gone' },
        { status: 410, statusText: 'Gone' },
      );

    await expect(result).rejects.toMatchObject({
      status: 410,
      type: 'urn:planning-poker:room-archived',
    });
  });

  it('casts a vote with POST /api/rooms/{code}/votes', async () => {
    const done = firstValueFrom(api.castVote('ABC234', '13'));

    const request = http.expectOne('/api/rooms/ABC234/votes');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ card: '13' });
    request.flush(null, { status: 204, statusText: 'No Content' });

    await done;
  });

  it('reveals with POST /api/rooms/{code}/reveal and returns the result', async () => {
    const done = firstValueFrom(api.reveal('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/reveal');
    expect(request.request.method).toBe('POST');
    request.flush({ storyId: 's-1', round: 1, votes: [], stats: {}, finalEstimate: null });

    expect((await done).storyId).toBe('s-1');
  });

  it('maps a forbidden reveal to an ApiError', async () => {
    const done = firstValueFrom(api.reveal('ABC234')).catch((error: unknown) => error);

    http
      .expectOne('/api/rooms/ABC234/reveal')
      .flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });

    const error = await done;
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(403);
  });

  it('clears the hidden cards with POST /api/rooms/{code}/clear-votes', async () => {
    const done = firstValueFrom(api.clearVotes('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/clear-votes');
    expect(request.request.method).toBe('POST');
    request.flush({ storyId: 's-1', round: 1, roundStartedAt: '2026-12-04T03:05:00+00:00' });

    expect((await done).roundStartedAt).toBe('2026-12-04T03:05:00+00:00');
  });

  it('deletes a story with DELETE /api/rooms/{code}/stories/{id}', async () => {
    const done = firstValueFrom(api.deleteStory('ABC234', 's 2'));

    const request = http.expectOne('/api/rooms/ABC234/stories/s%202');
    expect(request.request.method).toBe('DELETE');
    request.flush({
      stories: [],
      storyCounts: { active: 0, completed: 0, all: 0 },
      currentStoryId: null,
      result: null,
    });

    expect((await done).storyCounts.all).toBe(0);
  });

  it('pages a tab with GET /api/rooms/{code}/stories', async () => {
    const done = firstValueFrom(api.getStories('ABC234', 'completed', 50, 25));

    const request = http.expectOne((r) => r.url === '/api/rooms/ABC234/stories');
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('tab')).toBe('completed');
    expect(request.request.params.get('offset')).toBe('50');
    expect(request.request.params.get('limit')).toBe('25');
    request.flush({
      items: [],
      total: 60,
      offset: 50,
      limit: 25,
      counts: { active: 1, completed: 60, all: 61 },
    });

    expect((await done).total).toBe(60);
  });

  it('maps a refused delete to an ApiError', async () => {
    const done = firstValueFrom(api.deleteStory('ABC234', 's-2')).catch((error: unknown) => error);

    http
      .expectOne('/api/rooms/ABC234/stories/s-2')
      .flush({ title: 'Story has votes' }, { status: 409, statusText: 'Conflict' });

    const error = await done;
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(409);
  });

  it('starts a re-vote with POST /api/rooms/{code}/revote', async () => {
    const done = firstValueFrom(api.revote('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/revote');
    expect(request.request.method).toBe('POST');
    request.flush({ storyId: 's-1', round: 2, roundStartedAt: null });

    expect((await done).round).toBe(2);
  });

  it('starts the timer with POST /api/rooms/{code}/timer/start', async () => {
    const done = firstValueFrom(api.startTimer('ABC234', 30));

    const request = http.expectOne('/api/rooms/ABC234/timer/start');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ seconds: 30 });
    request.flush({
      timer: {
        status: 'Running',
        durationSeconds: 30,
        remainingSeconds: 30,
        endsAt: '2026-12-04T03:00:30+00:00',
        serverNow: '2026-12-04T03:00:00+00:00',
      },
    });

    expect((await done).timer.status).toBe('Running');
    expect((await done).timer.durationSeconds).toBe(30);
  });

  it('changes the deck with PUT /api/rooms/{code}/deck', async () => {
    const done = firstValueFrom(api.changeDeck('ABC234', { deckKind: 'TShirt' }));

    const request = http.expectOne('/api/rooms/ABC234/deck');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ deckKind: 'TShirt' });
    request.flush({ deckKind: 'TShirt', customDeck: null, cards: ['XS', 'S', 'M'] });

    expect((await done).deckKind).toBe('TShirt');
  });

  it('maps a forbidden re-vote to an ApiError', async () => {
    const done = firstValueFrom(api.revote('ABC234')).catch((error: unknown) => error);

    http
      .expectOne('/api/rooms/ABC234/revote')
      .flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });

    const error = await done;
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(403);
  });

  it('joins with POST /api/rooms/{code}/join', async () => {
    const result = firstValueFrom(api.joinRoom('ABC234', { role: 'Observer', passphrase: 'pw' }));

    const request = http.expectOne('/api/rooms/ABC234/join');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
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
    const result = firstValueFrom(api.joinRoom('ABC234', { role: 'Voter' }));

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

  it('adds a story with POST /api/rooms/{code}/stories', async () => {
    const done = firstValueFrom(api.addStory('ABC234', { title: 'Login page' }));

    const request = http.expectOne('/api/rooms/ABC234/stories');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ title: 'Login page' });
    request.flush({ stories: snapshot.stories, currentStoryId: 's-1', result: null });

    expect((await done).currentStoryId).toBe('s-1');
  });

  it('adds a story from a GitHub link with POST /api/rooms/{code}/stories/github', async () => {
    const done = firstValueFrom(api.addGitHubStory('ABC234', 'acme/app#12'));

    const request = http.expectOne('/api/rooms/ABC234/stories/github');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ link: 'acme/app#12' });
    request.flush({ stories: snapshot.stories, currentStoryId: 's-1', result: null });

    expect((await done).currentStoryId).toBe('s-1');
  });

  it('adds many links in one call and passes the per-link results through', async () => {
    const done = firstValueFrom(api.addGitHubStories('ABC234', ['acme/app#1', 'acme/app#2']));

    const request = http.expectOne('/api/rooms/ABC234/stories/github');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ links: ['acme/app#1', 'acme/app#2'] });
    request.flush({
      results: [
        { input: 'acme/app#1', status: 'Added', storyId: 's-9', key: 'acme/app#1', title: 'One' },
        { input: 'acme/app#2', status: 'NotFound', message: 'Not found' },
      ],
      added: 1,
      change: null,
    });

    const response = await done;
    expect(response.added).toBe(1);
    expect(response.results.map((result) => result.status)).toEqual(['Added', 'NotFound']);
  });

  it('sets and clears the default repository with PUT /api/rooms/{code}/github-repository', async () => {
    const set = firstValueFrom(api.changeGitHubRepository('ABC234', 'acme/app'));
    const first = http.expectOne('/api/rooms/ABC234/github-repository');
    expect(first.request.method).toBe('PUT');
    expect(first.request.body).toEqual({ repository: 'acme/app' });
    first.flush({ repository: 'acme/app' });
    expect((await set).repository).toBe('acme/app');

    const cleared = firstValueFrom(api.changeGitHubRepository('ABC234', null));
    const second = http.expectOne('/api/rooms/ABC234/github-repository');
    expect(second.request.body).toEqual({ repository: null });
    second.flush({ repository: null });
    expect((await cleared).repository).toBeNull();
  });

  it('refreshes a story with POST /api/rooms/{code}/stories/{id}/refresh', async () => {
    const done = firstValueFrom(api.refreshStory('ABC234', 's-2'));

    const request = http.expectOne('/api/rooms/ABC234/stories/s-2/refresh');
    expect(request.request.method).toBe('POST');
    request.flush({ stories: snapshot.stories, currentStoryId: 's-2', result: null });

    expect((await done).currentStoryId).toBe('s-2');
  });

  it('maps a duplicate-link refusal, keeping which story it is', async () => {
    const done = firstValueFrom(api.addGitHubStory('ABC234', 'acme/app#12')).catch(
      (error: unknown) => error,
    );

    http.expectOne('/api/rooms/ABC234/stories/github').flush(
      {
        type: 'urn:planning-poker:story-duplicate',
        title: 'Already in this room',
        detail: 'Already in this room as story 2.',
        status: 409,
        storyId: 's-2',
        position: 2,
      },
      { status: 409, statusText: 'Conflict' },
    );

    const error = (await done) as ApiError;
    expect(error.type).toBe('urn:planning-poker:story-duplicate');
    expect(error.lines).toEqual(['Already in this room as story 2.']);
    expect(error.extensions).toEqual({ storyId: 's-2', position: 2 });
  });

  it('selects a story with POST /api/rooms/{code}/stories/{id}/select', async () => {
    const done = firstValueFrom(api.selectStory('ABC234', 's-2'));

    const request = http.expectOne('/api/rooms/ABC234/stories/s-2/select');
    expect(request.request.method).toBe('POST');
    request.flush({ stories: snapshot.stories, currentStoryId: 's-2', result: null });

    expect((await done).currentStoryId).toBe('s-2');
  });

  it('loads history with GET /api/rooms/{code}/history', async () => {
    const done = firstValueFrom(api.getHistory('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/history');
    expect(request.request.method).toBe('GET');
    request.flush({
      room: { ...snapshot.room, cards: snapshot.room.cards },
      stories: [],
    });

    expect((await done).stories).toEqual([]);
  });

  it('downloads the CSV export', async () => {
    const done = firstValueFrom(api.exportRoom('ABC234', 'csv'));

    const request = http.expectOne('/api/rooms/ABC234/export.csv');
    expect(request.request.method).toBe('GET');
    request.flush(new Blob(['RoomCode\r\nABC234\r\n']), {
      headers: { 'Content-Disposition': 'attachment; filename=planning-poker-ABC234.csv' },
    });

    const file = await done;
    expect(file.fileName).toBe('planning-poker-ABC234.csv');
    expect(await file.blob.text()).toContain('ABC234');
  });

  it('closes the room with POST /api/rooms/{code}/close', async () => {
    const done = firstValueFrom(api.closeRoom('ABC234'));

    const request = http.expectOne('/api/rooms/ABC234/close');
    expect(request.request.method).toBe('POST');
    request.flush({ closedAt: '2026-12-04T06:00:00+00:00' });

    expect((await done).closedAt).toBe('2026-12-04T06:00:00+00:00');
  });
});

describe('fileNameFromDisposition', () => {
  it('reads a quoted or unquoted filename, and falls back when the header is missing', () => {
    expect(fileNameFromDisposition('attachment; filename=planning-poker-ABC234.csv', 'x')).toBe(
      'planning-poker-ABC234.csv',
    );
    expect(fileNameFromDisposition('attachment; filename="plan.csv"', 'x')).toBe('plan.csv');
    expect(fileNameFromDisposition(null, 'fallback.json')).toBe('fallback.json');
  });
});

describe('normalizeCode', () => {
  it('trims and upper-cases', () => {
    expect(normalizeCode('  abc234 ')).toBe('ABC234');
  });
});
