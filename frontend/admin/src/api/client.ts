/** RFC 9457 problem details as returned by the admin API. */
export interface ProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errors?: Record<string, string[]>;
}

/** A failed API call. `status` is 0 when the server could not be reached. */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.detail ?? problem.title ?? `Request failed (${status})`);
    this.status = status;
    this.problem = problem;
  }
}

const API_PREFIX = "/api/admin";

let unauthorizedHandler: (() => void) | null = null;

/** Registers what happens when a call other than signing in comes back 401 (the session ended). */
export function onUnauthorized(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

/**
 * Calls the admin API with the session cookie.
 * State-changing requests carry the X-Atya-Admin header the server requires (CSRF protection).
 */
export async function api<T>(path: string, init: { method?: string; body?: unknown } = {}): Promise<T> {
  const method = init.method ?? "GET";
  const headers: Record<string, string> = { Accept: "application/json" };
  if (method !== "GET") {
    headers["X-Atya-Admin"] = "1";
  }
  if (init.body !== undefined) {
    headers["Content-Type"] = "application/json";
  }

  let response: Response;
  try {
    response = await fetch(API_PREFIX + path, {
      method,
      headers,
      credentials: "same-origin",
      body: init.body === undefined ? undefined : JSON.stringify(init.body),
    });
  } catch {
    throw new ApiError(0, { title: "Server unreachable", detail: "Could not reach the server. Check your connection and try again." });
  }

  if (!response.ok) {
    if (response.status === 401 && path !== "/auth/login") {
      unauthorizedHandler?.();
    }
    const problem = await readProblem(response);
    throw new ApiError(response.status, problem);
  }

  // 204, and responses like 202 Accepted that deliberately carry no body, have nothing to parse.
  const text = response.status === 204 ? "" : await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function readProblem(response: Response): Promise<ProblemDetails> {
  try {
    return (await response.json()) as ProblemDetails;
  } catch {
    return { status: response.status, title: response.statusText };
  }
}
