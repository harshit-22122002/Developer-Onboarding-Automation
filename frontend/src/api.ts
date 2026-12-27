import type { CurrentUser, RegisterPayload, Session } from './types'

export const TOKEN_KEY = 'doa.token'
const SESSION_KEY = 'doa.session'

interface ErrorBody {
  message?: string
  title?: string
  errors?: Record<string, string[]>
}

export function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY)
}

export function getSession(): Session | null {
  const raw = localStorage.getItem(SESSION_KEY)
  return raw ? (JSON.parse(raw) as Session) : null
}

export function saveSession(session: Session): void {
  localStorage.setItem(TOKEN_KEY, session.token)
  localStorage.setItem(SESSION_KEY, JSON.stringify(session))
}

export function clearSession(): void {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(SESSION_KEY)
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function readError(data: ErrorBody, fallback: string): string {
  if (data?.message) {
    return data.message
  }
  if (data?.errors) {
    return Object.values(data.errors).flat().join(' ')
  }
  return data?.title || fallback
}

export async function api<T = unknown>(path: string, options: RequestInit = {}): Promise<T> {
  const token = getToken()
  const headers = new Headers(options.headers)
  if (!headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }
  if (token) {
    headers.set('Authorization', `Bearer ${token}`)
  }

  const response = await fetch(path, { ...options, headers })
  const data: unknown = await response.json().catch(() => ({}))

  if (response.status === 401 && path !== '/api/auth/login' && path !== '/api/auth/register') {
    clearSession()
    if (!window.location.pathname.startsWith('/register')) {
      window.location.assign('/')
    }
    throw new Error(readError(data as ErrorBody, 'Authentication is required.'))
  }

  if (!response.ok) {
    const fallback = response.status === 403 ? 'You do not have permission to perform this action.' : 'Request failed.'
    throw new Error(readError(data as ErrorBody, fallback))
  }
  return data as T
}

export async function login(email: string, password: string): Promise<Session> {
  const session = await api<Session>('/api/auth/login', {
    method: 'POST',
    body: JSON.stringify({ email, password }),
  })
  saveSession(session)
  return session
}

export async function registerDeveloper(payload: RegisterPayload): Promise<Session> {
  const session = await api<Session>('/api/auth/register', {
    method: 'POST',
    body: JSON.stringify(payload),
  })
  saveSession(session)
  return session
}

export async function fetchCurrentUser(): Promise<Session> {
  const user = await api<CurrentUser>('/api/auth/me')
  const session: Session = { ...user, token: getToken() ?? '' }
  saveSession(session)
  return session
}

export async function logout(): Promise<void> {
  try {
    if (getToken()) {
      await api('/api/auth/logout', { method: 'POST' })
    }
  } catch {
    // Signing out of this browser works even when the server cannot be reached.
  } finally {
    clearSession()
  }
}
