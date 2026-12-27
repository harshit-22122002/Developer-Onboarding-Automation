import type { ActivityItem } from '../types'
import { Activity, Messages, Page, Panel, useApi } from '../ui'

export default function HistoryPage() {
  const history = useApi<ActivityItem[]>('/api/history')

  return (
    <Page title="Onboarding history" subtitle="Device connections, scans, plans, approvals and task results.">
      <Messages error={history.error} />
      <Panel>
        <Activity items={history.data} />
      </Panel>
    </Page>
  )
}
