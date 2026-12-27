import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useSession } from '../auth'
import type { Task, TaskStatus } from '../types'
import { Badge, Messages, Page, Panel, Progress, Table, formatDate, useApi } from '../ui'

const STATUSES: TaskStatus[] = ['AwaitingApproval', 'Approved', 'Rejected', 'Running', 'Completed', 'Failed', 'Skipped']

export default function TasksPage() {
  const session = useSession()
  const isAdmin = session.role === 'Admin'
  const [status, setStatus] = useState('')
  const tasks = useApi<Task[]>(status ? `/api/tasks?status=${status}` : '/api/tasks', 5000)
  const base = isAdmin ? '/admin' : '/developer'
  const done = tasks.data?.filter((task) => task.status === 'Completed').length ?? 0

  return (
    <Page
      title={isAdmin ? 'Execution logs' : 'Execution progress'}
      subtitle="Task status updates automatically. Open a task to see its logs and approval history."
    >
      <Messages error={tasks.error} />
      {!status && tasks.data?.length ? <Panel title="Progress"><Progress done={done} total={tasks.data.length} /></Panel> : null}
      <Panel
        title="Tasks"
        actions={(
          <select aria-label="Filter by status" value={status} onChange={(event) => setStatus(event.target.value)}>
            <option value="">All statuses</option>
            {STATUSES.map((item) => <option key={item}>{item}</option>)}
          </select>
        )}
      >
        <Table
          columns={['Task', 'Project', ...(isAdmin ? ['Developer'] : []), 'Computer', 'Status', 'Started', 'Finished']}
          empty="No tasks found."
          rows={tasks.data?.map((task) => (
            <tr key={task.taskId}>
              <td><Link to={`${base}/tasks/${task.taskId}`}>{task.title}</Link></td>
              <td>{task.projectName}</td>
              {isAdmin ? <td>{task.developerEmail}</td> : null}
              <td>{task.machineName}</td>
              <td>
                <Badge value={task.status} />
                {task.blockedReason ? <div className="muted">{task.blockedReason}</div> : null}
              </td>
              <td>{formatDate(task.startedAt)}</td>
              <td>{formatDate(task.completedAt)}</td>
            </tr>
          )) ?? null}
        />
      </Panel>
    </Page>
  )
}
