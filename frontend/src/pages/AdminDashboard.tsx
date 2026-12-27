import { Link } from 'react-router-dom'
import type { AdminDashboardData } from '../types'
import { Activity, Badge, Messages, Page, Panel, Progress, Stats, Table, useApi } from '../ui'

export default function AdminDashboard() {
  const { data, error } = useApi<AdminDashboardData>('/api/dashboard/admin', 15000)

  return (
    <Page title="Admin dashboard" subtitle="Onboarding progress across developers and projects.">
      <Messages error={error} />
      {data ? (
        <Stats items={[
          ['Developers', data.totalDevelopers],
          ['Projects', data.totalProjects],
          ['Connected devices', data.connectedDevices],
          ['Pending onboarding', data.pendingOnboarding],
          ['Completed tasks', data.completedTasks],
          ['Failed tasks', data.failedTasks],
        ]} />
      ) : null}
      <Panel title="Developer onboarding">
        <Table
          columns={['Code', 'Developer', 'Status', 'Projects', 'Devices online', 'Tasks']}
          empty="No developers yet."
          rows={data?.onboarding.map((item) => (
            <tr key={item.developerId}>
              <td>{item.employeeCode}</td>
              <td>{item.fullName || item.email}</td>
              <td><Badge value={item.onboardingStatus} /></td>
              <td>{item.projects.map((project) => project.name).join(', ') || '—'}</td>
              <td>{item.connectedDevices}/{item.deviceCount}</td>
              <td><Progress done={item.completedTasks} total={item.totalTasks} /></td>
            </tr>
          )) ?? null}
        />
      </Panel>
      <Panel title="Project progress">
        <Table
          columns={['Project', 'Developers', 'Tasks']}
          rows={data?.projectProgress.map((item) => (
            <tr key={item.projectId}>
              <td><Link to={`/admin/projects/${item.projectId}`}>{item.name}</Link></td>
              <td>{item.developers}</td>
              <td><Progress done={item.completedTasks} total={item.totalTasks} /></td>
            </tr>
          )) ?? null}
        />
      </Panel>
      <Panel title="Recent activity">
        <Activity items={data?.recentActivity} />
      </Panel>
    </Page>
  )
}
