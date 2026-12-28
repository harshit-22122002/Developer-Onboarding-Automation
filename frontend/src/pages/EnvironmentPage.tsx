import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { Icon } from '../icons'
import type { Device, EnvironmentAnalysis, Project, Scan, ScanSummary } from '../types'
import { AiCard, Journey, ScanNotice } from '../onboarding'
import { Badge, Empty, Messages, Page, Panel, Table, Tile, Warnings } from '../ui'
import { formatDate, labelOf, plural, toneOf } from '../format'
import { send } from '../api'
import { useAction, useApi } from '../hooks'

export default function EnvironmentPage() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const devices = useApi<Device[]>('/api/agent/devices', 5000)
  const projects = useApi<Project[]>('/api/projects')
  const [deviceChoice, setDeviceChoice] = useState('')
  const [projectChoice, setProjectChoice] = useState(params.get('project') ?? '')
  const [analysis, setAnalysis] = useState<EnvironmentAnalysis | null>(null)
  const [running, setRunning] = useState<'analyse' | 'plan' | null>(null)
  const action = useAction()

  const active = devices.data?.filter((device) => device.status !== 'Revoked') ?? []
  const device = active.find((item) => String(item.deviceId) === deviceChoice) ?? active[0]
  const project = projects.data?.find((item) => String(item.projectId) === projectChoice) ?? projects.data?.[0]
  const projectId = project?.projectId ?? ''
  const scanned = Boolean(device?.lastScanAt)
  const scan = useApi<Scan>(scanned ? `/api/environment/${device.deviceId}` : null, 5000)
  const history = useApi<ScanSummary[]>(scanned ? `/api/environment/${device.deviceId}/history` : null, 10000)

  // An analysis is only shown for the computer, project and scan it was made from.
  const shown =
    analysis &&
    device &&
    analysis.deviceId === device.deviceId &&
    analysis.projectId === Number(projectId) &&
    analysis.scanId === scan.data?.scanId
      ? analysis
      : null

  async function analyze() {
    setRunning('analyse')
    const result = await action.run(() =>
      send<EnvironmentAnalysis>('/api/ai/analyze-environment', 'POST', {
        deviceId: device.deviceId,
        projectId: Number(projectId),
      }),
    )
    setRunning(null)
    if (result) setAnalysis(result.value)
  }

  async function generatePlan() {
    setRunning('plan')
    const result = await action.run(() =>
      send('/api/ai/generate-plan', 'POST', { deviceId: device.deviceId, projectId: Number(projectId) }),
    )
    setRunning(null)
    if (result) navigate('/developer/plan')
  }

  async function requestScan() {
    if (
      await action.run(
        () => send(`/api/agent/devices/${device.deviceId}/scan-request`, 'POST'),
        'Scan requested. Results appear within a minute.',
      )
    )
      devices.reload()
  }

  const ready = Boolean(projectId) && scanned && !device?.scanIsStale
  const unknown = shown?.items.filter((item) => item.status === 'Unknown') ?? []

  return (
    <Page title="Check your environment" subtitle="See what is already installed and what your project still needs.">
      <Messages error={action.error} message={action.message} />
      <Messages
        error={devices.error || projects.error || scan.error || history.error}
        onRetry={() => {
          devices.reload()
          projects.reload()
          scan.reload()
          history.reload()
        }}
      />
      <Journey current={1} />
      {devices.data && !device ? (
        <Panel>
          <Empty icon="computer">
            <p>No computer is connected.</p>
            <Link className="button primary" to="/developer/agent">
              Connect a computer
            </Link>
          </Empty>
        </Panel>
      ) : null}
      {device ? (
        <>
          <Panel>
            <div className="form-row">
              <label className="grow">
                Computer
                <select value={device.deviceId} onChange={(event) => setDeviceChoice(event.target.value)}>
                  {active.map((item) => (
                    <option key={item.deviceId} value={item.deviceId}>
                      {item.machineName} · {labelOf(item.status)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="grow">
                Project
                <select
                  value={projectId}
                  onChange={(event) => setProjectChoice(event.target.value)}
                  disabled={!projects.data?.length}
                >
                  {projects.data?.length === 0 ? <option value="">No project assigned</option> : null}
                  {projects.data?.map((item) => (
                    <option key={item.projectId} value={item.projectId}>
                      {item.name}
                    </option>
                  ))}
                </select>
              </label>
              <button
                type="button"
                onClick={requestScan}
                disabled={action.busy || device.scanRequested || device.status !== 'Connected'}
              >
                <Icon name="refresh" small />
                {device.scanRequested ? 'Scan pending...' : 'Rescan'}
              </button>
              <button type="button" onClick={analyze} disabled={action.busy || !ready}>
                <Icon name="spark" small />
                {running === 'analyse' ? 'Analysing...' : 'Analyse'}
              </button>
            </div>
          </Panel>
          <ScanNotice device={device} />
          {projects.data?.length === 0 ? (
            <p className="alert warn">No project is assigned to you yet. Ask your administrator to assign one.</p>
          ) : null}
          {shown ? (
            <>
              <Warnings items={shown.warnings} />
              <AiCard
                title={
                  unknown.length
                    ? 'Some software could not be checked'
                    : shown.actionsRequired
                      ? `${plural(shown.actionsRequired, 'action')} needed for ${project?.name}`
                      : `Your computer is ready for ${project?.name}`
                }
                source={shown.source}
              >
                <p>{shown.summary}</p>
              </AiCard>
              {shown.items.length ? (
                <div className="grid four">
                  {shown.items.map((item) => (
                    <article key={item.softwareKey} className="panel stack tight">
                      <div className="between">
                        <Tile icon={item.status === 'Installed' ? 'check' : 'alert'} tone={toneOf(item.status)} small />
                        <Badge value={item.status} />
                      </div>
                      <h3>{item.software}</h3>
                      <div className="small">
                        <div className="between">
                          <span className="muted">Installed</span>
                          <span className="mono">
                            {item.status === 'Unknown' ? 'Unknown' : item.installedVersion || 'Not installed'}
                          </span>
                        </div>
                        <div className="between">
                          <span className="muted">Required</span>
                          <span className="mono">
                            {item.versionRule === 'Latest' ? 'Latest' : `${item.requiredVersion} (${item.versionRule})`}
                          </span>
                        </div>
                      </div>
                      <p className="muted small">{item.recommendation}</p>
                    </article>
                  ))}
                </div>
              ) : null}
            </>
          ) : null}
          <Panel>
            <div className="between">
              <div>
                <h2>Ready to continue?</h2>
                <p className="muted small">
                  {!scanned
                    ? 'Wait for the first scan before generating a setup plan.'
                    : device.scanIsStale
                      ? 'Scan the computer again before generating a setup plan.'
                      : unknown.length
                        ? `Scan again so ${unknown.map((item) => item.software).join(', ')} can be checked.`
                        : 'Generate a setup plan. You will review every task before anything runs.'}
                </p>
              </div>
              <button
                type="button"
                className="primary"
                onClick={generatePlan}
                disabled={action.busy || !ready || unknown.length > 0}
              >
                {running === 'plan' ? (
                  'Generating plan...'
                ) : (
                  <>
                    Generate setup plan
                    <Icon name="arrow" small />
                  </>
                )}
              </button>
            </div>
          </Panel>
          <Panel
            flush
            title="Latest scan"
            subtitle={
              scan.data
                ? `${scan.data.machineName} · ${scan.data.osInfo} · ${formatDate(scan.data.scannedAt)}`
                : undefined
            }
          >
            <Table
              columns={['Software', 'Installed version', 'Status']}
              empty="No software reported."
              rows={
                !scanned
                  ? [
                      <tr key="none">
                        <td colSpan={3} className="muted">
                          Waiting for the first scan from the agent.
                        </td>
                      </tr>,
                    ]
                  : (scan.data?.software.map((item) => (
                      <tr key={`${item.key}-${item.version}`}>
                        <td>
                          <b>{item.name}</b>
                        </td>
                        <td className="mono">
                          {item.status === 'Unknown' ? 'Unknown' : item.version || 'Not installed'}
                        </td>
                        <td>
                          <Badge value={item.status} />
                        </td>
                      </tr>
                    )) ?? null)
              }
            />
          </Panel>
          {history.data?.length ? (
            <Panel flush title="Scan history">
              <Table
                columns={['Scanned at', 'Operating system', 'Entries']}
                rows={history.data.map((item) => (
                  <tr key={item.scanId}>
                    <td>{formatDate(item.scannedAt)}</td>
                    <td className="muted">{item.osInfo}</td>
                    <td>{item.softwareCount}</td>
                  </tr>
                ))}
              />
            </Panel>
          ) : null}
        </>
      ) : null}
    </Page>
  )
}
