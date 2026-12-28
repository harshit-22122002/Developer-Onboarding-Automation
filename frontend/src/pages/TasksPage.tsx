import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useSession } from '../auth'
import { Icon } from '../icons'
import type { IconName } from '../icons'
import type { Task, TaskStatus } from '../types'
import { Badge, Empty, Messages, Page, Panel, Pills, Progress, Tile } from '../ui'
import { Journey } from '../onboarding'
import { formatDate, labelOf, timeAgo, toneOf } from '../format'
import { useApi } from '../hooks'

const STATUSES: TaskStatus[] = ['AwaitingApproval', 'Approved', 'Running', 'Completed', 'Failed', 'Skipped', 'Rejected']

const ICONS: Record<TaskStatus, IconName> = {
  Pending: 'clock',
  AwaitingApproval: 'shield',
  Approved: 'clock',
  Rejected: 'close',
  Running: 'play',
  Completed: 'check',
  Failed: 'close',
  Skipped: 'arrow',
}

function timing(task: Task): string {
  if (task.startedAt && task.completedAt) {
    const seconds = Math.max(
      0,
      Math.round((new Date(task.completedAt).getTime() - new Date(task.startedAt).getTime()) / 1000),
    )
    return seconds < 60 ? `${seconds}s` : `${Math.floor(seconds / 60)}m ${seconds % 60}s`
  }
  if (task.startedAt) return `Started ${timeAgo(task.startedAt).toLowerCase()}`
  return ''
}

export default function TasksPage() {
  const session = useSession()
  const isAdmin = session.role === 'Admin'
  const [status, setStatus] = useState('')
  const tasks = useApi<Task[]>('/api/tasks', 5000)
  const base = isAdmin ? '/admin' : '/developer'
  const all = tasks.data
  const shown = all?.filter((task) => !status || task.status === status)
  const done = all?.filter((task) => task.status === 'Completed').length ?? 0

  return (
    <Page
      title={isAdmin ? 'Tasks' : 'Setup progress'}
      subtitle={
        isAdmin
          ? 'Every setup task across developers and computers.'
          : 'Follow each installation as it runs on your computer.'
      }
    >
      <Messages error={tasks.error} onRetry={tasks.reload} />
      {isAdmin ? null : <Journey current={3} />}
      {all?.length ? (
        <Panel>
          <div className="stack tight">
            <h2>
              {done} of {all.length} tasks complete
            </h2>
            <Progress done={done} total={all.length} />
          </div>
        </Panel>
      ) : null}
      <Pills
        label="Filter by status"
        value={status}
        onChange={setStatus}
        options={[
          ['', 'All'],
          ...STATUSES.map((item): [string, string] => {
            const count = all?.filter((task) => task.status === item).length ?? 0
            return [item, count ? `${labelOf(item)} ${count}` : labelOf(item)]
          }),
        ]}
      />
      <Panel
        flush
        title="Tasks"
        actions={
          <span className="muted small row">
            <Icon name="refresh" small />
            Updates automatically
          </span>
        }
      >
        {!shown ? (
          tasks.error ? null : (
            <p className="status">Loading...</p>
          )
        ) : shown.length === 0 ? (
          <Empty icon="list">No tasks found.</Empty>
        ) : (
          <ul className="list">
            {shown.map((task) => (
              <li key={task.taskId} className="link-row">
                <Link className="list-item" to={`${base}/tasks/${task.taskId}`}>
                  <Tile icon={ICONS[task.status] ?? 'clock'} tone={toneOf(task.status)} small />
                  <div className="grow">
                    <b>{task.title}</b>
                    <div className="muted small break">
                      {[task.projectName, task.machineName, isAdmin ? task.developerEmail : '']
                        .filter(Boolean)
                        .join(' · ')}
                    </div>
                    {task.statusNote ? <div className="note small">{task.statusNote}</div> : null}
                    {task.blockedReason ? <div className="muted small">{task.blockedReason}</div> : null}
                  </div>
                  <span
                    className="muted small nowrap"
                    title={task.startedAt ? `Started ${formatDate(task.startedAt)}` : undefined}
                  >
                    {timing(task)}
                  </span>
                  <Badge value={task.status} />
                </Link>
              </li>
            ))}
          </ul>
        )}
      </Panel>
    </Page>
  )
}
