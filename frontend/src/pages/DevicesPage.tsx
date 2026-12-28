import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useSession } from '../auth'
import { Icon } from '../icons'
import type { AgentPackage, Device, PairingCode } from '../types'
import { Badge, Empty, Messages, Page, Panel, Stats, Table, Tile, When } from '../ui'
import { Journey, ScanNotice } from '../onboarding'
import { download, send } from '../api'
import { useAction, useApi } from '../hooks'

export default function DevicesPage() {
  const session = useSession()
  const isDeveloper = session.role === 'Developer'
  const devices = useApi<Device[]>('/api/agent/devices', 5000)
  const action = useAction()

  async function disconnect(device: Device) {
    if (!window.confirm(`Disconnect ${device.machineName}? Its open tasks are skipped and it must be paired again.`))
      return
    if (
      await action.run(
        () => send('/api/agent/disconnect', 'POST', { deviceId: device.deviceId }),
        'Device disconnected.',
      )
    )
      devices.reload()
  }

  async function requestScan(device: Device) {
    if (
      await action.run(
        () => send(`/api/agent/devices/${device.deviceId}/scan-request`, 'POST'),
        'Scan requested. The agent will scan within a minute.',
      )
    )
      devices.reload()
  }

  const list = devices.data
  const count = (status: string) => list?.filter((device) => device.status === status).length ?? 0

  if (isDeveloper) {
    return (
      <Page
        title="Connect your computer"
        subtitle="The Local Agent runs on your Windows computer and carries out the tasks you approve."
      >
        <Messages error={action.error} message={action.message} />
        <Messages error={devices.error} onRetry={devices.reload} />
        <Journey current={0} />
        <div className="grid split">
          <Pairing paired={count('Connected') + count('Disconnected') > 0} />
          <div className="stack">
            {list === null && !devices.error ? (
              <Panel>
                <p className="muted">Loading...</p>
              </Panel>
            ) : null}
            {list?.length === 0 ? (
              <Panel title="Your computer">
                <Empty icon="computer">No computer connected yet.</Empty>
              </Panel>
            ) : null}
            {list?.map((device) => (
              <Panel key={device.deviceId} title="Your computer" actions={<Badge value={device.status} />}>
                <div className="stack">
                  <div className="person">
                    <Tile icon="computer" tone="info" />
                    <div>
                      <b className="break">{device.machineName}</b>
                      <span className="muted small">
                        {device.operatingSystem}
                        {device.agentVersion ? ` · Agent ${device.agentVersion}` : ''}
                      </span>
                    </div>
                  </div>
                  <dl>
                    <dt>Last seen</dt>
                    <dd>
                      <When value={device.lastHeartbeat} />
                    </dd>
                    <dt>Last scan</dt>
                    <dd>{device.scanRequested ? 'Scan pending...' : <When value={device.lastScanAt} />}</dd>
                  </dl>
                  <ScanNotice device={device} />
                  {device.status === 'Revoked' ? null : (
                    <div className="row">
                      <button
                        type="button"
                        onClick={() => requestScan(device)}
                        disabled={action.busy || device.scanRequested || device.status !== 'Connected'}
                      >
                        <Icon name="scan" small />
                        Scan now
                      </button>
                      <button
                        type="button"
                        className="danger"
                        onClick={() => disconnect(device)}
                        disabled={action.busy}
                      >
                        Disconnect
                      </button>
                    </div>
                  )}
                  {device.status === 'Connected' ? (
                    <Link className="button primary" to="/developer/environment">
                      Check environment
                      <Icon name="arrow" small />
                    </Link>
                  ) : null}
                </div>
              </Panel>
            ))}
          </div>
        </div>
      </Page>
    )
  }

  return (
    <Page title="Devices" subtitle="Computers that developers have connected with the Local Agent.">
      <Messages error={action.error} message={action.message} />
      <Messages error={devices.error} onRetry={devices.reload} />
      {list ? (
        <Stats
          items={[
            ['Online', count('Connected'), 'computer', 'good'],
            ['Offline', count('Disconnected'), 'computer', 'warn'],
            ['Disconnected', count('Revoked'), 'close', 'bad'],
          ]}
        />
      ) : null}
      <Panel flush>
        <Table
          columns={['Computer', 'Developer', 'Status', 'Last seen', 'Last scan', 'Agent', '']}
          empty="No devices registered yet."
          rows={
            list?.map((device) => (
              <tr key={device.deviceId}>
                <td>
                  <div className="person">
                    <Tile icon="computer" tone="info" small />
                    <div>
                      <b>{device.machineName}</b>
                      <span className="muted small">{device.operatingSystem}</span>
                    </div>
                  </div>
                </td>
                <td>{device.developerEmail}</td>
                <td>
                  <Badge value={device.status} />
                </td>
                <td>
                  <When value={device.lastHeartbeat} />
                </td>
                <td>
                  {device.scanRequested ? (
                    <span className="muted small">Scan pending...</span>
                  ) : (
                    <When value={device.lastScanAt} />
                  )}
                  {device.status !== 'Revoked' && (device.scanExpired || device.scanIsStale) ? (
                    <div>
                      <span className="badge warn">{device.scanExpired ? 'Scan timed out' : 'Out of date'}</span>
                    </div>
                  ) : null}
                </td>
                <td className="mono">{device.agentVersion || '—'}</td>
                <td className="actions">
                  {device.status === 'Revoked' ? null : (
                    <button
                      type="button"
                      className="sm danger"
                      onClick={() => disconnect(device)}
                      disabled={action.busy}
                    >
                      Disconnect
                    </button>
                  )}
                </td>
              </tr>
            )) ?? (devices.error ? [] : null)
          }
        />
      </Panel>
    </Page>
  )
}

function Pairing({ paired }: { paired: boolean }) {
  const action = useAction()
  const installer = useApi<AgentPackage>('/api/agent/installer')
  const downloading = useAction()
  const [pairing, setPairing] = useState<PairingCode | null>(null)
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    if (!pairing) return undefined
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [pairing])

  const remaining = pairing ? Math.max(0, Math.floor((new Date(pairing.expiresAt).getTime() - now) / 1000)) : 0
  const code = pairing && remaining > 0 ? pairing.code : null
  const command = `dotnet run --project src/DeveloperOnboarding.Agent -- --pair ${code ?? 'CODE'}`

  async function generateCode() {
    const result = await action.run(() => send<PairingCode>('/api/agent/pairing-code', 'POST'))
    if (result) {
      setNow(Date.now())
      setPairing(result.value)
    }
  }

  return (
    <Panel>
      <div className="stack">
        <Messages error={action.error} message={action.message} />
        <Messages error={downloading.error} message={downloading.message} />
        <div className="numbered">
          <span className="n">1</span>
          <div className="stack tight">
            <div>
              <h3>Generate a pairing code</h3>
              <p className="muted small">Works once and expires in 10 minutes.</p>
            </div>
            <div className="row">
              {code ? (
                <>
                  <span className="code">{code}</span>
                  <span className="muted small">
                    Expires in {Math.floor(remaining / 60)}:{String(remaining % 60).padStart(2, '0')}
                  </span>
                  <button type="button" className="sm" onClick={generateCode} disabled={action.busy}>
                    New code
                  </button>
                </>
              ) : (
                <>
                  <button type="button" className="primary" onClick={generateCode} disabled={action.busy}>
                    Generate pairing code
                  </button>
                  {pairing ? <span className="muted small">The previous code expired.</span> : null}
                </>
              )}
            </div>
          </div>
        </div>
        <div className="numbered">
          <span className="n">2</span>
          <div className="stack tight">
            {installer.data?.available ? (
              <>
                <div>
                  <h3>Install the Local Agent</h3>
                  <p className="muted small">
                    Download and open the installer on the computer you want to set up, then enter your pairing code.
                    The agent starts with Windows from then on.
                  </p>
                </div>
                <div className="row">
                  <button
                    type="button"
                    className={code ? 'primary' : ''}
                    disabled={downloading.busy}
                    onClick={() =>
                      downloading.run(
                        () => download('/api/agent/installer/download', 'DevOnboardingAgentSetup.exe'),
                        'Installer downloaded. Open it from your downloads.',
                      )
                    }
                  >
                    <Icon name="computer" small />
                    {downloading.busy ? 'Downloading...' : 'Download installer'}
                  </button>
                  <span className="muted small">{Math.max(1, Math.round(installer.data.sizeBytes / 1048576))} MB</span>
                </div>
                {paired ? (
                  <p className="muted small">
                    Already installed? Open Developer Onboarding Agent from the Start menu and enter the new code.
                  </p>
                ) : null}
              </>
            ) : (
              <>
                <div>
                  <h3>Start the Local Agent</h3>
                  <p className="muted small">Run this command on the computer you want to set up.</p>
                </div>
                <div className="command">
                  <pre>{command}</pre>
                  <button
                    type="button"
                    className="sm"
                    disabled={!code}
                    onClick={() =>
                      action.run(async () => {
                        try {
                          await navigator.clipboard.writeText(command)
                        } catch {
                          throw new Error(
                            'Copying is blocked in this browser. Select the command and copy it manually.',
                          )
                        }
                      }, 'Command copied.')
                    }
                  >
                    <Icon name="copy" small />
                    Copy
                  </button>
                </div>
              </>
            )}
            {paired ? (
              <p className="muted small">
                Pairing the same computer again asks whether to replace its existing connection.
              </p>
            ) : null}
          </div>
        </div>
        <div className="numbered">
          <span className="n">3</span>
          <div>
            <h3>Wait for the connection</h3>
            <p className="muted small">Your computer appears on this page and its first scan starts automatically.</p>
          </div>
        </div>
      </div>
    </Panel>
  )
}
