// Thin fetch wrapper: adds the token and branch header, turns problem responses into ApiError.

export class ApiError extends Error {
  readonly status: number
  readonly code: string
  constructor(status: number, code: string, message: string) {
    super(message)
    this.status = status
    this.code = code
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
  const data = text ? JSON.parse(text) : undefined
  if (!res.ok) {
    // Signed out, or the password was reset by the administrator: back to the sign-in screen
    if (auth.token && (res.status === 401 || data?.code === 'PASSWORD_CHANGE_REQUIRED')) auth.onUnauthorized()
    throw new ApiError(res.status, data?.code ?? `HTTP_${res.status}`, data?.detail ?? res.statusText)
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
