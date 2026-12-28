import { Component, createContext, useCallback, useContext, useEffect, useId, useRef, useState } from 'react'
import type { ReactNode, SubmitEvent } from 'react'
import { Link } from 'react-router-dom'
import { ApiError, api, errorMessage } from './api'
import { PASSWORD_RULES } from './validation'
import { useSession } from './auth'
import { Icon } from './icons'
import type { IconName } from './icons'
import type { ActivityItem, DeveloperDashboardData, Device } from './types'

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
    window.addEventListener('online', reload)
    const timer = intervalMs ? setInterval(reload, intervalMs) : undefined
    return () => {
      window.removeEventListener('online', reload)
      clearInterval(timer)
    }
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
  const [fields, setFields] = useState<Record<string, string>>({})
  const [status, setStatus] = useState(0)
  const running = useRef(false)

  /** Resolves to the work's result wrapped in an object, or null when it failed or another change is still running. */
  async function run<T>(work: () => Promise<T>, success: string | ((value: T) => string) = ''): Promise<{ value: T } | null> {
    // A double click arrives before the button is re-rendered as disabled.
    if (running.current) return null
    running.current = true
    setBusy(true)
    setError('')
    setFields({})
    setStatus(0)
    setMessage('')
    try {
      const value = await work()
      setMessage(typeof success === 'function' ? success(value) : success)
      return { value }
    } catch (err) {
      setError(errorMessage(err))
      if (err instanceof ApiError) {
        setFields(err.fields)
        setStatus(err.status)
      }
      return null
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const clear = useCallback(() => {
    setError('')
    setFields({})
    setStatus(0)
    setMessage('')
  }, [])

  const succeed = useCallback((text: string) => {
    setError('')
    setFields({})
    setStatus(0)
    setMessage(text)
  }, [])

  return { busy, error, message, fields, status, run, clear, succeed }
}

export type Action = ReturnType<typeof useAction>

export function send<T = unknown>(path: string, method: 'POST' | 'PUT' | 'DELETE', body?: unknown): Promise<T> {
  return api<T>(path, { method, body: body === undefined ? undefined : JSON.stringify(body) })
}

interface PageProps {
  title: string
  subtitle?: string
  actions?: ReactNode
  back?: [path: string, label: string]
  children?: ReactNode
}

export function Page({ title, subtitle, actions, back, children }: PageProps) {
  return (
    <div className="content">
      <header className="page-header">
        <div>
          {back ? <Link className="back-link" to={back[0]}><Icon name="back" small />{back[1]}</Link> : null}
          <h1>{title}</h1>
          {subtitle ? <p>{subtitle}</p> : null}
        </div>
        {actions ? <div className="row">{actions}</div> : null}
      </header>
      {children}
    </div>
  )
}

interface PanelProps {
  title?: string
  subtitle?: ReactNode
  actions?: ReactNode
  /** Removes the padding so a table or list reaches the edges. */
  flush?: boolean
  className?: string
  children?: ReactNode
}

export function Panel({ title, subtitle, actions, flush, className = '', children }: PanelProps) {
  return (
    <section className={`panel${flush ? ' flush' : ''} ${className}`}>
      {title || actions ? (
        <div className="panel-header">
          <div>
            <h2>{title}</h2>
            {subtitle ? <p className="muted small">{subtitle}</p> : null}
          </div>
          {actions ? <div className="row">{actions}</div> : null}
        </div>
      ) : null}
      {children}
    </section>
  )
}

export function Messages({ error, message, onRetry }: { error?: string; message?: string; onRetry?: () => void }) {
  return (
    <>
      {error ? (
        <div className="alert error between" role="alert">
          <span>{error}</span>
          {onRetry ? <button type="button" className="sm" onClick={onRetry}>Try again</button> : null}
        </div>
      ) : null}
      {message ? <Toast key={message} text={message} /> : null}
    </>
  )
}

/** Explains why a computer cannot be scanned or why its last scan should not be used. */
export function ScanNotice({ device }: { device: Device }) {
  if (device.status === 'Revoked') return null
  const text = device.status === 'Disconnected'
    ? `${device.machineName} is offline. Start the Local Agent on it to scan again.`
    : device.scanExpired
      ? 'The last scan request timed out. Check that the Local Agent is running and try again.'
      : device.scanIsStale && !device.scanRequested
        ? 'The last scan is out of date. Scan again before creating a setup plan.'
        : ''
  return text ? <p className="alert warn" role="status">{text}</p> : null
}

export function Warnings({ items, title }: { items?: string[] | null; title?: string }) {
  if (!items?.length) return null
  return (
    <div className="alert warn" role="status">
      <Icon name="alert" small />
      <div>
        {title ? <b>{title}</b> : null}
        {items.map((item) => <p key={item}>{item}</p>)}
      </div>
    </div>
  )
}

/** Keeps one broken page from blanking the whole application. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidCatch(error: unknown) {
    console.error(error)
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <div className="content">
        <section className="panel crash" role="alert">
          <Tile icon="alert" tone="bad" />
          <h1>This page could not be shown</h1>
          <p className="muted">Something unexpected happened. Try again or reload the application.</p>
          <div className="row">
            <button type="button" className="primary" onClick={() => this.setState({ failed: false })}>Try again</button>
            <button type="button" onClick={() => window.location.reload()}>Reload</button>
          </div>
        </section>
      </div>
    )
  }
}

function Toast({ text }: { text: string }) {
  const [visible, setVisible] = useState(true)
  useEffect(() => {
    const timer = setTimeout(() => setVisible(false), 4000)
    return () => clearTimeout(timer)
  }, [])
  return visible ? <div className="toast" role="status"><Icon name="check" small />{text}</div> : null
}

export type Tone = 'good' | 'warn' | 'bad' | 'info' | 'neutral' | ''

export function Tile({ icon, tone = '', small = false }: { icon: IconName; tone?: Tone; small?: boolean }) {
  return <span className={`tile ${tone}${small ? ' sm' : ''}`}><Icon name={icon} small={small} /></span>
}

export function Avatar({ name }: { name: string }) {
  const parts = name.split('@')[0].split(/[\s._-]+/).filter(Boolean)
  const initials = (parts.length > 1 ? parts[0][0] + parts[1][0] : (parts[0] ?? '?').slice(0, 2)).toUpperCase()
  const color = [...name].reduce((sum, char) => sum + char.charCodeAt(0), 0) % 4
  return <span className={`avatar c${color}`} aria-hidden="true">{initials}</span>
}

export function Person({ name, detail }: { name: string; detail?: string }) {
  return (
    <div className="person">
      <Avatar name={name} />
      <div>
        <b className="break">{name}</b>
        {detail ? <span className="muted small break">{detail}</span> : null}
      </div>
    </div>
  )
}

export function IconButton({ icon, label, onClick, danger, disabled }: {
  icon: IconName; label: string; onClick: () => void; danger?: boolean; disabled?: boolean
}) {
  return (
    <button type="button" className={danger ? 'ghost danger' : 'ghost'} title={label} aria-label={label} onClick={onClick} disabled={disabled}>
      <Icon name={icon} small />
    </button>
  )
}

export function Empty({ icon = 'box', children }: { icon?: IconName; children: ReactNode }) {
  return <div className="empty"><Tile icon={icon} tone="neutral" /><div>{children}</div></div>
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
          {rows === null ? <tr><td colSpan={columns.length} className="muted">Loading...</td></tr> : null}
          {rows?.length === 0 ? <tr><td colSpan={columns.length} className="muted">{empty}</td></tr> : null}
          {rows}
        </tbody>
      </table>
    </div>
  )
}

export function Stats({ items }: { items: [label: string, value: ReactNode, icon: IconName, tone?: Tone][] }) {
  return (
    <section className="kpis">
      {items.map(([label, value, icon, tone]) => (
        <article key={label} className="panel kpi">
          <Tile icon={icon} tone={tone} />
          <div><b>{value}</b><span className="muted small">{label}</span></div>
        </article>
      ))}
    </section>
  )
}

const TONES: Record<string, Tone> = {
  Completed: 'good', Installed: 'good', Connected: 'good', Active: 'good', Approved: 'info', Running: 'info', InProgress: 'info',
  AwaitingApproval: 'warn', Pending: 'warn', Outdated: 'warn', Unknown: 'warn', Skipped: 'neutral', Disconnected: 'neutral', Inactive: 'neutral',
  Failed: 'bad', Rejected: 'bad', Missing: 'bad', Revoked: 'bad', Sent: 'good', Previewed: 'info',
}

const LABELS: Record<string, string> = {
  AwaitingApproval: 'Awaiting approval', InProgress: 'In progress', Unknown: 'Could not check', Connected: 'Online', Disconnected: 'Offline', Revoked: 'Disconnected',
}

export function toneOf(value: string): Tone {
  return TONES[value] || 'neutral'
}

export function labelOf(value: string): string {
  return LABELS[value] || value
}

export function Badge({ value }: { value: string }) {
  return <span className={`badge ${toneOf(value)}`}>{labelOf(value)}</span>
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

export function timeAgo(value: string | null | undefined): string {
  if (!value) return 'Never'
  const seconds = Math.round((Date.now() - new Date(value).getTime()) / 1000)
  if (seconds < 45) return 'Just now'
  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `${minutes} min ago`
  const hours = Math.round(minutes / 60)
  if (hours < 24) return `${hours} hr ago`
  const days = Math.round(hours / 24)
  if (days < 7) return days === 1 ? 'Yesterday' : `${days} days ago`
  return new Date(value).toLocaleDateString()
}

export function When({ value }: { value: string | null | undefined }) {
  return <time className="muted small nowrap" dateTime={value ?? undefined} title={formatDate(value)}>{timeAgo(value)}</time>
}

export function plural(count: number, word: string): string {
  return `${count} ${word}${count === 1 ? '' : 's'}`
}

function activityLook(item: ActivityItem): [IconName, Tone] {
  switch (item.type) {
    case 'Device': return ['computer', '']
    case 'Scan': return ['scan', 'info']
    case 'Plan': return ['spark', '']
    case 'Approval': return ['shield', item.result === 'Rejected' ? 'bad' : 'info']
    case 'Execution': {
      const result = item.result ?? ''
      return [result === 'Completed' ? 'check' : result === 'Failed' ? 'alert' : 'clock', toneOf(result)]
    }
    default: return ['clock', 'neutral']
  }
}

export function Activity({ items, showDeveloper = true }: { items: ActivityItem[] | null | undefined; showDeveloper?: boolean }) {
  const base = useSession().role === 'Admin' ? '/admin' : '/developer'
  if (!items) return <p className="muted">Loading...</p>
  if (items.length === 0) return <p className="muted">No activity yet.</p>
  return (
    <ul className="timeline">
      {items.map((item, index) => {
        const [icon, tone] = activityLook(item)
        return (
          <li key={`${item.at}-${index}`}>
            <Tile icon={icon} tone={tone} small />
            <div>
              {item.taskId ? <Link to={`${base}/tasks/${item.taskId}`}>{item.message}</Link> : <b>{item.message}</b>}
              <div className="muted small">{showDeveloper && item.developerEmail ? `${item.type} · ${item.developerEmail}` : item.type}</div>
            </div>
            <When value={item.at} />
          </li>
        )
      })}
    </ul>
  )
}

export function Pills<T extends string>({ label, options, value, onChange }: {
  label: string; options: [value: T, text: string][]; value: T; onChange: (value: T) => void
}) {
  return (
    <div className="pills" role="group" aria-label={label}>
      {options.map(([option, text]) => (
        <button key={option} type="button" aria-pressed={option === value} onClick={() => onChange(option)}>{text}</button>
      ))}
    </div>
  )
}

interface DrawerProps {
  title: string
  submitLabel: string
  action: Action
  onClose: () => void
  onSubmit: () => void
  /** Hides the banner when the error is shown beside its field. */
  hideError?: boolean
  onReload?: () => void
  wide?: boolean
  /** Shows content only, with a single Close button. */
  readOnly?: boolean
  children: ReactNode
}

/** A side panel holding one form. */
export function Drawer({ title, submitLabel, action, onClose, onSubmit, hideError, onReload, wide, readOnly, children }: DrawerProps) {
  const titleId = useId()
  const form = useRef<HTMLFormElement>(null)
  const close = useRef(onClose)
  useEffect(() => { close.current = onClose })

  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null
    const target = form.current?.querySelector<HTMLElement>('.drawer-body input:not(:disabled), .drawer-body select:not(:disabled), .drawer-body textarea')
      ?? form.current?.querySelector<HTMLElement>('header button')
    target?.focus()
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close.current()
      if (event.key === 'Tab' && form.current) {
        const focusable = [...form.current.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), a[href]')]
        const first = focusable[0]
        const last = focusable[focusable.length - 1]
        if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus() }
        else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus() }
      }
    }
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      previous?.focus()
    }
  }, [])

  function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!action.busy) onSubmit()
  }

  return (
    <div className="overlay" onMouseDown={(event) => { if (event.target === event.currentTarget && !action.busy) onClose() }}>
      <form ref={form} className={wide ? 'drawer wide' : 'drawer'} role="dialog" aria-modal="true" aria-labelledby={titleId} onSubmit={submit} noValidate>
        <header>
          <h2 id={titleId}>{title}</h2>
          <IconButton icon="close" label="Close" onClick={onClose} />
        </header>
        <div className="drawer-body">
          {action.error && !hideError ? (
            <div className="alert error between" role="alert">
              <span>{action.error}</span>
              {onReload && action.status === 409 ? <button type="button" className="sm" onClick={onReload}>Reload</button> : null}
            </div>
          ) : null}
          {children}
        </div>
        <footer>
          <button type="button" onClick={onClose}>{readOnly ? 'Close' : 'Cancel'}</button>
          {readOnly ? null : <button type="submit" className="primary" disabled={action.busy}>{action.busy ? 'Saving...' : submitLabel}</button>}
        </footer>
      </form>
    </div>
  )
}

export function AiCard({ title, source, children }: { title: string; source?: string | null; children: ReactNode }) {
  return (
    <section className="ai">
      <Tile icon="spark" />
      <div className="grow">
        <div className="between">
          <h2>{title}</h2>
          {source ? <span className="chip">{source}</span> : null}
        </div>
        {children}
      </div>
    </section>
  )
}

export function PasswordRules({ password }: { password: string }) {
  return (
    <ul className="rules" aria-label="Password requirements">
      {PASSWORD_RULES.map(([label, test]) => {
        const met = test(password)
        return <li key={label} className={met ? 'met' : ''}><Icon name={met ? 'check' : 'close'} small />{label}</li>
      })}
    </ul>
  )
}

const JOURNEY: [path: string, title: string, detail: string][] = [
  ['/developer/agent', 'Connect computer', 'Pair the Local Agent'],
  ['/developer/environment', 'Check environment', 'Scan and analyse'],
  ['/developer/plan', 'Approve setup plan', 'Choose what runs'],
  ['/developer/progress', 'Finish setup', 'Track installation'],
]

/** Dashboard figures plus whether any computer is paired, including one that is offline right now. */
export type DeveloperProgress = DeveloperDashboardData & { hasComputer: boolean }

export function withComputer(summary: DeveloperDashboardData, devices: Device[] | null): DeveloperProgress {
  const paired = devices?.some((device) => device.status !== 'Revoked') ?? false
  return { ...summary, hasComputer: summary.connectedDevices > 0 || paired }
}

export const DeveloperSummary = createContext<DeveloperProgress | null>(null)

/** Index of the onboarding step a developer should do next, or 4 once onboarding is complete. */
export function journeyStep(summary: DeveloperProgress): number {
  if (summary.assignedProjects === 0) return 0
  if (summary.onboardingStatus === 'Completed') return 4
  if (!summary.hasComputer) return 0
  if (summary.totalTasks === 0 || summary.outdatedPlans > 0) return 1
  if (summary.awaitingApproval > 0) return 2
  return 3
}

/** The four onboarding steps. `current` is the highlighted step; finished steps come from the developer's progress. */
export function Journey({ current, summary }: { current: number; summary?: DeveloperProgress }) {
  const shared = useContext(DeveloperSummary)
  const progress = summary ?? shared
  const reached = progress ? journeyStep(progress) : 0
  return (
    <ol className="panel steps" aria-label="Onboarding steps">
      {JOURNEY.map(([to, title, detail], index) => (
        <li key={to} className={index === current ? 'now' : index < reached ? 'done' : ''}>
          <Link to={to} aria-current={index === current ? 'step' : undefined}>
            <span className="dot">{index < reached && index !== current ? <Icon name="check" small /> : index + 1}</span>
            <span><b>{title}</b><span className="muted small">{detail}</span></span>
          </Link>
        </li>
      ))}
    </ol>
  )
}
