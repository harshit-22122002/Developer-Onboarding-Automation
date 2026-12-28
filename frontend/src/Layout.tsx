import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { errorMessage } from './api'
import { useAuth, useSession } from './auth'
import { Icon } from './icons'
import type { IconName } from './icons'
import type { AdminDashboardData, DeveloperDashboardData, Device, Project, Role, Task } from './types'
import { Avatar, ErrorBoundary } from './ui'
import { DeveloperSummary, withComputer } from './onboarding'
import { useApi } from './hooks'

type NavItem = [path: string, label: string, icon: IconName]

const NAVIGATION: Record<Role, [group: string, items: NavItem[]][]> = {
  Admin: [
    [
      'Overview',
      [
        ['/admin', 'Dashboard', 'home'],
        ['/admin/monitoring', 'Monitoring', 'scan'],
      ],
    ],
    [
      'Manage',
      [
        ['/admin/projects', 'Projects', 'folder'],
        ['/admin/templates', 'Templates', 'copy'],
        ['/admin/developers', 'Developers', 'users'],
        ['/admin/devices', 'Devices', 'computer'],
      ],
    ],
    [
      'Activity',
      [
        ['/admin/tasks', 'Tasks', 'list'],
        ['/admin/history', 'History', 'clock'],
        ['/admin/audit', 'Audit log', 'shield'],
        ['/admin/emails', 'Emails', 'mail'],
      ],
    ],
  ],
  Developer: [
    [
      'Onboarding',
      [
        ['/developer', 'Home', 'home'],
        ['/developer/agent', 'Computer', 'computer'],
        ['/developer/environment', 'Environment', 'scan'],
        ['/developer/plan', 'Setup plan', 'spark'],
        ['/developer/progress', 'Progress', 'play'],
      ],
    ],
    [
      'Workspace',
      [
        ['/developer/projects', 'My projects', 'folder'],
        ['/developer/history', 'History', 'clock'],
      ],
    ],
  ],
}

export function Brand() {
  return (
    <div className="brand">
      <span className="logo">
        <Icon name="spark" />
      </span>
      <span>
        Onboarding<small>Developer setup automation</small>
      </span>
    </div>
  )
}

export default function Layout({ children }: { children?: ReactNode }) {
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const { logout } = useAuth()
  const session = useSession()
  // Remembering the page the menu was opened on closes it after navigating.
  const [menuPath, setMenuPath] = useState<string | null>(null)
  const [signOutError, setSignOutError] = useState('')
  const menuOpen = menuPath === pathname
  const setMenuOpen = (open: boolean) => setMenuPath(open ? pathname : null)
  const isAdmin = session.role === 'Admin'
  const base = isAdmin ? '/admin' : '/developer'
  const summary = useApi<AdminDashboardData | DeveloperDashboardData>(
    `/api/dashboard/${isAdmin ? 'admin' : 'developer'}`,
    30000,
  )
  const devices = useApi<Device[]>(isAdmin ? null : '/api/agent/devices', 30000)
  const developerSummary =
    summary.data && 'awaitingApproval' in summary.data ? withComputer(summary.data, devices.data) : null
  const groups = NAVIGATION[session.role]

  const refreshSummary = summary.reload
  const refreshDevices = devices.reload
  useEffect(() => {
    window.scrollTo(0, 0)
    refreshSummary()
    refreshDevices()
  }, [pathname, refreshSummary, refreshDevices])

  const counts: Record<string, number> = {
    '/admin/tasks': summary.data?.failedTasks ?? 0,
    '/developer/plan': developerSummary?.awaitingApproval ?? 0,
  }
  const section = pathname.startsWith('/developer/tasks/') ? '/developer/progress' : pathname
  const current = groups
    .flatMap(([, items]) => items)
    .filter(([to]) => section === to || section.startsWith(`${to}/`))
    .sort((a, b) => b[0].length - a[0].length)[0]

  async function signOut() {
    setSignOutError('')
    try {
      await logout()
      navigate('/', { replace: true })
    } catch (error) {
      setSignOutError(errorMessage(error))
    }
  }

  return (
    <div className="shell">
      <aside className={menuOpen ? 'sidebar open' : 'sidebar'}>
        <Brand />
        {groups.map(([group, items]) => (
          <div className="nav-group" key={group}>
            <span className="nav-label">{group}</span>
            <nav aria-label={group}>
              {items.map(([to, label, icon]) => (
                <NavLink key={to} to={to} end={to === base} className={current?.[0] === to ? 'active' : ''}>
                  <Icon name={icon} />
                  {label}
                  {counts[to] ? <span className="nav-count">{counts[to]}</span> : null}
                </NavLink>
              ))}
            </nav>
          </div>
        ))}
        <div className="sidebar-user">
          <Avatar name={session.email} />
          <Link className="who" to={`${base}/account`} title="Account settings">
            <span>{session.email}</span>
            <small>{isAdmin ? 'Administrator' : 'Developer'}</small>
          </Link>
          <button type="button" onClick={signOut} title="Sign out" aria-label="Sign out">
            <Icon name="signOut" />
          </button>
        </div>
      </aside>
      <div className="main">
        <div className="topbar">
          <button
            type="button"
            className="ghost menu-toggle"
            aria-label="Menu"
            aria-expanded={menuOpen}
            onClick={() => setMenuOpen(!menuOpen)}
          >
            <Icon name="menu" />
          </button>
          <span className="crumb">
            {session.role} / <b>{current?.[1] ?? (children ? 'Not found' : 'Account')}</b>
          </span>
          <Search isAdmin={isAdmin} />
        </div>
        <main onClick={() => setMenuOpen(false)}>
          {signOutError ? (
            <p className="alert error" role="alert">
              {signOutError}
            </p>
          ) : null}
          <DeveloperSummary.Provider value={developerSummary}>
            <ErrorBoundary key={pathname}>{children ?? <Outlet />}</ErrorBoundary>
          </DeveloperSummary.Provider>
        </main>
      </div>
    </div>
  )
}

function Search({ isAdmin }: { isAdmin: boolean }) {
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const box = useRef<HTMLDivElement>(null)
  const term = query.trim().toLowerCase()
  const projects = useApi<Project[]>(open ? '/api/projects' : null)
  const tasks = useApi<Task[]>(open ? '/api/tasks' : null)

  const results = term
    ? [
        ...(projects.data ?? [])
          .filter((item) => item.name.toLowerCase().includes(term))
          .map((item) => ({
            to: isAdmin ? `/admin/projects/${item.projectId}` : '/developer/projects',
            key: `p${item.projectId}`,
            title: item.name,
            detail: 'Project',
          })),
        ...(tasks.data ?? [])
          .filter((item) => item.title.toLowerCase().includes(term))
          .map((item) => ({
            to: `${isAdmin ? '/admin' : '/developer'}/tasks/${item.taskId}`,
            key: `t${item.taskId}`,
            title: item.title,
            detail: `Task · ${item.projectName}`,
          })),
      ].slice(0, 8)
    : []

  function reset() {
    setQuery('')
    setOpen(false)
  }

  return (
    <div
      className="search"
      ref={box}
      onBlur={(event) => {
        if (!box.current?.contains(event.relatedTarget)) setOpen(false)
      }}
    >
      <Icon name="search" small />
      <input
        type="search"
        aria-label="Search projects and tasks"
        placeholder="Search projects, tasks..."
        value={query}
        maxLength={100}
        onFocus={() => setOpen(true)}
        onChange={(event) => {
          setQuery(event.target.value)
          setOpen(true)
        }}
        onKeyDown={(event) => {
          if (event.key === 'Escape') reset()
        }}
      />
      {open && term ? (
        <div className="search-results" onMouseDown={(event) => event.preventDefault()}>
          {results.map((item) => (
            <Link key={item.key} to={item.to} onClick={reset}>
              {item.title}
              <small>{item.detail}</small>
            </Link>
          ))}
          {results.length === 0 ? (
            <p className="muted">
              {projects.error || tasks.error || (projects.data && tasks.data ? 'No matches.' : 'Searching...')}
            </p>
          ) : null}
        </div>
      ) : null}
    </div>
  )
}
