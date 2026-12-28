import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { send } from '../api'
import { useAction, useApi } from '../hooks'
import { ProjectForm } from '../ProjectDrawer'
import type { Catalog, Developer, ProjectDetail } from '../types'
import { Messages, Page, Panel, Warnings } from '../ui'
import { AssignedDevelopers } from './project/AssignedDevelopers'
import { EnvironmentVariables } from './project/EnvironmentVariables'
import { Repositories } from './project/Repositories'
import { Requirements } from './project/Requirements'
import type { SectionProps } from './project/section'

const TABS = ['software', 'repositories', 'environment', 'developers', 'settings'] as const
type Tab = (typeof TABS)[number]

export default function ProjectDetailPage() {
  const { id = '' } = useParams()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const project = useApi<ProjectDetail>(`/api/projects/${id}`)
  const catalog = useApi<Catalog>('/api/catalog')
  const developers = useApi<Developer[]>('/api/developers')
  const action = useAction()
  const requested = params.get('tab') as Tab
  const tab: Tab = TABS.includes(requested) ? requested : 'software'

  const section: SectionProps = {
    projectId: id,
    action,
    reload: project.reload,
    saved: (message) => {
      action.notify(message)
      project.reload()
    },
    mutate: async (work, message) => {
      const result = await action.run(work, message)
      if (result) project.reload()
      return Boolean(result)
    },
  }

  function show(next: Tab) {
    action.clear()
    setParams(next === 'software' ? {} : { tab: next }, { replace: true })
  }

  async function removeProject() {
    if (!window.confirm('Delete this project? Projects with setup plans are archived instead.')) return
    if (await action.run(() => send(`/api/projects/${id}`, 'DELETE'))) navigate('/admin/projects')
  }

  const data = project.data
  const tabs: [Tab, string, number][] = data
    ? [
        ['software', 'Software', data.requirements.length],
        ['repositories', 'Repositories', data.repositories.length],
        ['environment', 'Environment variables', data.environmentVariables.length],
        ['developers', 'Developers', data.developers.length],
        ['settings', 'Settings', 0],
      ]
    : []

  return (
    <Page
      back={['/admin/projects', 'All projects']}
      title={data?.name ?? 'Project'}
      subtitle={data?.description}
      actions={
        data && tab !== 'settings' ? (
          <button type="button" onClick={() => show('settings')}>
            Edit details
          </button>
        ) : null
      }
    >
      <Messages error={action.error} message={action.message} />
      <Messages
        error={project.error || catalog.error || developers.error}
        onRetry={() => {
          project.reload()
          catalog.reload()
          developers.reload()
        }}
      />
      {data && catalog.data ? (
        <>
          <Warnings title="Software conflicts for assigned developers" items={data.warnings} />
          <div className="tabs" role="tablist" aria-label="Project sections">
            {tabs.map(([key, label, count]) => (
              <button key={key} type="button" role="tab" aria-selected={key === tab} onClick={() => show(key)}>
                {label}
                {count ? <em>{count}</em> : null}
              </button>
            ))}
          </div>
          <div role="tabpanel" className="stack">
            {tab === 'software' ? (
              <Requirements {...section} items={data.requirements} catalog={catalog.data} projectName={data.name} />
            ) : null}
            {tab === 'repositories' ? (
              <Repositories
                {...section}
                items={data.repositories}
                catalog={catalog.data}
                projectFolder={data.folderName}
              />
            ) : null}
            {tab === 'environment' ? (
              <EnvironmentVariables
                {...section}
                items={data.environmentVariables}
                hasRepositories={data.repositories.length > 0}
              />
            ) : null}
            {tab === 'developers' ? (
              <AssignedDevelopers {...section} items={data.developers} developers={developers.data ?? []} />
            ) : null}
            {tab === 'settings' ? (
              <>
                <ProjectForm
                  key={`${data.projectId}-${data.revision}`}
                  project={data}
                  onReload={project.reload}
                  onSaved={() => section.saved('Project saved.')}
                />
                <Panel className="danger-zone">
                  <div className="between">
                    <div>
                      <h2>Delete project</h2>
                      <p className="muted small">Projects with setup history are archived so logs stay intact.</p>
                    </div>
                    <button type="button" className="danger" onClick={removeProject} disabled={action.busy}>
                      Delete project
                    </button>
                  </div>
                </Panel>
              </>
            ) : null}
          </div>
        </>
      ) : project.error || catalog.error ? null : (
        <p className="muted">Loading...</p>
      )}
    </Page>
  )
}
