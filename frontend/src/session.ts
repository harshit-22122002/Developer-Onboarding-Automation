import type { Role, Session } from './types'

/** Changes whenever a session starts or ends, so other tabs can follow. */
export const SESSION_MARKER_KEY = 'doa.sessionMarker'
const LEGACY_TOKEN_KEY = 'doa.token'
const SESSION_KEY = 'doa.session'
const ENDED_KEY = 'doa.sessionEnded'
export const PASSWORD_CHANGE_PATH = '/change-password'

export interface EndedSession {
  message: string
  path: string
  userId: number | null
}

export function getSessionMarker(): string | null {
  return localStorage.getItem(SESSION_MARKER_KEY)
}

export function getSession(): Session | null {
  const raw = localStorage.getItem(SESSION_KEY)
  if (!raw || !getSessionMarker()) return null
  try {
    const session = JSON.parse(raw) as Session | null
    return session && (session.role === 'Admin' || session.role === 'Developer') ? session : null
  } catch {
    return null
  }
}

export function saveSession(session: Session): void {
  const { email, role, userId, developerId, mustChangePassword } = session
  localStorage.setItem(SESSION_KEY, JSON.stringify({ email, role, userId, developerId, mustChangePassword }))
}

export function startNewSession(session: Session): void {
  localStorage.removeItem(LEGACY_TOKEN_KEY)
  saveSession(session)
  localStorage.setItem(SESSION_MARKER_KEY, `${Date.now()}-${Math.random().toString(36).slice(2)}`)
}

export function clearSession(): void {
  localStorage.removeItem(LEGACY_TOKEN_KEY)
  localStorage.removeItem(SESSION_MARKER_KEY)
  localStorage.removeItem(SESSION_KEY)
}

export function endedSession(): EndedSession | null {
  try {
    return JSON.parse(sessionStorage.getItem(ENDED_KEY) ?? 'null') as EndedSession | null
  } catch {
    return null
  }
}

export function saveEndedSession(ended: EndedSession): void {
  sessionStorage.setItem(ENDED_KEY, JSON.stringify(ended))
}

export function clearEndedSession(): void {
  sessionStorage.removeItem(ENDED_KEY)
}

export function homePath(role: Role): string {
  return role === 'Admin' ? '/admin' : '/developer'
}

/** The page the user was on before signing in, when it belongs to their role. */
export function landingPath(session: Session, from?: string): string {
  if (session.mustChangePassword) return PASSWORD_CHANGE_PATH
  const home = homePath(session.role)
  const ended = endedSession()
  const target = ended && ended.userId === session.userId ? ended.path : from
  return target && (target === home || target.startsWith(`${home}/`) || target.startsWith(`${home}?`)) ? target : home
}
