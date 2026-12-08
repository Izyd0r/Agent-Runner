const TOKEN_KEY = 'agenthub.accessToken'
const REFRESH_KEY = 'agenthub.refreshToken'
const EXPIRES_KEY = 'agenthub.expiresAt'
const API_BASE = '/api'
const DEFAULT_TTL_SEC = 3600

let lastRefreshAt = 0

export interface AuthTokenResponse {
  accessToken: string
  refreshToken?: string
  expiresIn?: number
}

export interface RegisterPayload {
  email: string
  password: string
  displayName: string
  gitHubUsername?: string
  roleTitle?: string
}

function emitAuthChanged() {
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new Event('auth-changed'))
  }
}

export function getToken(): string | null {
  try {
    return localStorage.getItem(TOKEN_KEY)
  } catch {
    return null
  }
}

export function getRefreshToken(): string | null {
  try {
    return localStorage.getItem(REFRESH_KEY)
  } catch {
    return null
  }
}

export function getExpiresAt(): number | null {
  try {
    const raw = localStorage.getItem(EXPIRES_KEY)
    if (!raw) return null
    const parsed = Number(raw)
    return Number.isFinite(parsed) ? parsed : null
  } catch {
    return null
  }
}

export function setSession(res: AuthTokenResponse) {
  const ttlMs = (res.expiresIn ?? DEFAULT_TTL_SEC) * 1000
  localStorage.setItem(TOKEN_KEY, res.accessToken)
  if (res.refreshToken) {
    localStorage.setItem(REFRESH_KEY, res.refreshToken)
  }
  localStorage.setItem(EXPIRES_KEY, String(Date.now() + ttlMs))
  lastRefreshAt = Date.now()
  emitAuthChanged()
}

export function logout() {
  try {
    localStorage.removeItem(TOKEN_KEY)
    localStorage.removeItem(REFRESH_KEY)
    localStorage.removeItem(EXPIRES_KEY)
  } catch {
    // ignore storage errors
  }
  lastRefreshAt = 0
  emitAuthChanged()
}

export function resetRefreshThrottle() {
  lastRefreshAt = 0
}

async function parseErrorMessage(res: Response): Promise<string> {
  const text = await res.text()
  if (!text) return `Request failed (${res.status})`
  try {
    const json = JSON.parse(text) as { message?: string; detail?: string; title?: string }
    if (typeof json === 'string') return json
    return json.message || json.detail || json.title || text
  } catch {
    return text.replace(/^"|"$/g, '')
  }
}

export async function api<T = unknown>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers)
  if (init.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }
  const token = getToken()
  if (token && !headers.has('Authorization')) {
    headers.set('Authorization', `Bearer ${token}`)
  }

  const res = await fetch(`${API_BASE}${path}`, { ...init, headers })

  if (!res.ok) {
    if (res.status === 401 && !path.startsWith('/auth/')) {
      logout()
    }
    throw new Error(await parseErrorMessage(res))
  }

  if (res.status === 204 || res.headers.get('content-length') === '0') {
    return undefined as T
  }

  const contentType = res.headers.get('content-type') ?? ''
  if (contentType.includes('application/json')) {
    return (await res.json()) as T
  }
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export async function login(email: string, password: string): Promise<void> {
  const res = await api<AuthTokenResponse>('/auth/login', {
    method: 'POST',
    body: JSON.stringify({ email, password }),
  })
  setSession(res)
}

export async function register(payload: RegisterPayload): Promise<void> {
  await api('/auth/signup', {
    method: 'POST',
    body: JSON.stringify(payload),
  })
}

export async function forgotPassword(email: string): Promise<void> {
  await api('/auth/forgot-password', {
    method: 'POST',
    body: JSON.stringify({ email }),
  })
}

export async function resetPassword(
  email: string,
  resetCode: string,
  newPassword: string,
): Promise<void> {
  await api('/auth/reset-password', {
    method: 'POST',
    body: JSON.stringify({ email, resetCode, newPassword }),
  })
}

export async function refreshSession(minIntervalMs = 0): Promise<boolean> {
  const refreshToken = getRefreshToken()
  if (!refreshToken) return false
  const now = Date.now()
  if (minIntervalMs > 0 && now - lastRefreshAt < minIntervalMs) {
    return false
  }
  lastRefreshAt = now
  try {
    const res = await api<AuthTokenResponse>('/auth/refresh', {
      method: 'POST',
      body: JSON.stringify({ refreshToken }),
    })
    setSession(res)
    return true
  } catch {
    return false
  }
}
