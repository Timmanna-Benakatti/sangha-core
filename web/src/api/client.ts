// Thin fetch wrapper: adds the token and branch header, turns problem responses into ApiError.

export class ApiError extends Error {
  readonly status: number
  readonly code: string
  /** The server's reference for this request: the key to find it in the logs */
  readonly ref?: string
  constructor(status: number, code: string, message: string, ref?: string) {
    super(message)
    this.status = status
    this.code = code
    this.ref = ref
  }
}

const auth = { token: '' as string, branchId: 0 as number, onUnauthorized: () => {} }

export function configureApi(token: string, branchId: number, onUnauthorized: () => void) {
  auth.token = token
  auth.branchId = branchId
  auth.onUnauthorized = onUnauthorized
}

export async function api<T>(path: string, init: { method?: string; body?: unknown } = {}): Promise<T> {
  let res: Response
  try {
    res = await fetch(`/api${path}`, {
      method: init.method ?? (init.body === undefined ? 'GET' : 'POST'),
      headers: {
        'Content-Type': 'application/json',
        ...(auth.token ? { Authorization: `Bearer ${auth.token}` } : {}),
        ...(auth.branchId ? { 'X-Branch-Id': String(auth.branchId) } : {}),
      },
      body: init.body === undefined ? undefined : JSON.stringify(init.body),
    })
  } catch {
    throw new ApiError(0, 'NETWORK', 'The server could not be reached. Check the connection and try again.')
  }

  if (res.status === 204) return undefined as T
  const text = await res.text()
  let data
  try { data = text ? JSON.parse(text) : undefined } catch { data = undefined }
  if (!res.ok) {
    // Signed out, or the password was reset by the administrator: back to the sign-in screen
    if (auth.token && (res.status === 401 || data?.code === 'PASSWORD_CHANGE_REQUIRED')) auth.onUnauthorized()
    throw new ApiError(res.status, data?.code ?? `HTTP_${res.status}`, data?.detail ?? res.statusText, data?.ref ?? res.headers.get('X-Ref') ?? undefined)
  }
  return data as T
}

/** Fetches a protected file (a member photo or document) and returns an object URL for <img>. */
export async function apiBlobUrl(path: string): Promise<string> {
  const res = await fetch(`/api${path}`, {
    headers: {
      ...(auth.token ? { Authorization: `Bearer ${auth.token}` } : {}),
      ...(auth.branchId ? { 'X-Branch-Id': String(auth.branchId) } : {}),
    },
  })
  if (!res.ok) throw new ApiError(res.status, `HTTP_${res.status}`, res.statusText)
  return URL.createObjectURL(await res.blob())
}

/**
 * Tells the server about an error in the browser (a crashed screen, a script error), so it shows up in the logs
 * with who and where. Never throws; the same error is sent once a minute at most, and 20 per page load at most.
 */
const reported = new Map<string, number>()
let reportCount = 0
export async function reportClientError(e: { kind: string; message: string; stack?: string; component?: string; ref?: string }): Promise<string | undefined> {
  const key = `${e.kind}|${e.message}`
  const now = Date.now()
  if (reportCount >= 20 || now - (reported.get(key) ?? 0) < 60_000) return undefined
  reported.set(key, now)
  reportCount++
  try {
    const res = await fetch('/api/client-errors', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        ...(auth.token ? { Authorization: `Bearer ${auth.token}` } : {}),
        ...(auth.branchId ? { 'X-Branch-Id': String(auth.branchId) } : {}),
      },
      body: JSON.stringify({ ...e, page: location.pathname + location.search }),
    })
    return res.ok ? (await res.json()).ref as string : undefined
  } catch {
    return undefined
  }
}
