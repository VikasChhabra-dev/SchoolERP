import { KEYS, storage } from "./storage";
import type { AuthResponse } from "./types";

/** API base URL, inlined at build time (EXPO_PUBLIC_API_URL). Android emulators reach the host at 10.0.2.2. */
export const API_URL = (process.env.EXPO_PUBLIC_API_URL ?? "http://localhost:5080").replace(/\/$/, "");

export class ApiError extends Error {
  constructor(public status: number, message: string, public fieldErrors: Record<string, string[]> = {}) {
    super(message);
  }
}

type Session = { accessToken: string; refreshToken: string; accessTokenExpiresAt: string };
let session: Session | null = null;
let onSessionEnded: (() => void) | null = null;

export async function loadSession() {
  const raw = await storage.get(KEYS.session);
  session = raw ? (JSON.parse(raw) as Session) : null;
  return session;
}

export async function saveSession(r: AuthResponse) {
  session = { accessToken: r.accessToken, refreshToken: r.refreshToken, accessTokenExpiresAt: r.accessTokenExpiresAt };
  await storage.set(KEYS.session, JSON.stringify(session));
}

export async function clearSession() {
  session = null;
  await storage.remove(KEYS.session);
}

export const currentSession = () => session;
export const setSessionEndedHandler = (fn: () => void) => { onSessionEnded = fn; };

/**
 * Refresh tokens are single-use and a replay ends the whole session on the server, so concurrent
 * requests that hit an expired token share ONE refresh call.
 */
let refreshing: Promise<boolean> | null = null;
function refreshOnce(): Promise<boolean> {
  if (refreshing) return refreshing;
  const rt = session?.refreshToken;
  if (!rt) return Promise.resolve(false);
  refreshing = (async () => {
    try {
      const res = await fetch(`${API_URL}/api/v1/auth/refresh`, {
        method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify({ refreshToken: rt }),
      });
      if (!res.ok) return false;
      await saveSession((await res.json()) as AuthResponse);
      return true;
    } catch {
      return false;
    } finally {
      setTimeout(() => { refreshing = null; }, 0);
    }
  })();
  return refreshing;
}

const expiresSoon = () => !session || Date.parse(session.accessTokenExpiresAt) - Date.now() < 30_000;

async function parseError(res: Response): Promise<ApiError> {
  const data = await res.json().catch(() => null);
  const fallback = res.status === 403 ? "You don't have access to this." : res.status === 404 ? "Not found." : res.status === 429 ? "Too many attempts. Please wait." : "Something went wrong.";
  return new ApiError(res.status, data?.title ?? fallback, data?.errors ?? {});
}

/** Authenticated request with transparent refresh. Throws ApiError. */
export async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  if (session && expiresSoon()) await refreshOnce();
  const send = () => fetch(`${API_URL}/api/v1${path}`, {
    method,
    headers: {
      accept: "application/json",
      ...(body !== undefined ? { "content-type": "application/json" } : {}),
      ...(session ? { authorization: `Bearer ${session.accessToken}` } : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });

  let res: Response;
  try { res = await send(); } catch { throw new ApiError(0, "No connection. Check your internet and try again."); }
  if (res.status === 401 && session) {
    if (await refreshOnce()) res = await send();
    if (res.status === 401) {
      await clearSession();
      onSessionEnded?.();
      throw new ApiError(401, "Your session has ended. Please sign in again.");
    }
  }
  if (res.status === 204) return undefined as T;
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as T;
}

/** Authenticated multipart upload (homework files). FormData sets its own content type. */
export async function upload<T>(path: string, form: FormData): Promise<T> {
  if (session && expiresSoon()) await refreshOnce();
  const send = () => fetch(`${API_URL}/api/v1${path}`, { method: "POST", headers: { accept: "application/json", ...(session ? { authorization: `Bearer ${session.accessToken}` } : {}) }, body: form });
  let res: Response;
  try { res = await send(); } catch { throw new ApiError(0, "No connection. Check your internet and try again."); }
  if (res.status === 401 && session && (await refreshOnce())) res = await send();
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as T;
}

/** Unauthenticated call (login, OTP). */
export async function publicPost<T>(path: string, body: unknown): Promise<T> {
  let res: Response;
  try {
    res = await fetch(`${API_URL}/api/v1${path}`, { method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(body) });
  } catch { throw new ApiError(0, "No connection. Check your internet and try again."); }
  if (res.status === 204 || res.status === 202) return (await res.json().catch(() => undefined)) as T;
  if (!res.ok) throw await parseError(res);
  return (await res.json()) as T;
}

export const api = {
  get: <T>(p: string) => request<T>("GET", p),
  post: <T>(p: string, b: unknown = {}) => request<T>("POST", p, b),
  put: <T>(p: string, b: unknown) => request<T>("PUT", p, b),
  del: (p: string) => request<void>("DELETE", p),
};

/** Authorised file URL + header (photos are private; never public links). */
export function fileSource(id: string) {
  return { uri: `${API_URL}/api/v1/files/${id}`, headers: session ? { Authorization: `Bearer ${session.accessToken}` } : undefined };
}
