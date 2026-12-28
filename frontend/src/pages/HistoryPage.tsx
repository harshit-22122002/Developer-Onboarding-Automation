import { useState } from 'react'
import { useSession } from '../auth'
import type { ActivityItem } from '../types'
import { Activity, Messages, Page, Panel, Pills, useApi } from '../ui'

const TYPES: [string, string][] = [['', 'All'], ['Approval', 'Approvals'], ['Execution', 'Executions'], ['Plan', 'Plans'], ['Scan', 'Scans'], ['Device', 'Devices']]

export default function HistoryPage() {
  const [type, setType] = useState('')
  const history = useApi<ActivityItem[]>(type ? `/api/history?type=${encodeURIComponent(type)}` : '/api/history')
  const isAdmin = useSession().role === 'Admin'

  return (
    <Page title="History" subtitle="A timeline of approvals, scans and setup activity.">
      <Messages error={history.error} />
      <Pills label="Filter activity" options={TYPES} value={type} onChange={setType} />
      <Panel>
        <Activity items={history.data} showDeveloper={isAdmin} />
      </Panel>
    </Page>
  )
}
