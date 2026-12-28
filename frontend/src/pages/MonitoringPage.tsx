import { send } from '../api'
import { formatDate, plural } from '../format'
import { useAction, useApi } from '../hooks'
import type { Monitoring, Offboarding } from '../types'
import { Badge, Empty, Messages, Page, Panel, Person, Stats, Table, When } from '../ui'

const needsRotation = (item: Offboarding) => item.secretsToRotate.length > 0 && !item.secretsRotatedAt

export default function MonitoringPage() {
  const monitoring = useApi<Monitoring>('/api/monitoring', 30000)
  const action = useAction()
  const data = monitoring.data

  async function markRotated(item: Offboarding) {
    if (!window.confirm('Have you rotated these shared secrets?')) return
    const done = await action.run(
      () => send(`/api/monitoring/offboardings/${item.offboardingId}/rotated`, 'POST'),
      'Secrets marked as rotated.',
    )
    if (done) monitoring.reload()
  }

  return (
    <Page title="Monitoring" subtitle="Compliance checks, overdue onboarding and offboarding cleanup.">
      <Messages error={action.error} message={action.message} />
      <Messages error={monitoring.error} onRetry={monitoring.reload} />
      {data ? (
        <>
          <Stats
            items={[
              ['Out of compliance', data.compliance.filter((item) => item.issues.length).length, 'computer', 'bad'],
              ['Overdue onboarding', data.overdue.length, 'clock', 'warn'],
              ['Secrets to rotate', data.offboardings.filter(needsRotation).length, 'key', 'warn'],
            ]}
          />
          <Panel
            flush
            title="Compliance"
            subtitle={`Online computers are rescanned every ${plural(data.complianceIntervalHours, 'hour')} and checked against their finished projects.`}
          >
            <Table
              columns={['Computer', 'Developer', 'Status', 'Checked']}
              empty="No computer has finished a project's setup yet."
              rows={data.compliance.map((item) => (
                <tr key={item.deviceId}>
                  <td>
                    <b>{item.machineName}</b>
                  </td>
                  <td>
                    <Person name={item.developerName || item.developerEmail} detail={item.developerEmail} />
                  </td>
                  <td>
                    <Badge value={item.issues.length ? 'OutOfCompliance' : 'Compliant'} />
                    {item.issues.map((issue) => (
                      <div key={issue} className="muted small">
                        {issue}
                      </div>
                    ))}
                  </td>
                  <td>
                    <When value={item.checkedAt} />
                  </td>
                </tr>
              ))}
            />
          </Panel>
          <Panel
            flush
            title="Overdue onboarding"
            subtitle={`Developers are reminded when onboarding is unfinished ${plural(data.overdueAfterDays, 'day')} after they start.`}
          >
            <Table
              columns={['Developer', 'Status', 'Due', 'Reminders']}
              empty="Nobody is overdue."
              rows={data.overdue.map((item) => (
                <tr key={item.developerId}>
                  <td>
                    <Person name={item.developerName || item.developerEmail} detail={item.developerEmail} />
                  </td>
                  <td>
                    <Badge value={item.onboardingStatus} />
                  </td>
                  <td>{new Date(item.dueAt).toLocaleDateString()}</td>
                  <td>
                    {item.reminders}
                    {item.lastReminderAt ? (
                      <div>
                        <When value={item.lastReminderAt} />
                      </div>
                    ) : null}
                  </td>
                </tr>
              ))}
            />
          </Panel>
          <Panel
            flush
            title="Offboarding"
            subtitle="Project .env values are removed when a deactivated developer's computer next connects."
          >
            {data.offboardings.length ? (
              <ul className="list">
                {data.offboardings.map((item) => (
                  <li key={item.offboardingId}>
                    <div className="grow stack">
                      <div className="between">
                        <Person name={item.developerName || item.developerEmail} detail={item.developerEmail} />
                        <When value={item.startedAt} />
                      </div>
                      {item.cleanups.map((cleanup) => (
                        <div key={cleanup.deviceId} className="row small">
                          <b>{cleanup.machineName}</b>
                          <Badge value={cleanup.status} />
                          <span className="muted">
                            {cleanup.status === 'Pending'
                              ? 'Waiting for the computer to connect.'
                              : cleanup.status === 'Completed'
                                ? `Removed ${plural(cleanup.removedVariables, 'variable')}.`
                                : cleanup.note}
                          </span>
                        </div>
                      ))}
                      {needsRotation(item) ? (
                        <div className="alert warn between">
                          <div>
                            <b>Rotate these shared secrets</b>
                            {item.secretsToRotate.map((line) => (
                              <div key={line} className="mono small break">
                                {line}
                              </div>
                            ))}
                          </div>
                          <button type="button" className="sm" onClick={() => markRotated(item)} disabled={action.busy}>
                            Mark as rotated
                          </button>
                        </div>
                      ) : item.secretsRotatedAt ? (
                        <p className="muted small">
                          Secrets rotated by {item.secretsRotatedBy} on {formatDate(item.secretsRotatedAt)}.
                        </p>
                      ) : null}
                    </div>
                  </li>
                ))}
              </ul>
            ) : (
              <Empty icon="key">No offboarding cleanup so far.</Empty>
            )}
          </Panel>
        </>
      ) : monitoring.error ? null : (
        <p className="muted">Loading...</p>
      )}
    </Page>
  )
}
