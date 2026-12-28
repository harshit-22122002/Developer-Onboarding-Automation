import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { NavLink, useNavigate } from 'react-router-dom'
import { api, errorMessage } from './api'
import { useAuth, useSession } from './auth'
import type { ActivityItem, Role } from './types'

/** Loads a resource and, when an interval is given, keeps it fresh by polling. */
export function useApi<T>(path: string | null, intervalMs = 0) {
  const [state, setState] = useState<{ path: string | null; data: T | null; error: string }>({ path: null, data: null, error: '' })

  const latest = useRef(0)
  const inFlight = useRef(false)

  const reload = useCallback(async () => {
    if (!path) return
    // A poll that starts while the previous request is still running would mark that response stale.
    if (inFlight.current) return
    inFlight.current = true
    // Only the newest request may update the screen; an older one can finish after it.
    const request = ++latest.current
    try {
      const data = await api<T>(path)
      if (request === latest.current) setState({ path, data, error: '' })
    } catch (err) {
      if (request !== latest.current) return
      setState((previous) => ({ path, data: previous.path === path ? previous.data : null, error: errorMessage(err) }))
    } finally {
      inFlight.current = false
    }
  }, [path])

  useEffect(() => {
    reload()
    if (!intervalMs) return undefined
    const timer = setInterval(reload, intervalMs)
    return () => clearInterval(timer)
  }, [reload, intervalMs])

  // Data belonging to a previously selected path is never shown.
  const current = state.path === path
  return { data: current ? state.data : null, error: current ? state.error : '', reload }
}

/** Runs a mutation and keeps its busy, success and error state. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const running = useRef(false)

  /** Resolves to the work's result wrapped in an object, or null when it failed or another change is still running. */
  async function run<T>(work: () => Promise<T>, success: string | ((value: T) => string) = ''): Promise<{ value: T } | null> {
    // A double click arrives before the button is re-rendered as disabled.
    if (running.current) return null
    running.current = true
    setBusy(true)
    setError('')
    setMessage('')
    try {
      const value = await work()
      setMessage(typeof success === 'function' ? success(value) : success)
      return { value }
    } catch (err) {
      setError(errorMessage(err))
      return null
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return { busy, error, message, run }
}

export function send<T = unknown>(path: string, method: 'POST' | 'PUT' | 'DELETE', body?: unknown): Promise<T> {
  return api<T>(path, { method, body: body === undefined ? undefined : JSON.stringify(body) })
}

const NAVIGATION: Record<Role, [path: string, label: string][]> = {
  Admin: [
    ['/admin', 'Dashboard'],
    ['/admin/developers', 'Developers'],
    ['/admin/projects', 'Projects'],
    ['/admin/devices', 'Devices'],
    ['/admin/tasks', 'Execution logs'],
    ['/admin/history', 'History'],
    ['/admin/account', 'Change password'],
  ],
  Developer: [
    ['/developer', 'Dashboard'],
    ['/developer/projects', 'My projects'],
    ['/developer/agent', 'Agent connection'],
    ['/developer/environment', 'Environment scan'],
    ['/developer/plan', 'AI setup plan'],
    ['/developer/progress', 'Execution progress'],
    ['/developer/history', 'History'],
    ['/developer/account', 'Change password'],
  ],
}

interface PageProps {
  title: string
  subtitle?: string
  actions?: ReactNode
  children?: ReactNode
}

export function Page({ title, subtitle, actions, children }: PageProps) {
  const navigate = useNavigate()
  const { logout } = useAuth()
  const session = useSession()
  const links = NAVIGATION[session.role]

  async function signOut() {
    await logout()
    navigate('/')
  }

  return (
    <div className="shell">
      <aside className="sidebar">
        <strong className="brand">Onboarding</strong>
        <nav>
          {links.map(([to, label], index) => (
            <NavLink key={to} to={to} end={index === 0}>{label}</NavLink>
          ))}
        </nav>
        <div className="sidebar-user">
          <span>{session.email}</span>
          <span>{session.role}</span>
          <button type="button" onClick={signOut}>Sign out</button>
        </div>
      </aside>
      <main className="content">
        <header className="page-header">
          <div>
            <h1>{title}</h1>
            {subtitle ? <p className="muted">{subtitle}</p> : null}
          </div>
          <div className="row">{actions}</div>
        </header>
        {children}
      </main>
    </div>
  )
}

export function Panel({ title, actions, children }: { title?: string; actions?: ReactNode; children?: ReactNode }) {
  return (
    <section className="panel">
      {title || actions ? (
        <div className="panel-header">
          <h2>{title}</h2>
          <div className="row">{actions}</div>
        </div>
      ) : null}
      {children}
    </section>
  )
}

export function Messages({ error, message }: { error?: string; message?: string }) {
  return (
    <>
      {error ? <p className="alert error" role="alert">{error}</p> : null}
      {message ? <p className="alert success" role="status">{message}</p> : null}
    </>
  )
}

interface TableProps {
  columns: string[]
  /** Table rows, or null while they are still loading. */
  rows: ReactNode[] | null
  empty?: string
}

export function Table({ columns, rows, empty = 'Nothing to show yet.' }: TableProps) {
  return (
    <div className="table-wrap">
      <table>
        <thead>
          {/* Headings can repeat (blank action columns), so the position is part of the key. */}
          <tr>{columns.map((column, index) => <th key={`${index}-${column}`}>{column}</th>)}</tr>
        </thead>
        <tbody>
          {rows === null ? <tr><td colSpan={columns.length}>Loading...</td></tr> : null}
          {rows?.length === 0 ? <tr><td colSpan={columns.length} className="muted">{empty}</td></tr> : null}
          {rows}
        </tbody>
      </table>
    </div>
  )
}

export function Stats({ items }: { items: [label: string, value: ReactNode][] }) {
  return (
    <section className="kpis">
      {items.map(([label, value]) => (
        <article key={label}><span>{label}</span><b>{value}</b></article>
      ))}
    </section>
  )
}

const TONES: Record<string, string> = {
  Completed: 'good', Installed: 'good', Connected: 'good', Approved: 'info', Running: 'info', InProgress: 'info',
  AwaitingApproval: 'warn', Pending: 'warn', Outdated: 'warn', Skipped: 'neutral', Disconnected: 'neutral',
  Failed: 'bad', Rejected: 'bad', Missing: 'bad', Revoked: 'bad',
}

const LABELS: Record<string, string> = { AwaitingApproval: 'Awaiting approval', InProgress: 'In progress' }

export function Badge({ value }: { value: string }) {
  return <span className={`badge ${TONES[value] || 'neutral'}`}>{LABELS[value] || value}</span>
}

export function Progress({ done, total }: { done: number; total: number }) {
  const percent = total ? Math.round((done / total) * 100) : 0
  return (
    <div className="progress" title={`${done} of ${total} tasks completed`}>
      <div><span style={{ width: `${percent}%` }} /></div>
      <small>{done}/{total}</small>
    </div>
  )
}

export function formatDate(value: string | null | undefined): string {
  return value ? new Date(value).toLocaleString() : '—'
}

export function Activity({ items }: { items: ActivityItem[] | null | undefined }) {
  return (
    <Table
      columns={['When', 'Type', 'Activity', 'Developer']}
      empty="No activity yet."
      rows={items?.map((item, index) => (
        <tr key={`${item.at}-${index}`}>
          <td className="nowrap">{formatDate(item.at)}</td>
          <td>{item.type}</td>
          <td>{item.message}</td>
          <td>{item.developerEmail || '—'}</td>
        </tr>
      )) ?? null}
    />
  )
}
