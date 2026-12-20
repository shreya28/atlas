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

export async function apiGet<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, {
      ...init,
      credentials: 'include',
      headers: { Accept: 'application/json', ...init?.headers },
    })
  } catch {
    throw new ApiError(0, null, 'Atlas could not reach the server. Check your connection and try again.')
  }

  if (!response.ok) {
    const isProblem = response.headers.get('content-type')?.includes('json')
    const problem = isProblem ? ((await response.json().catch(() => null)) as ProblemDetails | null) : null
    throw new ApiError(response.status, problem, `The server answered with status ${response.status}.`)
  }
  return (await response.json()) as T
}

export type ServiceMeta = {
  name: string
  version: string
  environment: string
  serverTimeUtc: string
  database: 'connected' | 'unavailable'
}
