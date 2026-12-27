import { Link } from 'react-router-dom'
import type { DeveloperDashboardData } from '../types'
import { Activity, Badge, Messages, Page, Panel, Progress, Stats, useApi } from '../ui'

export default function DeveloperDashboard() {
  const { data, error } = useApi<DeveloperDashboardData>('/api/dashboard/developer', 10000)

  return (
    <Page title="My onboarding" subtitle={data ? `Employee code ${data.employeeCode}` : ''}>
      <Messages error={error} />
      {data ? (
        <>
          <Stats items={[
            ['Onboarding status', <Badge key="status" value={data.onboardingStatus} />],
            ['Assigned projects', data.assignedProjects],
            ['Connected devices', data.connectedDevices],
            ['Awaiting approval', data.awaitingApproval],
            ['Completed tasks', data.completedTasks],
            ['Failed tasks', data.failedTasks],
          ]} />
          <Panel title="Overall progress">
            <Progress done={data.completedTasks} total={data.totalTasks} />
          </Panel>
          <Panel title="Next step">
            <NextStep summary={data} />
          </Panel>
          <Panel title="Recent activity">
            <Activity items={data.recentActivity} />
          </Panel>
        </>
      ) : null}
    </Page>
  )
}

function NextStep({ summary }: { summary: DeveloperDashboardData }) {
  if (summary.assignedProjects === 0) return <p>Ask your administrator to assign a project to your account.</p>
  if (summary.onboardingStatus === 'Completed') return <p>Your onboarding is complete.</p>
  if (summary.connectedDevices === 0) return <p><Link to="/developer/agent">Connect your computer</Link> with the Local Agent.</p>
  if (summary.totalTasks === 0) return <p><Link to="/developer/environment">Analyse your environment</Link> and generate a setup plan.</p>
  if (summary.awaitingApproval > 0) return <p><Link to="/developer/plan">Review {summary.awaitingApproval} task(s)</Link> waiting for your approval.</p>
  if (summary.failedTasks > 0) return <p><Link to="/developer/progress">Check the failed tasks</Link> and their error analysis.</p>
  return <p><Link to="/developer/progress">Follow the execution progress</Link>.</p>
}
