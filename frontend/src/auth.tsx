import { createContext, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router-dom'
import { TOKEN_KEY, fetchCurrentUser, getSession, getToken, login as loginRequest, logout as logoutRequest, registerDeveloper } from './api'
import type { RegisterPayload, Role, Session } from './types'

interface AuthContextValue {
  session: Session | null
  ready: boolean
  login: (email: string, password: string) => Promise<Session>
  register: (payload: RegisterPayload) => Promise<Session>
  logout: () => Promise<void>
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(() => getSession())
  const [ready, setReady] = useState(false)

  useEffect(() => {
    let cancelled = false

    async function restoreSession() {
      if (!getToken()) {
        if (!cancelled) {
          setSession(null)
          setReady(true)
        }
        return
      }

      try {
        const currentUser = await fetchCurrentUser()
        if (!cancelled) {
          setSession(currentUser)
        }
      } catch {
        // A rejected token has been cleared by now. Any other failure (API restarting) keeps the sign-in.
        if (!cancelled) {
          setSession(getToken() ? getSession() : null)
        }
      } finally {
        if (!cancelled) {
          setReady(true)
        }
      }
    }

    restoreSession()
    return () => {
      cancelled = true
    }
  }, [])

  // Signing in or out in another tab changes the token this tab sends, so the screen must follow.
  useEffect(() => {
    function follow(event: StorageEvent) {
      if (event.key === TOKEN_KEY || event.key === null) window.location.reload()
    }

    window.addEventListener('storage', follow)
    return () => window.removeEventListener('storage', follow)
  }, [])

  const value = useMemo<AuthContextValue>(() => ({
    session,
    ready,
    async login(email, password) {
      const nextSession = await loginRequest(email, password)
      setSession(nextSession)
      return nextSession
    },
    async register(payload) {
      const nextSession = await registerDeveloper(payload)
      setSession(nextSession)
      return nextSession
    },
    async logout() {
      try {
        await logoutRequest()
      } finally {
        setSession(null)
      }
    },
  }), [session, ready])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext)
  if (!context) {
    throw new Error('useAuth must be used within AuthProvider.')
  }
  return context
}

/** For screens rendered inside RequireAuth, where a session always exists. */
export function useSession(): Session {
  const { session } = useAuth()
  if (!session) {
    throw new Error('useSession must be used within RequireAuth.')
  }
  return session
}

function homePath(role: Role): string {
  return role === 'Admin' ? '/admin' : '/developer'
}

export function RequireAuth({ role, children }: { role?: Role; children: ReactNode }) {
  const { session, ready } = useAuth()
  const location = useLocation()

  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (!session) {
    return <Navigate to="/" replace state={{ from: location.pathname }} />
  }
  if (role && session.role !== role) {
    return <Navigate to={homePath(session.role)} replace />
  }
  return children
}

export function RedirectIfAuthenticated({ children }: { children: ReactNode }) {
  const { session, ready } = useAuth()
  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (session) {
    return <Navigate to={homePath(session.role)} replace />
  }
  return children
}
