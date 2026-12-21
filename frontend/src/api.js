const TOKEN_KEY = 'doa.token'
const SESSION_KEY = 'doa.session'

export function getToken() {
  return localStorage.getItem(TOKEN_KEY)
}

export function getSession() {
  const raw = localStorage.getItem(SESSION_KEY)
  return raw ? JSON.parse(raw) : null
}

export function saveSession(session) {
  localStorage.setItem(TOKEN_KEY, session.token)
  localStorage.setItem(SESSION_KEY, JSON.stringify(session))
}

export function clearSession() {
  localStorage.removeItem(TOKEN_KEY)
  localStorage.removeItem(SESSION_KEY)
}

function readError(data, fallback) {
  if (data?.message) {
    return data.message
  }
  if (data?.errors) {
    return Object.values(data.errors).flat().join(' ')
  }
  return data?.title || fallback
}

export async function api(path, options = {}) {
  const token = getToken()
  const headers = {
    'Content-Type': 'application/json',
    ...(options.headers || {}),
  }
  if (token) {
    headers.Authorization = `Bearer ${token}`
  }

  const response = await fetch(path, { ...options, headers })
  const data = await response.json().catch(() => ({}))

  if (response.status === 401 && path !== '/api/auth/login' && path !== '/api/auth/register') {
    clearSession()
    if (!window.location.pathname.startsWith('/register')) {
      window.location.assign('/')
    }
    throw new Error(readError(data, 'Authentication is required.'))
  }

  if (!response.ok) {
    throw new Error(readError(data, response.status === 403 ? 'You do not have permission to perform this action.' : 'Request failed.'))
  }
  return data
}

export async function login(email, password) {
  const session = await api('/api/auth/login', {
    method: 'POST',
    body: JSON.stringify({ email, password }),
  })
  saveSession(session)
  return session
}

export async function registerDeveloper(payload) {
  const session = await api('/api/auth/register', {
    method: 'POST',
    body: JSON.stringify(payload),
  })
  saveSession(session)
  return session
}

export async function fetchCurrentUser() {
  const user = await api('/api/auth/me')
  const token = getToken()
  const session = { ...user, token }
  saveSession(session)
  return session
}

export async function logout() {
  try {
    if (getToken()) {
      await api('/api/auth/logout', { method: 'POST' })
    }
  } finally {
    clearSession()
  }
}
