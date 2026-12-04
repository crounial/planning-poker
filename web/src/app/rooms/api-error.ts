import { HttpErrorResponse } from '@angular/common/http';

/** A failed API call, reduced to what the UI needs. Built from RFC 9457 problem details. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    readonly detail: string | null,
    /** Validation messages, flattened. Empty unless the API sent an `errors` object. */
    readonly messages: string[] = [],
    /** The problem `type` URN when the API sent one (for example not-an-org-member). */
    readonly type: string | null = null,
    /** The problem's extra members (for example the story a duplicate refers to). */
    readonly extensions: Readonly<Record<string, unknown>> = {},
  ) {
    super(detail ?? title);
    this.name = 'ApiError';
  }

  /** One line per problem, suitable for an alert. */
  get lines(): string[] {
    if (this.messages.length > 0) {
      return this.messages;
    }
    return [this.detail ?? this.title];
  }
}

interface ProblemBody {
  type?: unknown;
  title?: unknown;
  detail?: unknown;
  errors?: unknown;
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }

  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return new ApiError(
        0,
        'Cannot reach the server',
        'The server did not respond. Check your connection and try again.',
      );
    }

    const body: ProblemBody = typeof error.error === 'object' && error.error ? error.error : {};
    const title = typeof body.title === 'string' ? body.title : fallbackTitle(error.status);
    const detail = typeof body.detail === 'string' ? body.detail : null;
    const type = typeof body.type === 'string' ? body.type : null;
    return new ApiError(
      error.status,
      title,
      detail,
      flattenErrors(body.errors),
      type,
      extensionsOf(body),
    );
  }

  return new ApiError(-1, 'Something went wrong', 'An unexpected error occurred.');
}

const STANDARD_MEMBERS = new Set(['type', 'title', 'status', 'detail', 'instance', 'errors']);

function extensionsOf(body: object): Record<string, unknown> {
  return Object.fromEntries(Object.entries(body).filter(([key]) => !STANDARD_MEMBERS.has(key)));
}

function flattenErrors(errors: unknown): string[] {
  if (typeof errors !== 'object' || errors === null) {
    return [];
  }
  return Object.values(errors).flatMap((value) =>
    Array.isArray(value) ? value.filter((m): m is string => typeof m === 'string') : [],
  );
}

function fallbackTitle(status: number): string {
  if (status === 429) {
    return 'Too many requests';
  }
  return status >= 500 ? 'The server had a problem' : 'The request failed';
}
