import type { Role, Session } from './types'

export const TOKEN_KEY = 'doa.token'
const SESSION_KEY = 'doa.session'
const ENDED_KEY = 'doa.sessionEnded'

export interface EndedSession {
  message: string
  path: string
  userId: number | null
}

export function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY)
}

export function getSession(): Session | null {
  const raw = localStorage.getItem(SESSION_KEY)
  if (!raw) return null
  try {
    const session = JSON.parse(raw) as Session | null
    return session && typeof session.token === 'string' && (session.role === 'Admin' || session.role === 'Developer')
      ? session
      : null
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
  const home = homePath(session.role)
  const ended = endedSession()
  const target = ended && ended.userId === session.userId ? ended.path : from
  return target && (target === home || target.startsWith(`${home}/`) || target.startsWith(`${home}?`)) ? target : home
}
