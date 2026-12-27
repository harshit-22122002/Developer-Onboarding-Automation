import { useState } from 'react'
import { useSession } from '../auth'
import type { Device, PairingCode } from '../types'
import { Badge, Messages, Page, Panel, Table, formatDate, send, useAction, useApi } from '../ui'

export default function DevicesPage() {
  const session = useSession()
  const isDeveloper = session.role === 'Developer'
  const devices = useApi<Device[]>('/api/agent/devices', 5000)
  const action = useAction()
  const [pairing, setPairing] = useState<PairingCode | null>(null)

  async function generateCode() {
    const result = await action.run(() => send<PairingCode>('/api/agent/pairing-code', 'POST'))
    if (result) setPairing(result.value)
  }

  async function disconnect(device: Device) {
    if (!window.confirm(`Disconnect ${device.machineName}? Its open tasks are skipped and it must be paired again.`)) return
    if (await action.run(() => send('/api/agent/disconnect', 'POST', { deviceId: device.deviceId }), 'Device disconnected.')) devices.reload()
  }

  async function requestScan(device: Device) {
    if (await action.run(() => send(`/api/agent/devices/${device.deviceId}/scan-request`, 'POST'), 'Scan requested. The agent will scan within a minute.')) devices.reload()
  }

  return (
    <Page
      title={isDeveloper ? 'Agent connection' : 'Devices'}
      subtitle={isDeveloper ? 'Connect your Windows computer with the Local Agent.' : 'Computers registered by developers.'}
    >
      <Messages error={action.error || devices.error} message={action.message} />
      {isDeveloper ? (
        <Panel title="Connect a computer">
          <ol>
            <li>Generate a pairing code. It works once and expires after 10 minutes.</li>
            <li>On your computer, start the Local Agent and enter the code:
              <pre>dotnet run --project src/DeveloperOnboarding.Agent -- --pair {pairing?.code ?? 'CODE'}</pre>
            </li>
            <li>The computer appears below and the first environment scan is uploaded.</li>
          </ol>
          <button type="button" className="primary" onClick={generateCode} disabled={action.busy}>Generate pairing code</button>
          {pairing ? (
            <p>Your code: <span className="code">{pairing.code}</span> <span className="muted">expires {formatDate(pairing.expiresAt)}</span></p>
          ) : null}
        </Panel>
      ) : null}
      <Panel title="Registered devices">
        <Table
          columns={['Computer', ...(isDeveloper ? [] : ['Developer']), 'Operating system', 'Status', 'Last heartbeat', 'Last scan', 'Agent', '']}
          empty="No devices registered yet."
          rows={devices.data?.map((device) => (
            <tr key={device.deviceId}>
              <td>{device.machineName}</td>
              {isDeveloper ? null : <td>{device.developerEmail}</td>}
              <td>{device.operatingSystem}</td>
              <td><Badge value={device.status} /></td>
              <td>{formatDate(device.lastHeartbeat)}</td>
              <td>{device.scanRequested ? 'Scan pending...' : formatDate(device.lastScanAt)}</td>
              <td>{device.agentVersion || '—'}</td>
              <td className="row">
                {device.status === 'Revoked' ? null : (
                  <>
                    {isDeveloper ? <button type="button" onClick={() => requestScan(device)}>Scan now</button> : null}
                    <button type="button" className="danger" onClick={() => disconnect(device)}>Disconnect</button>
                  </>
                )}
              </td>
            </tr>
          )) ?? null}
        />
      </Panel>
    </Page>
  )
}
