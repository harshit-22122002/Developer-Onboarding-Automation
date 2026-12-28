import type { CurrentUser, RegisterPayload, Role, Session } from './types'

export const TOKEN_KEY = 'doa.token'
const SESSION_KEY = 'doa.session'
const ENDED_KEY = 'doa.sessionEnded'
const REQUEST_TIMEOUT_MS = 90_000

export const CONNECTION_ERROR = 'Cannot reach the server. Check your connection and try again.'

interface ErrorBody {
  message?: string
  title?: string
  errors?: Record<string, string[]> | null
  traceId?: string
}

export class ApiError extends Error {
  readonly status: number
  readonly fields: Record<string, string>

  constructor(message: string, status: number, fields: Record<string, string> = {}) {
    super(message)
    this.status = status
    this.fields = fields
  }
}

export function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY)
}

export function getSession(): Session | null {
  const raw = localStorage.getItem(SESSION_KEY)
  if (!raw) return null
  try {
    const session = JSON.parse(raw) as Session | null
    return session && typeof session.token === 'string' && (session.role === 'Admin' || session.role === 'Developer') ? session : null
  } catch {
    return null
  }
}

export function saveSession(session: Session): void {
  localStorage.setItem(TOKEN_KEY, session.token)
  localStorage.setItem(SESSION_KEY, JSON.stringify(session))
}

export function clearSession(): void {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(SESSION_KEY)
}

interface EndedSession {
  message: string
  path: string
  userId: number | null
}

export function endedSession(): EndedSession | null {
  try {
    return JSON.parse(sessionStorage.getItem(ENDED_KEY) ?? 'null') as EndedSession | null
  } catch {
    return null
  }
}

export function clearEndedSession(): void {
  sessionStorage.removeItem(ENDED_KEY)
}

export function homePath(role: Role): string {
  return role === 'Admin' ? '/admin' : '/developer'
}

/** The page the user was on before signing in, when it belongs to their role. */
export function landingPath(session: Session, from?: string): string {
  const home = homePath(session.role)
  const ended = endedSession()
  const target = ended && ended.userId === session.userId ? ended.path : from
  return target && (target === home || target.startsWith(`${home}/`) || target.startsWith(`${home}?`)) ? target : home
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function readError(data: ErrorBody, status: number): string {
  if (status >= 500 && data?.traceId) return `${data.message || 'Something went wrong on the server. Try again.'} Reference: ${data.traceId}`
  if (data?.message) return data.message
  if (data?.errors) return Object.values(data.errors).flat().join(' ')
  if (status === 403) return 'You do not have permission to perform this action.'
  if (status === 404) return 'The requested item was not found.'
  if (status === 413) return 'The request is too large.'
  if (status === 429) return 'Too many requests. Wait a minute and try again.'
  if (status === 502 || status === 503 || status === 504) return CONNECTION_ERROR
  if (status >= 500) return 'Something went wrong on the server. Try again.'
  return data?.title || 'Request failed.'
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

  let response: Response
  try {
    response = await fetch(path, { ...options, headers, signal: options.signal ?? AbortSignal.timeout(REQUEST_TIMEOUT_MS) })
  } catch (err) {
    if (err instanceof DOMException && err.name === 'TimeoutError') {
      throw new ApiError('The server took too long to respond. Try again.', 0)
    }
    throw new ApiError(CONNECTION_ERROR, 0)
  }

  const data: unknown = await response.json().catch(() => ({}))
  const body = (data ?? {}) as ErrorBody

  if (response.status === 401 && path !== '/api/auth/login' && path !== '/api/auth/register') {
    const message = body.message && body.message !== 'Authentication is required.' ? body.message : 'Your session has expired. Sign in again.'
    // A request sent with an older token must not end the session that replaced it.
    const current = getToken()
    if (token && current !== token) throw new ApiError(message, 401)
    if (token && path !== '/api/auth/logout') {
      const ended: EndedSession = { message, path: window.location.pathname + window.location.search, userId: getSession()?.userId ?? null }
      sessionStorage.setItem(ENDED_KEY, JSON.stringify(ended))
    }
    clearSession()
    if (path !== '/api/auth/logout' && !window.location.pathname.startsWith('/register')) {
      window.location.assign('/')
    }
    throw new ApiError(message, 401)
  }

  if (!response.ok) {
    const fields: Record<string, string> = {}
    for (const [name, messages] of Object.entries(body.errors ?? {})) {
      // Nested errors such as "variables[0].name" belong to their top-level field.
      const root = name.split(/[.[]/)[0]
      if (messages?.length) fields[root.charAt(0).toLowerCase() + root.slice(1)] ??= messages[0]
    }
    throw new ApiError(readError(body, response.status), response.status, fields)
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
    clearEndedSession()
  }
}
