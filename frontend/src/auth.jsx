import { createContext, useContext, useEffect, useMemo, useState } from 'react'
import { Navigate, useLocation } from 'react-router-dom'
import { fetchCurrentUser, getSession, getToken, login as loginRequest, logout as logoutRequest, registerDeveloper } from './api'

const AuthContext = createContext(null)

export function AuthProvider({ children }) {
  const [session, setSession] = useState(() => getSession())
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
        if (!cancelled) {
          setSession(null)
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

  const value = useMemo(() => ({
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
      await logoutRequest()
      setSession(null)
    },
  }), [session, ready])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) {
    throw new Error('useAuth must be used within AuthProvider.')
  }
  return context
}

export function RequireAuth({ role, children }) {
  const { session, ready } = useAuth()
  const location = useLocation()

  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (!session) {
    return <Navigate to="/" replace state={{ from: location.pathname }} />
  }
  if (role && session.role !== role) {
    return <Navigate to={session.role === 'Admin' ? '/admin' : '/developer'} replace />
  }
  return children
}

export function RedirectIfAuthenticated({ children }) {
  const { session, ready } = useAuth()
  if (!ready) {
    return <p className="status">Checking your session...</p>
  }
  if (session) {
    return <Navigate to={session.role === 'Admin' ? '/admin' : '/developer'} replace />
  }
  return children
}
