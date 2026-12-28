import { Link } from 'react-router-dom'
import { Icon } from '../icons'
import type { DeveloperDashboardData, Device, Project } from '../types'
import { Activity, Journey, journeyStep, withComputer } from '../onboarding'
import { Badge, Messages, Page, Panel, Progress, Stats, Tile } from '../ui'
import { plural } from '../format'
import { useApi } from '../hooks'
import type { DeveloperProgress } from '../onboarding'

interface NextStep {
  title: string
  detail: string
  link?: [path: string, label: string]
}

function nextStep(summary: DeveloperProgress): NextStep {
  if (summary.assignedProjects === 0)
    return { title: 'Waiting for a project', detail: 'Ask your administrator to assign a project to your account.' }
  if (summary.onboardingStatus === 'Completed')
    return {
      title: 'Your onboarding is complete',
      detail: 'Your computer has everything your projects need.',
      link: ['/developer/projects', 'View my projects'],
    }
  if (!summary.hasComputer)
    return {
      title: 'Connect your computer',
      detail: 'Pair the Local Agent so we can check what is installed.',
      link: ['/developer/agent', 'Connect computer'],
    }
  if (summary.connectedDevices === 0 && summary.totalTasks === 0)
    return {
      title: 'Start the Local Agent',
      detail: 'Your computer is paired but offline. Start the Local Agent on it to continue.',
      link: ['/developer/agent', 'View computer'],
    }
  if (summary.outdatedPlans > 0)
    return {
      title: 'Your setup plan is out of date',
      detail: 'Your administrator changed the project. Generate a new setup plan to continue.',
      link: ['/developer/plan', 'Review setup plan'],
    }
  if (summary.totalTasks === 0)
    return {
      title: 'Check your environment',
      detail: 'See what your project needs and generate a setup plan.',
      link: ['/developer/environment', 'Check environment'],
    }
  if (summary.awaitingApproval > 0)
    return {
      title: `Review ${plural(summary.awaitingApproval, 'task')} waiting for your approval`,
      detail: 'Your setup plan is ready. Nothing is installed on your computer until you approve it.',
      link: ['/developer/plan', 'Review setup plan'],
    }
  if (summary.failedTasks > 0)
    return {
      title: `${plural(summary.failedTasks, 'task')} failed`,
      detail: 'Open the failed tasks to see what went wrong and retry them.',
      link: ['/developer/progress', 'Check failed tasks'],
    }
  return {
    title: 'Setup is underway',
    detail: 'Follow the approved tasks as they run on your computer.',
    link: ['/developer/progress', 'View progress'],
  }
}

export default function DeveloperDashboard() {
  const summary = useApi<DeveloperDashboardData>('/api/dashboard/developer', 10000)
  const devices = useApi<Device[]>('/api/agent/devices', 10000)
  const error = summary.error || devices.error
  const data = summary.data && (devices.data || devices.error) ? withComputer(summary.data, devices.data) : null
  const projects = useApi<Project[]>('/api/projects')
  const next = data ? nextStep(data) : null
  const percent = data?.totalTasks ? Math.round((data.completedTasks / data.totalTasks) * 100) : 0

  return (
    <Page
      title="Welcome back"
      subtitle={data ? `Employee code ${data.employeeCode} · Let’s get your computer ready.` : ''}
      actions={data ? <Badge value={data.onboardingStatus} /> : null}
    >
      <Messages
        error={error || projects.error}
        onRetry={() => {
          summary.reload()
          devices.reload()
          projects.reload()
        }}
      />
      {data && next ? (
        <>
          <section className="hero">
            <div>
              <div className="eyebrow">Next step</div>
              <h2>{next.title}</h2>
              <p>{next.detail}</p>
              {next.link ? (
                <Link className="button white" to={next.link[0]}>
                  {next.link[1]}
                  <Icon name="arrow" small />
                </Link>
              ) : null}
            </div>
            {data.totalTasks ? (
              <div
                className="ring"
                title={`${data.completedTasks} of ${data.totalTasks} tasks completed`}
                style={{ background: `conic-gradient(#fff 0 ${percent}%, rgba(255,255,255,.25) ${percent}% 100%)` }}
              >
                <span>{percent}%</span>
              </div>
            ) : null}
          </section>
          <Journey current={journeyStep(data)} summary={data} />
          <Stats
            items={[
              ['Assigned projects', data.assignedProjects, 'folder'],
              ['Computers online', data.connectedDevices, 'computer', 'good'],
              ['Awaiting approval', data.awaitingApproval, 'shield', 'warn'],
              ['Failed tasks', data.failedTasks, 'alert', data.failedTasks ? 'bad' : 'neutral'],
            ]}
          />
          <div className="grid two">
            <Panel title="Your projects" actions={<Link to="/developer/projects">Details</Link>}>
              <div className="stack">
                {projects.data?.length === 0 ? (
                  <p className="muted">No projects are assigned to this account yet.</p>
                ) : null}
                {projects.data?.map((project) => (
                  <div className="person" key={project.projectId}>
                    <Tile icon="folder" />
                    <div>
                      <b>{project.name}</b>
                      <span className="muted small">
                        {plural(project.requirementCount, 'requirement')} · {project.repositoryCount}{' '}
                        {project.repositoryCount === 1 ? 'repository' : 'repositories'}
                      </span>
                    </div>
                  </div>
                ))}
                {data.totalTasks ? <Progress done={data.completedTasks} total={data.totalTasks} /> : null}
              </div>
            </Panel>
            <Panel title="Recent activity" actions={<Link to="/developer/history">History</Link>}>
              <Activity items={data.recentActivity.slice(0, 5)} showDeveloper={false} />
            </Panel>
          </div>
        </>
      ) : error ? null : (
        <p className="muted">Loading...</p>
      )}
    </Page>
  )
}
