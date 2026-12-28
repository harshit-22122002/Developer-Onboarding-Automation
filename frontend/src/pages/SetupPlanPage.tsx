import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../icons'
import type { BulkDecisionResult, Plan, Task } from '../types'
import { AiCard, Journey } from '../onboarding'
import { Badge, Empty, Messages, Page, Panel, Warnings } from '../ui'
import { plural, timeAgo } from '../format'
import { send } from '../api'
import { useAction, useApi } from '../hooks'

const MAX_BULK = 100

const canApprove = (task: Task) => task.status === 'AwaitingApproval' || task.status === 'Rejected'
const canReject = (task: Task) => task.status === 'AwaitingApproval' || task.status === 'Approved'

export default function SetupPlanPage() {
  const plans = useApi<Plan[]>('/api/plans', 5000)

  return (
    <Page title="Your setup plan" subtitle="Nothing runs on your computer until you approve it.">
      <Messages error={plans.error} onRetry={plans.reload} />
      <Journey current={2} />
      {plans.data === null && !plans.error ? <p className="muted">Loading...</p> : null}
      {plans.data?.length === 0 ? (
        <Panel>
          <Empty icon="spark">
            <p>No setup plan yet.</p>
            <Link className="button primary" to="/developer/environment">
              Scan and generate a plan
            </Link>
          </Empty>
        </Panel>
      ) : null}
      {plans.data?.map((plan) => (
        <PlanPanel key={plan.planId} plan={plan} reload={plans.reload} />
      ))}
    </Page>
  )
}

function PlanPanel({ plan, reload }: { plan: Plan; reload: () => void }) {
  const action = useAction()
  const [selected, setSelected] = useState<number[]>([])
  const [skipped, setSkipped] = useState<string[]>([])
  const eligible = plan.tasks.filter((task) => canApprove(task) || canReject(task)).map((task) => task.taskId)
  const chosen = selected.filter((id) => eligible.includes(id))

  async function decide(task: Task, decision: 'approve' | 'reject') {
    setSkipped([])
    await action.run(
      () => send(`/api/tasks/${task.taskId}/${decision}`, 'POST', {}),
      decision === 'approve' ? 'Task approved.' : 'Task rejected.',
    )
    reload()
  }

  async function bulk(decision: 'Approved' | 'Rejected') {
    setSkipped([])
    const result = await action.run(
      () => send<BulkDecisionResult>('/api/tasks/bulk', 'POST', { taskIds: chosen, decision }),
      (value) => `${plural(value.updated, 'task')} ${decision.toLowerCase()}.`,
    )
    if (!result) return
    setSelected([])
    reload()
    setSkipped(result.value.skipped)
  }

  const toggle = (id: number) =>
    setSelected(selected.includes(id) ? selected.filter((item) => item !== id) : [...selected, id])
  const allChosen = chosen.length > 0 && chosen.length === eligible.length

  return (
    <div className="stack">
      <Messages error={action.error} message={action.message} />
      <Warnings title="Some tasks were not changed" items={skipped} />
      {plan.outdatedReason ? (
        <div className="alert warn between" role="status">
          <span>
            <b>This plan is out of date.</b> {plan.outdatedReason}
          </span>
          <Link className="button sm" to={`/developer/environment?project=${plan.projectId}`}>
            Generate a new plan
          </Link>
        </div>
      ) : null}
      <Warnings items={plan.warnings} />
      <AiCard title={`${plan.projectName} on ${plan.machineName}`} source={plan.source}>
        <p>{plan.summary}</p>
        <p className="muted small">Generated {timeAgo(plan.createdAt).toLowerCase()}</p>
      </AiCard>
      <Panel
        flush
        title={plural(plan.tasks.length, 'task')}
        subtitle={
          <span className="row">
            <Icon name="shield" small />
            Only approved tasks run
          </span>
        }
        actions={
          eligible.length ? (
            <button type="button" className="sm" onClick={() => setSelected(allChosen ? [] : eligible)}>
              {allChosen ? 'Clear selection' : 'Select all'}
            </button>
          ) : null
        }
      >
        {plan.tasks.length === 0 ? <Empty icon="check">Your environment already meets every requirement.</Empty> : null}
        {plan.tasks.map((task) => (
          <div className="task" key={task.taskId}>
            <div className="pick">
              {eligible.includes(task.taskId) ? (
                <input
                  type="checkbox"
                  aria-label={`Select ${task.title}`}
                  checked={chosen.includes(task.taskId)}
                  onChange={() => toggle(task.taskId)}
                />
              ) : null}
            </div>
            <span className="num">{task.sequence}</span>
            <div>
              <Link className="title" to={`/developer/tasks/${task.taskId}`}>
                {task.title}
              </Link>
              <div className="muted small break">{task.description}</div>
              <div className="meta">
                <Badge value={task.status} />
                {task.targetVersion || task.currentVersion ? (
                  <span className="chip mono">
                    {task.currentVersion || 'Not installed'} → {task.targetVersion || 'Latest'}
                  </span>
                ) : null}
                <span className="muted small">{task.reason}</span>
              </div>
              {task.statusNote ? <div className="note small">{task.statusNote}</div> : null}
              {task.blockedReason ? (
                <div className="muted small" style={{ marginTop: 6 }}>
                  {task.blockedReason}
                </div>
              ) : null}
            </div>
            <div className="row">
              {canReject(task) ? (
                <button
                  type="button"
                  className="sm danger"
                  onClick={() => decide(task, 'reject')}
                  disabled={action.busy}
                >
                  Reject
                </button>
              ) : null}
              {canApprove(task) ? (
                <button type="button" className="sm" onClick={() => decide(task, 'approve')} disabled={action.busy}>
                  Approve
                </button>
              ) : null}
              {task.status === 'Failed' ? (
                <Link className="button sm" to={`/developer/tasks/${task.taskId}`}>
                  Review failure
                </Link>
              ) : null}
            </div>
          </div>
        ))}
      </Panel>
      {chosen.length ? (
        <div className="bulk">
          <span className="grow" role="status">
            {chosen.length > MAX_BULK
              ? `${chosen.length} tasks selected. Select at most ${MAX_BULK} at once.`
              : `${plural(chosen.length, 'task')} selected`}
          </span>
          <button type="button" onClick={() => setSelected([])}>
            Clear
          </button>
          <button
            type="button"
            className="danger"
            onClick={() => bulk('Rejected')}
            disabled={action.busy || chosen.length > MAX_BULK}
          >
            Reject
          </button>
          <button
            type="button"
            className="primary"
            onClick={() => bulk('Approved')}
            disabled={action.busy || chosen.length > MAX_BULK}
          >
            Approve selected
          </button>
        </div>
      ) : null}
    </div>
  )
}
