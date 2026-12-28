import {
  clearEndedSession,
  clearSession,
  getSession,
  getSessionMarker,
  saveEndedSession,
  saveSession,
  startNewSession,
} from './session'
import type { CurrentUser, RegisterPayload, Session } from './types'

const REQUEST_TIMEOUT_MS = 90_000
const SIGN_IN_PATHS = ['/api/auth/login', '/api/auth/register']
const SIGN_OUT_PATH = '/api/auth/logout'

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

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

function readError(data: ErrorBody, status: number): string {
  if (status >= 500 && data?.traceId)
    return `${data.message || 'Something went wrong on the server. Try again.'} Reference: ${data.traceId}`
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

function readFieldErrors(data: ErrorBody): Record<string, string> {
  const fields: Record<string, string> = {}
  for (const [name, messages] of Object.entries(data.errors ?? {})) {
    // Nested errors such as "variables[0].name" belong to their top-level field.
    const root = name.split(/[.[]/)[0]
    if (messages?.length) fields[root.charAt(0).toLowerCase() + root.slice(1)] ??= messages[0]
  }
  return fields
}

async function request(path: string, options: RequestInit): Promise<Response> {
  const headers = new Headers(options.headers)
  if (!headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
  headers.set('X-Dashboard-Session', '1')
  try {
    return await fetch(path, {
      ...options,
      headers,
      credentials: 'same-origin',
      signal: options.signal ?? AbortSignal.timeout(REQUEST_TIMEOUT_MS),
    })
  } catch (err) {
    if (err instanceof DOMException && err.name === 'TimeoutError') {
      throw new ApiError('The server took too long to respond. Try again.', 0)
    }
    throw new ApiError(CONNECTION_ERROR, 0)
  }
}

function endSession(path: string, body: ErrorBody, marker: string | null): never {
  const message =
    body.message && body.message !== 'Authentication is required.'
      ? body.message
      : 'Your session has expired. Sign in again.'
  // A request sent for an older session must not end the session that replaced it.
  if (marker && getSessionMarker() !== marker) throw new ApiError(message, 401)
  const signingOut = path === SIGN_OUT_PATH
  if (marker && !signingOut) {
    saveEndedSession({
      message,
      path: window.location.pathname + window.location.search,
      userId: getSession()?.userId ?? null,
    })
  }
  clearSession()
  if (!signingOut && !window.location.pathname.startsWith('/register')) window.location.assign('/')
  throw new ApiError(message, 401)
}

export async function api<T = unknown>(path: string, options: RequestInit = {}): Promise<T> {
  const marker = getSessionMarker()
  const response = await request(path, options)
  const data: unknown = await response.json().catch(() => ({}))
  const body = (data ?? {}) as ErrorBody

  if (response.status === 401 && !SIGN_IN_PATHS.includes(path)) endSession(path, body, marker)
  if (!response.ok) throw new ApiError(readError(body, response.status), response.status, readFieldErrors(body))
  return data as T
}

/** Saves a file the API serves to signed-in users. */
export async function download(path: string, fileName: string): Promise<void> {
  const marker = getSessionMarker()
  const response = await request(path, { signal: AbortSignal.timeout(10 * 60_000) })
  if (!response.ok) {
    const body = ((await response.json().catch(() => ({}))) ?? {}) as ErrorBody
    if (response.status === 401) endSession(path, body, marker)
    throw new ApiError(readError(body, response.status), response.status)
  }
  const url = URL.createObjectURL(await response.blob())
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  link.click()
  setTimeout(() => URL.revokeObjectURL(url), 60_000)
}

export function send<T = unknown>(path: string, method: 'POST' | 'PUT' | 'DELETE', body?: unknown): Promise<T> {
  return api<T>(path, { method, body: body === undefined ? undefined : JSON.stringify(body) })
}

async function startSession(path: string, credentials: unknown): Promise<Session> {
  const session = await send<Session>(path, 'POST', credentials)
  if (!session.verificationRequired) startNewSession(session)
  return session
}

export function login(email: string, password: string): Promise<Session> {
  return startSession('/api/auth/login', { email, password })
}

export function registerDeveloper(payload: RegisterPayload): Promise<Session> {
  return startSession('/api/auth/register', payload)
}

export async function fetchCurrentUser(): Promise<Session> {
  const user = await api<CurrentUser>('/api/auth/me')
  saveSession(user)
  return user
}

export async function logout(): Promise<void> {
  try {
    if (getSessionMarker()) await send(SIGN_OUT_PATH, 'POST')
  } catch {
    // Signing out of this browser works even when the server cannot be reached.
  } finally {
    clearSession()
    clearEndedSession()
  }
}
