import type { Project, ProjectDetail } from '../types'
import { Messages, Page, Panel, Table, useApi } from '../ui'

export default function MyProjectsPage() {
  const projects = useApi<Project[]>('/api/projects')

  return (
    <Page title="My projects" subtitle="Projects assigned to you by an administrator.">
      <Messages error={projects.error} />
      {projects.data?.length === 0 ? <Panel><p>No projects are assigned to this account yet.</p></Panel> : null}
      {projects.data?.map((project) => <ProjectCard key={project.projectId} id={project.projectId} />)}
    </Page>
  )
}

function ProjectCard({ id }: { id: number }) {
  const { data, error } = useApi<ProjectDetail>(`/api/projects/${id}`)
  if (error) return <Messages error={error} />
  if (!data) return <p>Loading...</p>

  return (
    <Panel title={data.name}>
      <p>{data.description}</p>
      {data.instructions ? <p className="instructions">{data.instructions}</p> : null}
      <h3>Required software and settings</h3>
      <Table
        columns={['Item', 'Version', 'Approved source']}
        empty="No requirements configured."
        rows={data.requirements.map((item) => (
          <tr key={item.requirementId}>
            <td>{item.softwareName}</td>
            <td>{item.category === 'Setting' ? 'Setting' : item.versionRule === 'Latest' ? 'Latest approved' : `${item.requiredVersion} (${item.versionRule})`}</td>
            <td>{item.approvedSource}</td>
          </tr>
        ))}
      />
      <h3>Repositories</h3>
      <Table
        columns={['Name', 'URL', 'Branch', 'Dependencies']}
        empty="No repositories."
        rows={data.repositories.map((item) => (
          <tr key={item.repositoryId}>
            <td>{item.name}</td>
            <td className="break">{item.url}</td>
            <td>{item.branch}</td>
            <td>{item.dependencyType}</td>
          </tr>
        ))}
      />
      {data.environmentVariables.length > 0 ? (
        <>
          <h3>Environment variables</h3>
          <p>Your setup plan writes these to a .env file: {data.environmentVariables.map((item) => item.name).join(', ')}</p>
        </>
      ) : null}
    </Panel>
  )
}
