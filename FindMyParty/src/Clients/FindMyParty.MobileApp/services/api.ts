// The one way the app talks to the server. No React Native imports, so it is unit-tested in plain Node
// (services/__tests__/api.test.mjs). `apiClient.ts` wires it to the device.

/**
 * What went wrong, in terms a screen can act on:
 * - `offline`: no answer (no connection, timeout). Keep what is on screen, offer retry.
 * - `signed_out`: there is no session any more. Send the user to sign in.
 * - `conflict`: the request was fine but cannot happen now; `code` says why (`sold_out`, `not_bookable`, ...).
 * - `invalid`: the input was refused; `message` is the first reason.
 */
export type ApiErrorKind =
  | 'offline'
  | 'signed_out'
  | 'forbidden'
  | 'not_found'
  | 'conflict'
  | 'invalid'
  | 'rate_limited'
  | 'server';

export class ApiError extends Error {
  kind: ApiErrorKind;
  /** HTTP status, when the server answered. */
  status?: number;
  /** The server's machine-readable reason, e.g. `sold_out`. */
  code?: string;
  /** The rest of the server's problem body, e.g. `firstCheckedInAt` on `already_used`. */
  data?: Record<string, unknown>;

  constructor(kind: ApiErrorKind, message?: string, status?: number, code?: string, data?: Record<string, unknown>) {
    super(message ?? kind);
    this.name = 'ApiError';
    this.kind = kind;
    this.status = status;
    this.code = code;
    this.data = data;
  }
}

type ApiResponse = Pick<Response, 'ok' | 'status' | 'text'>;

export interface ApiDeps {
  baseUrl: string;
  /** `timeoutMs`, when given, is how long to wait for an answer before giving up (counted as offline). */
  fetch: (url: string, init: RequestInit, timeoutMs?: number) => Promise<ApiResponse>;
  /** A token that is safe to send now, or null when there is no session. */
  getAccessToken: () => Promise<string | null>;
  /** Renews the session after the server refused a token. */
  refresh: () => Promise<'ok' | 'rejected' | 'unreachable'>;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  /** A plain object is sent as JSON. A FormData is sent as it is (file uploads). */
  body?: unknown;
  headers?: Record<string, string>;
  /**
   * Default true: a token is required, and with no session the request fails as `signed_out` without being sent.
   * `false`: no token is sent (endpoints that never look at who is asking).
   * `'optional'`: for endpoints that work signed out and say more to a signed-in viewer. The token is sent
   * when there is a session; with no session, or one that cannot be renewed, the request goes on without it.
   */
  auth?: boolean | 'optional';
  /**
   * How long to wait for the answer. Default: the client's usual timeout for JSON, `UPLOAD_TIMEOUT_MS`
   * for a FormData body, since a photo on a weak signal takes far longer than 8 seconds.
   */
  timeoutMs?: number;
}

/** How long an upload (a FormData body) may take before it counts as offline. */
export const UPLOAD_TIMEOUT_MS = 60_000;

/** The timeout to pass to `fetch` for these options, or undefined for the client's default. */
export function timeoutFor(options: Pick<RequestOptions, 'body' | 'timeoutMs'>): number | undefined {
  if (options.timeoutMs !== undefined) return options.timeoutMs;
  return isFormData(options.body) ? UPLOAD_TIMEOUT_MS : undefined;
}

const KIND_BY_STATUS: Record<number, ApiErrorKind> = {
  400: 'invalid',
  401: 'signed_out',
  403: 'forbidden',
  404: 'not_found',
  409: 'conflict',
  422: 'invalid',
  429: 'rate_limited',
};

function isFormData(body: unknown): body is FormData {
  return typeof FormData !== 'undefined' && body instanceof FormData;
}

/** Reads the server's problem body: `{ title, code, errors: { Field: [reason] } }`. */
function errorFrom(status: number, text: string): ApiError {
  const kind = KIND_BY_STATUS[status] ?? 'server';
  let message: string | undefined;
  let code: string | undefined;
  let data: Record<string, unknown> | undefined;
  try {
    const body = JSON.parse(text) as { title?: unknown; code?: unknown; errors?: Record<string, unknown> } | string | null;
    if (typeof body === 'string') {
      message = body;
    } else if (body) {
      data = body as Record<string, unknown>;
      if (typeof body.code === 'string') code = body.code;
      const firstFieldError = body.errors && Object.values(body.errors).flat().find((v): v is string => typeof v === 'string');
      message = firstFieldError ?? (typeof body.title === 'string' ? body.title : undefined);
    }
  } catch {
    if (text && text.length < 300) message = text; // plain-text reasons from older endpoints
  }
  return new ApiError(kind, message, status, code, data);
}

export function createApi(deps: ApiDeps) {
  async function send(path: string, options: RequestOptions, token: string | null): Promise<ApiResponse> {
    const headers: Record<string, string> = { ...options.headers };
    if (token) headers.Authorization = `Bearer ${token}`;

    let body: BodyInit | undefined;
    if (isFormData(options.body)) {
      body = options.body; // the platform sets the multipart boundary
    } else if (options.body !== undefined) {
      headers['Content-Type'] = 'application/json';
      body = JSON.stringify(options.body);
    }

    try {
      const init: RequestInit = { method: options.method ?? 'GET', headers, body };
      const timeoutMs = timeoutFor(options);
      return await (timeoutMs === undefined
        ? deps.fetch(`${deps.baseUrl}${path}`, init)
        : deps.fetch(`${deps.baseUrl}${path}`, init, timeoutMs));
    } catch {
      throw new ApiError('offline');
    }
  }

  return {
    /**
     * Returns the parsed body (undefined for an empty answer) or throws an `ApiError`.
     * If the server refuses the token, the session is renewed and the request sent once more.
     * See `RequestOptions.auth` for what happens with no session.
     */
    async request<T = unknown>(path: string, options: RequestOptions = {}): Promise<T> {
      const auth = options.auth ?? true;
      let token = auth === false ? null : await deps.getAccessToken();
      if (auth === true && !token) throw new ApiError('signed_out');

      let response = await send(path, options, token);
      if (response.status === 401 && token) {
        const renewed = await deps.refresh();
        if (auth === 'optional') {
          // Signed-out data beats no data: with no renewed token the request is sent once more without one.
          token = renewed === 'ok' ? await deps.getAccessToken() : null;
        } else {
          if (renewed === 'unreachable') throw new ApiError('offline');
          token = renewed === 'ok' ? await deps.getAccessToken() : null;
          if (!token) throw new ApiError('signed_out', undefined, 401);
        }
        response = await send(path, options, token);
      }

      const text = await response.text();
      if (!response.ok) throw errorFrom(response.status, text);
      return (text ? JSON.parse(text) : undefined) as T;
    },
  };
}

export type Api = ReturnType<typeof createApi>;
