import type { ReactNode } from 'react'
import { formatDate, labelOf, timeAgo, toneOf } from '../format'
import type { Tone } from '../format'
import { Icon } from '../icons'
import type { IconName } from '../icons'

export function Tile({ icon, tone = '', small = false }: { icon: IconName; tone?: Tone; small?: boolean }) {
  return (
    <span className={`tile ${tone}${small ? ' sm' : ''}`}>
      <Icon name={icon} small={small} />
    </span>
  )
}

export function Avatar({ name }: { name: string }) {
  const parts = name
    .split('@')[0]
    .split(/[\s._-]+/)
    .filter(Boolean)
  const initials = (parts.length > 1 ? parts[0][0] + parts[1][0] : (parts[0] ?? '?').slice(0, 2)).toUpperCase()
  const color = [...name].reduce((sum, char) => sum + char.charCodeAt(0), 0) % 4
  return (
    <span className={`avatar c${color}`} aria-hidden="true">
      {initials}
    </span>
  )
}

export function Person({ name, detail }: { name: string; detail?: string }) {
  return (
    <div className="person">
      <Avatar name={name} />
      <div>
        <b className="break">{name}</b>
        {detail ? <span className="muted small break">{detail}</span> : null}
      </div>
    </div>
  )
}

export function IconButton({
  icon,
  label,
  onClick,
  danger,
  disabled,
}: {
  icon: IconName
  label: string
  onClick: () => void
  danger?: boolean
  disabled?: boolean
}) {
  return (
    <button
      type="button"
      className={danger ? 'ghost danger' : 'ghost'}
      title={label}
      aria-label={label}
      onClick={onClick}
      disabled={disabled}
    >
      <Icon name={icon} small />
    </button>
  )
}

export function Empty({ icon = 'box', children }: { icon?: IconName; children: ReactNode }) {
  return (
    <div className="empty">
      <Tile icon={icon} tone="neutral" />
      <div>{children}</div>
    </div>
  )
}

interface TableProps {
  columns: string[]
  /** Table rows, or null while they are still loading. */
  rows: ReactNode[] | null
  empty?: string
}

export function Table({ columns, rows, empty = 'Nothing to show yet.' }: TableProps) {
  return (
    <div className="table-wrap">
      <table>
        <thead>
          {/* Headings can repeat (blank action columns), so the position is part of the key. */}
          <tr>
            {columns.map((column, index) => (
              <th key={`${index}-${column}`}>{column}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows === null ? (
            <tr>
              <td colSpan={columns.length} className="muted">
                Loading...
              </td>
            </tr>
          ) : null}
          {rows?.length === 0 ? (
            <tr>
              <td colSpan={columns.length} className="muted">
                {empty}
              </td>
            </tr>
          ) : null}
          {rows}
        </tbody>
      </table>
    </div>
  )
}

export function Stats({ items }: { items: [label: string, value: ReactNode, icon: IconName, tone?: Tone][] }) {
  return (
    <section className="kpis">
      {items.map(([label, value, icon, tone]) => (
        <article key={label} className="panel kpi">
          <Tile icon={icon} tone={tone} />
          <div>
            <b>{value}</b>
            <span className="muted small">{label}</span>
          </div>
        </article>
      ))}
    </section>
  )
}

export function Badge({ value }: { value: string }) {
  return <span className={`badge ${toneOf(value)}`}>{labelOf(value)}</span>
}

export function Progress({ done, total }: { done: number; total: number }) {
  const percent = total ? Math.round((done / total) * 100) : 0
  return (
    <div className="progress" title={`${done} of ${total} tasks completed`}>
      <div>
        <span style={{ width: `${percent}%` }} />
      </div>
      <small>
        {done}/{total}
      </small>
    </div>
  )
}

export function When({ value }: { value: string | null | undefined }) {
  return (
    <time className="muted small nowrap" dateTime={value ?? undefined} title={formatDate(value)}>
      {timeAgo(value)}
    </time>
  )
}

export function Pills<T extends string>({
  label,
  options,
  value,
  onChange,
}: {
  label: string
  options: [value: T, text: string][]
  value: T
  onChange: (value: T) => void
}) {
  return (
    <div className="pills" role="group" aria-label={label}>
      {options.map(([option, text]) => (
        <button key={option} type="button" aria-pressed={option === value} onClick={() => onChange(option)}>
          {text}
        </button>
      ))}
    </div>
  )
}
