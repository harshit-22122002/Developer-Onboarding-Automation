import type { ComponentType } from 'react'
import { Route, Routes } from 'react-router-dom'
import { RedirectIfAuthenticated, RequireAuth } from './auth'
import Layout from './Layout'
import {
  AcceptInvitationPage,
  ForgotPasswordPage,
  RequiredPasswordChangePage,
  ResetPasswordPage,
  VerifyEmailPage,
} from './pages/AccountLinkPages'
import AccountPage from './pages/AccountPage'
import { PASSWORD_CHANGE_PATH } from './session'
import AdminDashboard from './pages/AdminDashboard'
import AuditPage from './pages/AuditPage'
import DeveloperDashboard from './pages/DeveloperDashboard'
import DevelopersPage from './pages/DevelopersPage'
import DevicesPage from './pages/DevicesPage'
import EmailsPage from './pages/EmailsPage'
import EnvironmentPage from './pages/EnvironmentPage'
import HistoryPage from './pages/HistoryPage'
import LoginPage from './pages/LoginPage'
import MonitoringPage from './pages/MonitoringPage'
import MyProjectsPage from './pages/MyProjectsPage'
import NotFoundPage from './pages/NotFoundPage'
import ProjectDetailPage from './pages/ProjectDetailPage'
import ProjectsPage from './pages/ProjectsPage'
import RegisterPage from './pages/RegisterPage'
import SetupPlanPage from './pages/SetupPlanPage'
import TaskDetailPage from './pages/TaskDetailPage'
import TasksPage from './pages/TasksPage'
import TemplatesPage from './pages/TemplatesPage'
import type { Role } from './types'
import './App.css'

type RouteEntry = [path: string, component: ComponentType]

const PUBLIC_ROUTES: RouteEntry[] = [
  ['/', LoginPage],
  ['/register', RegisterPage],
  ['/forgot-password', ForgotPasswordPage],
]

/** Links from emails open even while someone is signed in. */
const LINK_ROUTES: RouteEntry[] = [
  ['/reset-password', ResetPasswordPage],
  ['/accept-invitation', AcceptInvitationPage],
  ['/verify-email', VerifyEmailPage],
]

const ROLE_ROUTES: Record<Role, RouteEntry[]> = {
  Admin: [
    ['/admin', AdminDashboard],
    ['/admin/monitoring', MonitoringPage],
    ['/admin/developers', DevelopersPage],
    ['/admin/projects', ProjectsPage],
    ['/admin/projects/:id', ProjectDetailPage],
    ['/admin/templates', TemplatesPage],
    ['/admin/devices', DevicesPage],
    ['/admin/tasks', TasksPage],
    ['/admin/tasks/:id', TaskDetailPage],
    ['/admin/history', HistoryPage],
    ['/admin/audit', AuditPage],
    ['/admin/emails', EmailsPage],
    ['/admin/account', AccountPage],
  ],
  Developer: [
    ['/developer', DeveloperDashboard],
    ['/developer/projects', MyProjectsPage],
    ['/developer/agent', DevicesPage],
    ['/developer/environment', EnvironmentPage],
    ['/developer/plan', SetupPlanPage],
    ['/developer/progress', TasksPage],
    ['/developer/tasks/:id', TaskDetailPage],
    ['/developer/history', HistoryPage],
    ['/developer/account', AccountPage],
  ],
}

export default function App() {
  return (
    <Routes>
      {PUBLIC_ROUTES.map(([path, PublicPage]) => (
        <Route
          key={path}
          path={path}
          element={
            <RedirectIfAuthenticated>
              <PublicPage />
            </RedirectIfAuthenticated>
          }
        />
      ))}
      {LINK_ROUTES.map(([path, LinkPage]) => (
        <Route key={path} path={path} element={<LinkPage />} />
      ))}
      <Route
        path={PASSWORD_CHANGE_PATH}
        element={
          <RequireAuth allowPasswordChange>
            <RequiredPasswordChangePage />
          </RequireAuth>
        }
      />
      {(Object.keys(ROLE_ROUTES) as Role[]).map((role) => (
        <Route
          key={role}
          element={
            <RequireAuth role={role}>
              <Layout />
            </RequireAuth>
          }
        >
          {ROLE_ROUTES[role].map(([path, RolePage]) => (
            <Route key={path} path={path} element={<RolePage />} />
          ))}
        </Route>
      ))}
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  )
}
