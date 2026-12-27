import { useParams } from 'react-router-dom'
import { useSession } from '../auth'
import type { TaskDetail } from '../types'
import { Badge, Messages, Page, Panel, Table, formatDate, send, useAction, useApi } from '../ui'

export default function TaskDetailPage() {
  const { id } = useParams()
  const session = useSession()
  const isDeveloper = session.role === 'Developer'
  const detail = useApi<TaskDetail>(`/api/tasks/${id}`, 5000)
  const action = useAction()
  const data = detail.data
  const task = data?.task

  async function post(path: string, body: object | undefined, message: string) {
    if (await action.run(() => send(path, 'POST', body), message)) detail.reload()
  }

  return (
    <Page
      title={task?.title ?? 'Task'}
      subtitle={task ? `${task.projectName} · ${task.machineName} · ${task.developerEmail}` : ''}
      actions={isDeveloper && task ? (
        <>
          {['AwaitingApproval', 'Rejected'].includes(task.status) ? <button type="button" className="primary" onClick={() => post(`/api/tasks/${id}/approve`, {}, 'Approved.')}>Approve</button> : null}
          {['AwaitingApproval', 'Approved'].includes(task.status) ? <button type="button" className="danger" onClick={() => post(`/api/tasks/${id}/reject`, {}, 'Rejected.')}>Reject</button> : null}
          {['Failed', 'Skipped'].includes(task.status) ? <button type="button" onClick={() => post(`/api/tasks/${id}/retry`, undefined, 'Moved back to approval.')}>Retry</button> : null}
        </>
      ) : null}
    >
      <Messages error={action.error || detail.error} message={action.message} />
      {data && task ? (
        <>
          <Panel title="Details">
            <dl>
              <dt>Status</dt><dd><Badge value={task.status} /> {task.blockedReason}</dd>
              <dt>Action</dt><dd>{task.actionType}</dd>
              <dt>Description</dt><dd>{task.description}</dd>
              <dt>Reason</dt><dd>{task.reason}</dd>
              <dt>Version</dt><dd>{task.currentVersion || '—'} → {task.targetVersion || '—'}</dd>
              {data.repositoryUrl ? <><dt>Repository</dt><dd className="break">{data.repositoryUrl}</dd></> : null}
            </dl>
          </Panel>
          <Panel title="Approval history">
            <Table
              columns={['Decision', 'When', 'Comment', 'Parameters']}
              empty="No decision recorded."
              rows={data.approvals.map((item) => (
                <tr key={item.approvalId}>
                  <td><Badge value={item.decision} /></td>
                  <td>{formatDate(item.decidedAt)}</td>
                  <td>{item.comment || '—'}</td>
                  <td>{item.matchesCurrentParameters ? 'Current' : 'Changed since this decision'}</td>
                </tr>
              ))}
            />
          </Panel>
          <Panel title="Execution logs">
            {data.logs.length === 0 ? <p className="muted">This task has not been executed yet.</p> : null}
            {data.logs.map((log) => (
              <article key={log.logId} className="log">
                <p><Badge value={log.result} /> {formatDate(log.startedAt)} → {formatDate(log.completedAt)}{log.exitCode === null ? '' : ` · exit code ${log.exitCode}`}</p>
                {log.output ? <pre>{log.output}</pre> : null}
                {log.error ? <pre className="error">{log.error}</pre> : null}
                {log.possibleCause ? (
                  <div className="analysis">
                    <strong>Possible cause ({log.analysisSource})</strong>
                    <p>{log.possibleCause}</p>
                    <ul>{log.suggestedSteps.map((step) => <li key={step}>{step}</li>)}</ul>
                  </div>
                ) : null}
              </article>
            ))}
            {task.status === 'Failed' ? (
              <button type="button" onClick={() => post('/api/ai/analyze-error', { taskId: Number(id) }, '')} disabled={action.busy}>
                {action.busy ? 'Analysing...' : 'Analyse error with AI'}
              </button>
            ) : null}
          </Panel>
        </>
      ) : null}
    </Page>
  )
}
