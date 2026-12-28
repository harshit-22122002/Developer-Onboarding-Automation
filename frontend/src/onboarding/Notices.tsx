import type { ReactNode } from 'react'
import type { Device } from '../types'
import { Tile } from '../ui/Display'

/** Explains why a computer cannot be scanned or why its last scan should not be used. */
export function ScanNotice({ device }: { device: Device }) {
  if (device.status === 'Revoked') return null
  const text =
    device.status === 'Disconnected'
      ? `${device.machineName} is offline. Start the Local Agent on it to scan again.`
      : device.scanExpired
        ? 'The last scan request timed out. Check that the Local Agent is running and try again.'
        : device.scanIsStale && !device.scanRequested
          ? 'The last scan is out of date. Scan again before creating a setup plan.'
          : ''
  return text ? (
    <p className="alert warn" role="status">
      {text}
    </p>
  ) : null
}

export function AiCard({ title, source, children }: { title: string; source?: string | null; children: ReactNode }) {
  return (
    <section className="ai">
      <Tile icon="spark" />
      <div className="grow">
        <div className="between">
          <h2>{title}</h2>
          {source ? <span className="chip">{source}</span> : null}
        </div>
        {children}
      </div>
    </section>
  )
}
