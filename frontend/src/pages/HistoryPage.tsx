import { useState } from 'react'
import { useSession } from '../auth'
import type { ActivityItem } from '../types'
import { Activity } from '../onboarding'
import { Messages, Page, Panel, Pills } from '../ui'
import { useApi } from '../hooks'

const TYPES: [string, string][] = [
  ['', 'All'],
  ['Approval', 'Approvals'],
  ['Execution', 'Executions'],
  ['Plan', 'Plans'],
  ['Scan', 'Scans'],
  ['Device', 'Devices'],
]

export default function HistoryPage() {
  const [type, setType] = useState('')
  const history = useApi<ActivityItem[]>(type ? `/api/history?type=${encodeURIComponent(type)}` : '/api/history')
  const isAdmin = useSession().role === 'Admin'

  return (
    <Page title="History" subtitle="A timeline of approvals, scans and setup activity.">
      <Messages error={history.error} onRetry={history.reload} />
      <Pills label="Filter activity" options={TYPES} value={type} onChange={setType} />
      {history.error && !history.data ? null : (
        <Panel>
          <Activity items={history.data} showDeveloper={isAdmin} />
        </Panel>
      )}
    </Page>
  )
}
