import { HttpErrorResponse } from '@angular/common/http';
import { ApiError, toApiError } from './api-error';

function http(status: number, body: unknown): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: body, statusText: 'x' });
}

describe('toApiError', () => {
  it('reads title and detail from problem details', () => {
    const error = toApiError(
      http(409, { title: 'Display name already in use', detail: 'Pick another name.' }),
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(409);
    expect(error.title).toBe('Display name already in use');
    expect(error.detail).toBe('Pick another name.');
    expect(error.lines).toEqual(['Pick another name.']);
    expect(error.message).toBe('Pick another name.');
  });

  it('flattens validation errors into lines', () => {
    const error = toApiError(
      http(400, {
        title: 'One or more validation errors occurred.',
        errors: { Name: ['Name is required.'], DisplayName: ['Too long.', 'Bad.'] },
      }),
    );

    expect(error.status).toBe(400);
    expect(error.messages).toEqual(['Name is required.', 'Too long.', 'Bad.']);
    expect(error.lines).toEqual(['Name is required.', 'Too long.', 'Bad.']);
  });

  it('falls back to the title when there is no detail', () => {
    const error = toApiError(http(404, { title: 'Room not found' }));

    expect(error.lines).toEqual(['Room not found']);
  });

  it('explains a rate limit, with or without a body', () => {
    expect(toApiError(http(429, null)).title).toBe('Too many requests');
    const error = toApiError(
      http(429, { title: 'Too many requests', detail: 'Slow down and try again in 12 seconds.' }),
    );
    expect(error.status).toBe(429);
    expect(error.lines).toEqual(['Slow down and try again in 12 seconds.']);
  });

  it('describes an unreachable server', () => {
    const error = toApiError(http(0, new ProgressEvent('error')));

    expect(error.status).toBe(0);
    expect(error.title).toBe('Cannot reach the server');
  });

  it('copes with non-JSON error bodies', () => {
    expect(toApiError(http(502, '<html>Bad gateway</html>')).title).toBe(
      'The server had a problem',
    );
    expect(toApiError(http(418, null)).title).toBe('The request failed');
  });

  it('passes an ApiError through and wraps unknown errors', () => {
    const original = new ApiError(403, 'No', null);

    expect(toApiError(original)).toBe(original);
    expect(toApiError(new Error('boom')).status).toBe(-1);
  });
});
