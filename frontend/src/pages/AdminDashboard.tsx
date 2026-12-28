import { Link } from 'react-router-dom'
import { Icon } from '../icons'
import type { AdminDashboardData, Task } from '../types'
import { Activity } from '../onboarding'
import { Badge, Messages, Page, Panel, Person, Progress, Stats, Table, Tile } from '../ui'
import { plural } from '../format'
import { useApi } from '../hooks'

function greeting() {
  const hour = new Date().getHours()
  return hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'
}

export default function AdminDashboard() {
  const { data, error, reload } = useApi<AdminDashboardData>('/api/dashboard/admin', 15000)
  const failed = useApi<Task[]>(data?.failedTasks ? '/api/tasks?status=Failed' : null, 15000)
  const unassigned = data?.onboarding.filter((item) => item.projects.length === 0) ?? []
  const failures = data?.failedTasks ? (failed.data ?? []) : []
  const failuresPending = Boolean(data?.failedTasks) && !failed.data && !failed.error
  const attention = (data?.failedTasks ?? 0) + unassigned.length

  return (
    <Page
      title={greeting()}
      subtitle="Here is how developer onboarding is going across your projects."
      actions={
        <>
          <Link className="button" to="/admin/developers?new=1">
            <Icon name="plus" small />
            Add developer
          </Link>
          <Link className="button primary" to="/admin/projects?new=1">
            <Icon name="plus" small />
            New project
          </Link>
        </>
      }
    >
      <Messages
        error={error || failed.error}
        onRetry={() => {
          reload()
          failed.reload()
        }}
      />
      {data ? (
        <>
          <Stats
            items={[
              ['Developers', data.totalDevelopers, 'users'],
              ['Projects', data.totalProjects, 'folder', 'info'],
              ['Devices online', data.connectedDevices, 'computer', 'good'],
              ['Failed tasks', data.failedTasks, 'alert', data.failedTasks ? 'bad' : 'neutral'],
            ]}
          />
          <div className="grid split">
            <div className="stack">
              <Panel
                flush
                title="Developer onboarding"
                subtitle={`${data.pendingOnboarding} still onboarding · ${plural(data.completedTasks, 'task')} completed`}
                actions={<Link to="/admin/developers">View all</Link>}
              >
                <Table
                  columns={['Developer', 'Project', 'Status', 'Progress']}
                  empty="No developers yet."
                  rows={data.onboarding.map((item) => (
                    <tr key={item.developerId}>
                      <td>
                        <Person
                          name={item.fullName || item.email}
                          detail={`${item.employeeCode} · ${item.connectedDevices}/${item.deviceCount} online`}
                        />
                      </td>
                      <td>{item.projects.map((project) => project.name).join(', ') || '—'}</td>
                      <td>
                        <Badge value={item.onboardingStatus} />
                      </td>
                      <td>
                        {item.totalTasks ? (
                          <Progress done={item.completedTasks} total={item.totalTasks} />
                        ) : (
                          <span className="muted small">No plan yet</span>
                        )}
                      </td>
                    </tr>
                  ))}
                />
              </Panel>
              <Panel title="Project progress" actions={<Link to="/admin/projects">All projects</Link>}>
                {data.projectProgress.length === 0 ? (
                  <p className="muted">No projects yet.</p>
                ) : (
                  <div className="stack">
                    {data.projectProgress.map((item) => (
                      <div key={item.projectId} className="stack tight">
                        <div className="between">
                          <Link to={`/admin/projects/${item.projectId}`}>
                            <b>{item.name}</b>
                          </Link>
                          <span className="muted small">{plural(item.developers, 'developer')}</span>
                        </div>
                        <Progress done={item.completedTasks} total={item.totalTasks} />
                      </div>
                    ))}
                  </div>
                )}
              </Panel>
            </div>
            <div className="stack">
              <Panel
                title="Needs your attention"
                actions={attention ? <span className="badge bad">{attention}</span> : null}
              >
                {failuresPending ? (
                  <p className="muted">Loading failed tasks...</p>
                ) : attention === 0 ? (
                  <p className="muted">Everything looks good.</p>
                ) : (
                  <div className="stack">
                    {failures.slice(0, 4).map((task) => (
                      <div className="attention" key={`t${task.taskId}`}>
                        <Tile icon="alert" tone="bad" small />
                        <div className="grow">
                          <b>{task.title} failed</b>
                          <div className="muted small break">{task.developerEmail}</div>
                        </div>
                        <Link to={`/admin/tasks/${task.taskId}`}>Review</Link>
                      </div>
                    ))}
                    {unassigned.slice(0, 4).map((item) => (
                      <div className="attention" key={`d${item.developerId}`}>
                        <Tile icon="folder" tone="warn" small />
                        <div className="grow">
                          <b>No project assigned</b>
                          <div className="muted small break">{item.fullName || item.email}</div>
                        </div>
                        <Link to="/admin/projects">Assign</Link>
                      </div>
                    ))}
                  </div>
                )}
              </Panel>
              <Panel title="Recent activity" actions={<Link to="/admin/history">History</Link>}>
                <Activity items={data.recentActivity.slice(0, 6)} />
              </Panel>
            </div>
          </div>
        </>
      ) : error ? null : (
        <p className="muted">Loading...</p>
      )}
    </Page>
  )
}
