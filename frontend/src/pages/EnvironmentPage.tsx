import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import type { Device, EnvironmentAnalysis, Project, Scan, ScanSummary } from '../types'
import { Badge, Messages, Page, Panel, Table, formatDate, send, useAction, useApi } from '../ui'

export default function EnvironmentPage() {
  const navigate = useNavigate()
  const devices = useApi<Device[]>('/api/agent/devices', 5000)
  const projects = useApi<Project[]>('/api/projects')
  const [deviceChoice, setDeviceChoice] = useState('')
  const [projectChoice, setProjectChoice] = useState('')
  const [analysis, setAnalysis] = useState<EnvironmentAnalysis | null>(null)
  const action = useAction()

  const active = devices.data?.filter((device) => device.status !== 'Revoked') ?? []
  const device = active.find((item) => String(item.deviceId) === deviceChoice) ?? active[0]
  const projectId = projectChoice || projects.data?.[0]?.projectId || ''
  const scanned = Boolean(device?.lastScanAt)
  const scan = useApi<Scan>(scanned ? `/api/environment/${device.deviceId}` : null, 5000)
  const history = useApi<ScanSummary[]>(scanned ? `/api/environment/${device.deviceId}/history` : null, 10000)

  // An analysis is only shown for the computer, project and scan it was made from.
  const shown = analysis && device && analysis.deviceId === device.deviceId && analysis.projectId === Number(projectId)
    && analysis.scanId === scan.data?.scanId ? analysis : null

  async function analyze() {
    const result = await action.run(() => send<EnvironmentAnalysis>('/api/ai/analyze-environment', 'POST', { deviceId: device.deviceId, projectId: Number(projectId) }))
    if (result) setAnalysis(result.value)
  }

  async function generatePlan() {
    if (await action.run(() => send('/api/ai/generate-plan', 'POST', { deviceId: device.deviceId, projectId: Number(projectId) }))) {
      navigate('/developer/plan')
    }
  }

  async function requestScan() {
    if (await action.run(() => send(`/api/agent/devices/${device.deviceId}/scan-request`, 'POST'), 'Scan requested. Results appear within a minute.')) devices.reload()
  }

  return (
    <Page title="Environment scan" subtitle="Installed software found by the Local Agent.">
      <Messages error={action.error || devices.error || projects.error || scan.error || history.error} message={action.message} />
      {devices.data && !device ? (
        <Panel><p>No computer is connected. <Link to="/developer/agent">Connect one first.</Link></p></Panel>
      ) : null}
      {device ? (
        <>
          <Panel>
            <div className="form-row">
              <label>Computer
                <select value={device.deviceId} onChange={(event) => setDeviceChoice(event.target.value)}>
                  {active.map((item) => <option key={item.deviceId} value={item.deviceId}>{item.machineName} ({item.status})</option>)}
                </select>
              </label>
              <label>Project
                <select value={projectId} onChange={(event) => setProjectChoice(event.target.value)}>
                  {projects.data?.map((item) => <option key={item.projectId} value={item.projectId}>{item.name}</option>)}
                </select>
              </label>
              <button type="button" onClick={requestScan} disabled={action.busy || device.scanRequested}>{device.scanRequested ? 'Scan pending...' : 'Scan now'}</button>
              <button type="button" onClick={analyze} disabled={action.busy || !projectId || !scanned}>Analyse with AI</button>
              <button type="button" className="primary" onClick={generatePlan} disabled={action.busy || !projectId || !scanned}>Generate setup plan</button>
            </div>
          </Panel>
          {shown ? (
            <Panel title={`AI environment analysis · ${shown.actionsRequired} action(s) required`}>
              <p>{shown.summary}</p>
              <p className="muted">Source: {shown.source}</p>
              <Table
                columns={['Software', 'Required', 'Installed', 'Status', 'Recommendation']}
                rows={shown.items.map((item) => (
                  <tr key={item.softwareKey}>
                    <td>{item.software}</td>
                    <td>{item.versionRule === 'Latest' ? 'Latest' : `${item.requiredVersion} (${item.versionRule})`}</td>
                    <td>{item.installedVersion || '—'}</td>
                    <td><Badge value={item.status} /></td>
                    <td>{item.recommendation}</td>
                  </tr>
                ))}
              />
            </Panel>
          ) : null}
          <Panel title={scan.data ? `Latest scan · ${formatDate(scan.data.scannedAt)}` : 'Latest scan'}>
            {scan.data ? <p className="muted">{scan.data.machineName} · {scan.data.osInfo}</p> : null}
            <Table
              columns={['Software', 'Installed version', 'Status']}
              empty="No software reported."
              rows={!scanned ? [<tr key="none"><td colSpan={3}>Waiting for the first scan from the agent.</td></tr>] : scan.data?.software.map((item) => (
                <tr key={`${item.key}-${item.version}`}>
                  <td>{item.name}</td>
                  <td>{item.version || 'Not installed'}</td>
                  <td><Badge value={item.status} /></td>
                </tr>
              )) ?? null}
            />
          </Panel>
          {history.data?.length ? (
            <Panel title="Scan history">
              <Table
                columns={['Scanned at', 'Operating system', 'Entries']}
                rows={history.data.map((item) => (
                  <tr key={item.scanId}>
                    <td>{formatDate(item.scannedAt)}</td>
                    <td>{item.osInfo}</td>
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
