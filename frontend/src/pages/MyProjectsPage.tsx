import { Link } from 'react-router-dom'
import { Icon } from '../icons'
import type { Project, ProjectDetail } from '../types'
import { Empty, Messages, Page, Panel, Tile, Warnings } from '../ui'
import { useApi } from '../hooks'

export default function MyProjectsPage() {
  const projects = useApi<Project[]>('/api/projects')

  return (
    <Page title="My projects" subtitle="Projects your administrator has assigned to you.">
      <Messages error={projects.error} onRetry={projects.reload} />
      {projects.data === null && !projects.error ? <p className="muted">Loading...</p> : null}
      {projects.data?.length === 0 ? (
        <Panel>
          <Empty icon="folder">No projects are assigned to this account yet.</Empty>
        </Panel>
      ) : null}
      {projects.data?.map((project) => (
        <ProjectCard key={project.projectId} id={project.projectId} />
      ))}
    </Page>
  )
}

function ProjectCard({ id }: { id: number }) {
  const { data, error, reload } = useApi<ProjectDetail>(`/api/projects/${id}`)
  if (error) return <Messages error={error} onRetry={reload} />
  if (!data) return <p className="muted">Loading...</p>

  return (
    <Panel>
      <div className="stack">
        <div className="between">
          <div className="person">
            <Tile icon="folder" />
            <div>
              <h2>{data.name}</h2>
              {data.description ? <span className="muted small">{data.description}</span> : null}
            </div>
          </div>
          <Link className="button primary" to={`/developer/environment?project=${data.projectId}`}>
            Set up this project
            <Icon name="arrow" small />
          </Link>
        </div>
        <Warnings items={data.warnings} />
        {data.instructions ? <p className="muted instructions">{data.instructions}</p> : null}
        <div className="grid three">
          <div className="stack tight">
            <h3>Software</h3>
            {data.requirements.length ? (
              <div className="row">
                {data.requirements.map((item) => (
                  <span key={item.requirementId} className="chip" title={item.approvedSource}>
                    {item.softwareName}
                    {item.category === 'Setting' || item.versionRule === 'Latest'
                      ? ''
                      : ` ${item.requiredVersion}${item.versionRule === 'Minimum' ? '+' : ''}`}
                  </span>
                ))}
              </div>
            ) : (
              <span className="muted small">No requirements configured.</span>
            )}
          </div>
          <div className="stack tight">
            <h3>Repositories</h3>
            {data.repositories.length ? (
              data.repositories.map((item) => (
                <div key={item.repositoryId}>
                  <span className="chip">
                    <Icon name="git" small />
                    {item.name} · {item.branch}
                    {item.dependencyType === 'None' ? '' : ` · ${item.dependencyType}`}
                  </span>
                  <div className="muted small mono break">{item.url}</div>
                </div>
              ))
            ) : (
              <span className="muted small">No repositories.</span>
            )}
          </div>
          <div className="stack tight">
            <h3>Environment variables</h3>
            {data.environmentVariables.length ? (
              <>
                <div className="row">
                  {data.environmentVariables.map((item) => (
                    <span key={item.environmentVariableId} className="chip mono">
                      {item.name}
                    </span>
                  ))}
                </div>
                <span className="muted small">Your setup plan writes these to a .env file.</span>
              </>
            ) : (
              <span className="muted small">None.</span>
            )}
          </div>
        </div>
      </div>
    </Panel>
  )
}
