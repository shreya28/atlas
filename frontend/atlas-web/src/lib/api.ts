/**
 * Thin fetch wrapper. Cookies are always sent (same-origin session, ADR-0008).
 * Errors are normalised to ApiError carrying the server's RFC 9457 ProblemDetails.
 */
export type ProblemDetails = {
  type?: string
  title?: string
  status?: number
  detail?: string
  errorCode?: string
  traceId?: string
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly status: number
  readonly problem: ProblemDetails | null

  constructor(status: number, problem: ProblemDetails | null, fallback: string) {
    super(problem?.detail ?? problem?.title ?? fallback)
    this.name = 'ApiError'
    this.status = status
    this.problem = problem
  }
}

const offline = () => new ApiError(0, null, 'Atlas could not reach the server. Check your connection and try again.')

async function readProblem(response: Response): Promise<ProblemDetails | null> {
  const isJson = response.headers.get('content-type')?.includes('json')
  return isJson ? ((await response.json().catch(() => null)) as ProblemDetails | null) : null
}

export async function apiGet<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, {
      ...init,
      credentials: 'include',
      headers: { Accept: 'application/json', ...init?.headers },
    })
  } catch {
    throw offline()
  }

  if (!response.ok) {
    throw new ApiError(response.status, await readProblem(response), `The server answered with status ${response.status}.`)
  }
  return (await response.json()) as T
}

/*
 * Antiforgery (ADR-0008): every state-changing call carries a token in the X-XSRF-TOKEN header.
 * The token lives only in memory (never in storage) and is tied to who is signed in, so it is
 * dropped whenever that changes. A stale token gets one automatic refresh and retry.
 */
let csrfToken: string | null = null
let csrfRequest: Promise<string> | null = null

async function csrf(): Promise<string> {
  if (csrfToken) return csrfToken
  csrfRequest ??= apiGet<{ token: string }>('/api/v1/auth/csrf')
    .then((r) => (csrfToken = r.token))
    .finally(() => (csrfRequest = null))
  return csrfRequest
}

/** Forget the antiforgery token. Call after signing in, signing out or deleting the account. */
export function resetCsrf() {
  csrfToken = null
}

export type SendMethod = 'POST' | 'PUT' | 'DELETE'

/** Sends a state-changing request. JSON bodies are serialised; FormData is sent as multipart. */
export async function apiSend<T = void>(method: SendMethod, path: string, body?: unknown, extra?: Record<string, string>, retried = false): Promise<T> {
  const token = await csrf()
  const isForm = body instanceof FormData
  const headers: Record<string, string> = { Accept: 'application/json', 'X-XSRF-TOKEN': token, ...extra }
  if (body !== undefined && !isForm) headers['Content-Type'] = 'application/json'

  let response: Response
  try {
    response = await fetch(path, {
      method,
      credentials: 'include',
      headers,
      body: isForm ? body : body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw offline()
  }

  if (!response.ok) {
    const problem = await readProblem(response)
    if (!retried && problem?.errorCode === 'auth.antiforgery') {
      resetCsrf()
      return apiSend<T>(method, path, body, extra, true)
    }
    throw new ApiError(response.status, problem, `The server answered with status ${response.status}.`)
  }

  const text = response.status === 204 ? '' : await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

/** Field errors from a 400 response, keyed by the request's camelCase field names. */
export function fieldErrors(error: unknown): Record<string, string> {
  if (!(error instanceof ApiError) || !error.problem?.errors) return {}
  return Object.fromEntries(Object.entries(error.problem.errors).map(([k, v]) => [k, v[0] ?? 'Check this field.']))
}

export type ServiceMeta = {
  name: string
  version: string
  environment: string
  serverTimeUtc: string
  database: 'connected' | 'unavailable'
}

/**
 * Query retry policy: a dropped connection or a server error may pass, so try twice more;
 * a 4xx answer (not found, not allowed, invalid) will not change, so show it at once.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  if (error instanceof ApiError && error.status >= 400 && error.status < 500) return false
  return failureCount < 2
}
