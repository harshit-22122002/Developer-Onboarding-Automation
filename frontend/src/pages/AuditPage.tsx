import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { useApi } from '../hooks'
import type { AuditEntry, AuditPage as AuditResult } from '../types'
import { Badge, Messages, Page, Panel, Table, When } from '../ui'

const TYPES = [
  'Account',
  'Assignment',
  'Developer',
  'Device',
  'Environment variable',
  'Project',
  'Repository',
  'Requirement',
]

const fieldName = (field: string) => field.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase()

function Changes({ entry }: { entry: AuditEntry }) {
  if (!entry.changes.length) return <span className="muted">—</span>
  return (
    <ul className="audit-changes">
      {entry.changes.map((change) => (
        <li key={change.field} className="small break">
          <b>{fieldName(change.field)}</b>:{' '}
          {change.before === change.after ? 'changed' : `${change.before || 'empty'} → ${change.after || 'empty'}`}
        </li>
      ))}
    </ul>
  )
}

export default function AuditPage() {
  const [type, setType] = useState('')
  const [draft, setDraft] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const query = new URLSearchParams({ page: String(page) })
  if (type) query.set('type', type)
  if (search) query.set('search', search)
  const audit = useApi<AuditResult>(`/api/audit?${query}`)
  const data = audit.data
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSearch(draft.trim())
    setPage(1)
  }

  return (
    <Page title="Audit log" subtitle="Who changed accounts, projects and settings, and who viewed secret values.">
      <Messages error={audit.error} onRetry={audit.reload} />
      <form className="row audit-filters" onSubmit={submit} role="search">
        <select
          aria-label="Filter by type"
          value={type}
          onChange={(event) => {
            setType(event.target.value)
            setPage(1)
          }}
        >
          <option value="">All types</option>
          {(data?.entityTypes ?? TYPES).map((item) => (
            <option key={item} value={item}>
              {item}
            </option>
          ))}
        </select>
        <input
          type="search"
          aria-label="Search audit log"
          placeholder="Search by person or item"
          maxLength={100}
          value={draft}
          onChange={(event) => setDraft(event.target.value)}
        />
        <button type="submit">Search</button>
      </form>
      <Panel flush>
        <Table
          columns={['When', 'Who', 'Action', 'Item', 'Changes', 'IP address']}
          empty="No audit entries found."
          rows={
            data?.entries.map((entry) => (
              <tr key={entry.auditEntryId}>
                <td>
                  <When value={entry.occurredAt} />
                </td>
                <td className="break">{entry.actor}</td>
                <td>
                  <Badge value={entry.action} />
                </td>
                <td>
                  <b className="break">{entry.target}</b>
                  <div className="muted small">{entry.entityType}</div>
                </td>
                <td>
                  <Changes entry={entry} />
                </td>
                <td className="mono small">{entry.ipAddress ?? '—'}</td>
              </tr>
            )) ?? (audit.error ? [] : null)
          }
        />
      </Panel>
      {data && data.total > data.pageSize ? (
        <div className="row">
          <button type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}>
            Previous
          </button>
          <span className="muted small">
            Page {page} of {pages} · {data.total} entries
          </span>
          <button type="button" disabled={page >= pages} onClick={() => setPage(page + 1)}>
            Next
          </button>
        </div>
      ) : null}
    </Page>
  )
}
