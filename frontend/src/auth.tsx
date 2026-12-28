import { createContext, useContext, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router-dom'
import { fetchCurrentUser, login as loginRequest, logout as logoutRequest, registerDeveloper } from './api'
import {
  PASSWORD_CHANGE_PATH,
  SESSION_MARKER_KEY,
  clearEndedSession,
  clearSession,
  getSession,
  getSessionMarker,
  homePath,
  landingPath,
  startNewSession,
} from './session'
import type { RegisterPayload, Role, Session } from './types'

interface AuthContextValue {
  session: Session | null
  ready: boolean
  login: (email: string, password: string) => Promise<Session>
  register: (payload: RegisterPayload) => Promise<Session>
  logout: () => Promise<void>
  replaceSession: (session: Session) => void
  signedOut: boolean
}

const AuthContext = createContext<AuthContextValue | null>(null)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(() => getSession())
  const [ready, setReady] = useState(false)
  const [signedOut, setSignedOut] = useState(false)

  useEffect(() => {
    let cancelled = false

    async function restoreSession() {
      if (!getSessionMarker()) {
        clearSession()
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
          setSession(getSession())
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

  // Signing in or out in another tab changes the shared session cookie, so the screen must follow.
  useEffect(() => {
    function follow(event: StorageEvent) {
      if (event.key === SESSION_MARKER_KEY || event.key === null) window.location.reload()
    }

    window.addEventListener('storage', follow)
    return () => window.removeEventListener('storage', follow)
  }, [])

  const value = useMemo<AuthContextValue>(
    () => ({
      session,
      ready,
      signedOut,
      async login(email, password) {
        const nextSession = await loginRequest(email, password)
        setSignedOut(false)
        setSession(nextSession)
        return nextSession
      },
      async register(payload) {
        const nextSession = await registerDeveloper(payload)
        if (!nextSession.verificationRequired) {
          setSignedOut(false)
          setSession(nextSession)
        }
        return nextSession
      },
      async logout() {
        try {
          await logoutRequest()
        } finally {
          setSignedOut(true)
          setSession(null)
        }
      },
      replaceSession(nextSession) {
        startNewSession(nextSession)
        setSession(nextSession)
      },
    }),
    [session, ready, signedOut],
  )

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

export function RequireAuth({
  role,
  allowPasswordChange = false,
  children,
}: {
  role?: Role
  allowPasswordChange?: boolean
  children: ReactNode
}) {
  const { session, ready, signedOut } = useAuth()
  const location = useLocation()

  useEffect(() => {
    if (session) clearEndedSession()
  }, [session])

  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (!session) {
    return <Navigate to="/" replace state={signedOut ? undefined : { from: location.pathname + location.search }} />
  }
  if (session.mustChangePassword && !allowPasswordChange) {
    return <Navigate to={PASSWORD_CHANGE_PATH} replace />
  }
  if (role && session.role !== role) {
    return <Navigate to={homePath(session.role)} replace />
  }
  return children
}

export function RedirectIfAuthenticated({ children }: { children: ReactNode }) {
  const { session, ready } = useAuth()
  const from = (useLocation().state as { from?: string } | null)?.from
  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (session) {
    return <Navigate to={landingPath(session, from)} replace />
  }
  return children
}
