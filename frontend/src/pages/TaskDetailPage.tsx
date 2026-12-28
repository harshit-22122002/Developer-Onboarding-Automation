import { useParams } from 'react-router-dom'
import { useSession } from '../auth'
import { Icon } from '../icons'
import type { TaskDetail } from '../types'
import { AiCard } from '../onboarding'
import { Badge, Messages, Page, Panel, Tile, When } from '../ui'
import { formatDate } from '../format'
import { send } from '../api'
import { useAction, useApi } from '../hooks'

const ACTIONS: Record<string, string> = {
  InstallSoftware: 'Install software',
  UpdateSoftware: 'Update software',
  CloneRepository: 'Clone repository',
  InstallDependencies: 'Install dependencies',
  ConfigureSetting: 'Configure setting',
  WriteEnvFile: 'Create .env file',
  VerifyEnvironment: 'Verify environment',
  SetGitIdentity: 'Set Git identity',
  CreateSshKey: 'Prepare SSH key',
  CheckRepositoryAccess: 'Check repository access',
}

export default function TaskDetailPage() {
  const { id } = useParams()
  const session = useSession()
  const isDeveloper = session.role === 'Developer'
  const detail = useApi<TaskDetail>(`/api/tasks/${id}`, 5000)
  const action = useAction()
  const data = detail.data
  const task = data?.task
  const analysis = data?.logs[0]?.possibleCause ? data.logs[0] : undefined

  async function post(path: string, body: object | undefined, message: string) {
    await action.run(() => send(path, 'POST', body), message)
    detail.reload()
  }

  function overwrite() {
    if (
      !window.confirm(
        'Replace the values in your local .env file with the project’s values? You will still need to approve the task.',
      )
    )
      return
    post(
      `/api/tasks/${id}/retry`,
      { overwriteLocalValues: true },
      'Moved back to approval. Approving replaces your local values.',
    )
  }

  return (
    <Page
      back={isDeveloper ? ['/developer/progress', 'Back to progress'] : ['/admin/tasks', 'Back to tasks']}
      title={task?.title ?? 'Task'}
      subtitle={task ? `${task.projectName} · ${task.machineName} · ${task.developerEmail}` : ''}
      actions={
        task ? (
          <>
            <Badge value={task.status} />
            {isDeveloper && ['AwaitingApproval', 'Approved'].includes(task.status) ? (
              <button
                type="button"
                className="danger"
                disabled={action.busy}
                onClick={() => post(`/api/tasks/${id}/reject`, {}, 'Rejected.')}
              >
                Reject
              </button>
            ) : null}
            {isDeveloper && ['AwaitingApproval', 'Rejected'].includes(task.status) ? (
              <button
                type="button"
                className="primary"
                disabled={action.busy}
                onClick={() => post(`/api/tasks/${id}/approve`, {}, 'Approved.')}
              >
                Approve
              </button>
            ) : null}
            {isDeveloper && ['Failed', 'Skipped'].includes(task.status) ? (
              <button
                type="button"
                className="primary"
                disabled={action.busy}
                onClick={() => post(`/api/tasks/${id}/retry`, undefined, 'Moved back to approval.')}
              >
                <Icon name="refresh" small />
                Retry
              </button>
            ) : null}
          </>
        ) : null
      }
    >
      <Messages error={action.error} message={action.message} />
      <Messages error={detail.error} onRetry={detail.reload} />
      {data && task ? (
        <div className="grid split">
          <div className="stack">
            {task.statusNote ? (
              <div className="alert warn between" role="status">
                <span>{task.statusNote}</span>
                {isDeveloper && task.canOverwriteLocalValues ? (
                  <button type="button" className="sm" onClick={overwrite} disabled={action.busy}>
                    Use project values
                  </button>
                ) : null}
              </div>
            ) : null}
            {analysis ? (
              <AiCard title="Possible cause" source={analysis.analysisSource}>
                <p>{analysis.possibleCause}</p>
                {analysis.suggestedSteps.length ? (
                  <ol>
                    {analysis.suggestedSteps.map((step) => (
                      <li key={step}>{step}</li>
                    ))}
                  </ol>
                ) : null}
              </AiCard>
            ) : task.status === 'Failed' ? (
              <AiCard title="Need help with this failure?">
                <p className="muted">Ask the AI to look at the error and suggest what to try next.</p>
                <div style={{ marginTop: 12 }}>
                  <button
                    type="button"
                    onClick={() => post('/api/ai/analyze-error', { taskId: Number(id) }, '')}
                    disabled={action.busy}
                  >
                    <Icon name="spark" small />
                    {action.busy ? 'Analysing...' : 'Analyse error with AI'}
                  </button>
                </div>
              </AiCard>
            ) : null}
            <Panel title="Execution logs">
              {data.logs.length === 0 ? (
                <p className="muted">This task has not been executed yet.</p>
              ) : (
                <div className="stack">
                  {data.logs.map((log) => (
                    <article key={log.logId} className="stack tight">
                      <div className="between">
                        <Badge value={log.result} />
                        <span className="muted small">
                          {formatDate(log.startedAt)} → {formatDate(log.completedAt)}
                          {log.exitCode === null ? '' : ` · exit code ${log.exitCode}`}
                        </span>
                      </div>
                      {log.output || log.error ? (
                        <pre>
                          {log.output}
                          {log.output && log.error ? '\n' : ''}
                          {log.error ? <span className="log-error">{log.error}</span> : null}
                        </pre>
                      ) : null}
                      {log.possibleCause && log !== analysis ? (
                        <p className="muted small">Possible cause: {log.possibleCause}</p>
                      ) : null}
                    </article>
                  ))}
                </div>
              )}
            </Panel>
          </div>
          <div className="stack">
            <Panel title="Details">
              <dl>
                <dt>Action</dt>
                <dd>{ACTIONS[task.actionType] ?? task.actionType}</dd>
                {task.currentVersion || task.targetVersion ? (
                  <>
                    <dt>Version</dt>
                    <dd className="mono">
                      {task.currentVersion || 'Not installed'} → {task.targetVersion || 'Latest'}
                    </dd>
                  </>
                ) : null}
                <dt>Description</dt>
                <dd>{task.description}</dd>
                <dt>Why</dt>
                <dd>{task.reason}</dd>
                {data.repositoryUrl ? (
                  <>
                    <dt>Repository</dt>
                    <dd className="mono">{data.repositoryUrl}</dd>
                  </>
                ) : null}
                {task.blockedReason ? (
                  <>
                    <dt>Waiting</dt>
                    <dd>{task.blockedReason}</dd>
                  </>
                ) : null}
              </dl>
            </Panel>
            <Panel title="Approval history">
              {data.approvals.length === 0 ? (
                <p className="muted">No decision recorded.</p>
              ) : (
                <ul className="timeline">
                  {data.approvals.map((item) => (
                    <li key={item.approvalId}>
                      <Tile
                        icon={item.decision === 'Approved' ? 'shield' : 'close'}
                        tone={item.decision === 'Approved' ? 'good' : 'bad'}
                        small
                      />
                      <div>
                        <b>{item.decision}</b>
                        <div className="muted small">
                          {item.matchesCurrentParameters
                            ? 'Matches current settings'
                            : 'Settings changed since this decision'}
                        </div>
                        {item.comment ? <div className="small">{item.comment}</div> : null}
                      </div>
                      <When value={item.decidedAt} />
                    </li>
                  ))}
                </ul>
              )}
            </Panel>
          </div>
        </div>
      ) : detail.error ? null : (
        <p className="muted">Loading...</p>
      )}
    </Page>
  )
}
