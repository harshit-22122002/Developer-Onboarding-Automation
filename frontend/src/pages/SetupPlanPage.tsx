import { useState } from 'react'
import { Link } from 'react-router-dom'
import type { BulkDecisionResult, Plan, Task } from '../types'
import { Badge, Messages, Page, Panel, Table, formatDate, send, useAction, useApi } from '../ui'

const canApprove = (task: Task) => task.status === 'AwaitingApproval' || task.status === 'Rejected'
const canReject = (task: Task) => task.status === 'AwaitingApproval' || task.status === 'Approved'

export default function SetupPlanPage() {
  const plans = useApi<Plan[]>('/api/plans', 5000)

  return (
    <Page title="AI setup plan" subtitle="Nothing runs on your computer until you approve it.">
      <Messages error={plans.error} />
      {plans.data?.length === 0 ? (
        <Panel><p>No setup plan yet. <Link to="/developer/environment">Scan and generate a plan.</Link></p></Panel>
      ) : null}
      {plans.data?.map((plan) => <PlanPanel key={plan.planId} plan={plan} reload={plans.reload} />)}
    </Page>
  )
}

function PlanPanel({ plan, reload }: { plan: Plan; reload: () => void }) {
  const action = useAction()
  const [selected, setSelected] = useState<number[]>([])
  const eligible = plan.tasks.filter((task) => canApprove(task) || canReject(task)).map((task) => task.taskId)
  const chosen = selected.filter((id) => eligible.includes(id))

  async function decide(task: Task, decision: 'approve' | 'reject') {
    if (await action.run(() => send(`/api/tasks/${task.taskId}/${decision}`, 'POST', {}))) reload()
  }

  async function bulk(decision: 'Approved' | 'Rejected') {
    const result = await action.run(() => send<BulkDecisionResult>('/api/tasks/bulk', 'POST', { taskIds: chosen, decision }))
    if (!result) return
    setSelected([])
    reload()
    const { skipped } = result.value
    if (skipped.length) window.alert(`Not changed:\n${skipped.join('\n')}`)
  }

  const toggle = (id: number) => setSelected(selected.includes(id) ? selected.filter((item) => item !== id) : [...selected, id])

  return (
    <Panel
      title={`${plan.projectName} on ${plan.machineName}`}
      actions={(
        <>
          <button type="button" onClick={() => setSelected(chosen.length === eligible.length ? [] : eligible)} disabled={!eligible.length}>
            {chosen.length && chosen.length === eligible.length ? 'Clear selection' : 'Select all'}
          </button>
          <button type="button" className="primary" onClick={() => bulk('Approved')} disabled={!chosen.length || action.busy}>Approve selected</button>
          <button type="button" className="danger" onClick={() => bulk('Rejected')} disabled={!chosen.length || action.busy}>Reject selected</button>
        </>
      )}
    >
      <Messages error={action.error} />
      <p>{plan.summary}</p>
      <p className="muted">Generated {formatDate(plan.createdAt)} · Source: {plan.source}</p>
      <Table
        columns={['', '#', 'Task', 'Why', 'Version', 'Status', '']}
        empty="Your environment already meets every requirement."
        rows={plan.tasks.map((task) => (
          <tr key={task.taskId}>
            <td>
              {eligible.includes(task.taskId) ? (
                <input type="checkbox" aria-label={`Select ${task.title}`} checked={chosen.includes(task.taskId)} onChange={() => toggle(task.taskId)} />
              ) : null}
            </td>
            <td>{task.sequence}</td>
            <td>
              <Link to={`/developer/tasks/${task.taskId}`}>{task.title}</Link>
              <div className="muted">{task.description}</div>
            </td>
            <td>{task.reason}</td>
            <td className="nowrap">{task.targetVersion || task.currentVersion ? `${task.currentVersion || 'none'} → ${task.targetVersion || 'latest'}` : '—'}</td>
            <td>
              <Badge value={task.status} />
              {task.blockedReason ? <div className="muted">{task.blockedReason}</div> : null}
            </td>
            <td className="row">
              {canApprove(task) ? <button type="button" onClick={() => decide(task, 'approve')} disabled={action.busy}>Approve</button> : null}
              {canReject(task) ? <button type="button" className="danger" onClick={() => decide(task, 'reject')} disabled={action.busy}>Reject</button> : null}
            </td>
          </tr>
        ))}
      />
    </Panel>
  )
}
