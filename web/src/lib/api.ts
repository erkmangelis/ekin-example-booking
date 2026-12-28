// One place for every call to the API: the demo session header, the owner's token, and problem
// responses turned into errors with the server's message and code.

const DEMO_KEY = 'booking.demo';
const TOKEN_KEY = 'booking.token';

export interface DemoSession {
  id: string;
  ownerEmail: string;
  ownerPassword: string;
  idleMinutes: number;
}

export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code?: string,
    readonly errors?: Record<string, string[]>,
  ) {
    super(message);
  }
}

let demo: DemoSession | null = read<DemoSession>(DEMO_KEY);
let onExpired: (() => void) | null = null;
let onSignedOut: (() => void) | null = null;

function read<T>(key: string): T | null {
  try {
    const raw = sessionStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

/** The demo copy this tab uses. sessionStorage is per tab, so a new tab gets a new copy. */
export function demoSession(): DemoSession | null {
  return demo;
}

/**
 * Asks for a private copy of the demo once per tab. Returns false when the server is not a demo
 * (it answers 404), which is how the same front end runs in a real deployment.
 */
export async function startDemo(force = false): Promise<boolean> {
  if (demo && !force) return true;
  const response = await fetch('/v1/demo/sessions', { method: 'POST' });
  if (response.status === 404) return false;
  if (!response.ok) throw await toError(response);
  demo = (await response.json()) as DemoSession;
  sessionStorage.setItem(DEMO_KEY, JSON.stringify(demo));
  sessionStorage.removeItem(TOKEN_KEY);
  return true;
}

export function onDemoExpired(handler: () => void) {
  onExpired = handler;
}

export function onSignOut(handler: () => void) {
  onSignedOut = handler;
}

export function token(): string | null {
  return sessionStorage.getItem(TOKEN_KEY);
}

export function setToken(value: string | null) {
  if (value) sessionStorage.setItem(TOKEN_KEY, value);
  else sessionStorage.removeItem(TOKEN_KEY);
}

async function toError(response: Response): Promise<ApiError> {
  let body: { title?: string; detail?: string; code?: string; errors?: Record<string, string[]> } = {};
  try {
    body = await response.json();
  } catch {
    // Not JSON: keep the status text.
  }
  const fromErrors = body.errors ? Object.values(body.errors).flat()[0] : undefined;
  const message = body.detail ?? fromErrors ?? body.title ?? (response.statusText || 'Something went wrong.');
  return new ApiError(message, response.status, body.code, body.errors);
}

export async function api<T>(path: string, init: RequestInit & { json?: unknown } = {}): Promise<T> {
  const headers = new Headers(init.headers);
  if (demo) headers.set('X-Demo-Session', demo.id);
  const bearer = token();
  if (bearer) headers.set('Authorization', `Bearer ${bearer}`);
  let body = init.body;
  if (init.json !== undefined) {
    headers.set('Content-Type', 'application/json');
    body = JSON.stringify(init.json);
  }

  let response: Response;
  try {
    response = await fetch(path, { ...init, headers, body });
  } catch {
    throw new ApiError('Could not reach the server. Check your connection and try again.', 0);
  }

  if (response.status === 410 && demo) {
    onExpired?.();
  }
  if (response.status === 401 && bearer) {
    setToken(null);
    onSignedOut?.();
  }
  if (!response.ok) throw await toError(response);
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

/** A key for one logical write, so a retried request (double click, flaky network) books once. */
export function idempotencyKey(): string {
  return crypto.randomUUID();
}
