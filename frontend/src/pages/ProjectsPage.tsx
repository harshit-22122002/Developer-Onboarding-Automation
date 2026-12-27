import { useState } from 'react'
import type { ChangeEvent, SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import type { Project } from '../types'
import { Messages, Page, Panel, Table, send, useAction, useApi } from '../ui'

const EMPTY = { name: '', description: '', instructions: '' }

export default function ProjectsPage() {
  const navigate = useNavigate()
  const projects = useApi<Project[]>('/api/projects')
  const action = useAction()
  const [form, setForm] = useState(EMPTY)
  const set = (field: keyof typeof EMPTY) => (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: event.target.value })

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    const created = await action.run(() => send<Project>('/api/projects', 'POST', form))
    if (created) navigate(`/admin/projects/${created.value.projectId}`)
  }

  return (
    <Page title="Projects" subtitle="Each project defines its repositories, software requirements and developers.">
      <Messages error={action.error || projects.error} />
      <Panel title="New project">
        <form className="form-grid" onSubmit={submit}>
          <label>Name<input value={form.name} onChange={set('name')} required maxLength={150} /></label>
          <label>Description<input value={form.description} onChange={set('description')} maxLength={1000} /></label>
          <label className="wide">Setup instructions<textarea rows={3} value={form.instructions} onChange={set('instructions')} maxLength={4000} /></label>
          <div className="row"><button type="submit" className="primary" disabled={action.busy}>Create project</button></div>
        </form>
      </Panel>
      <Panel title="All projects">
        <Table
          columns={['Name', 'Description', 'Developers', 'Requirements', 'Repositories']}
          rows={projects.data?.map((item) => (
            <tr key={item.projectId}>
              <td><Link to={`/admin/projects/${item.projectId}`}>{item.name}</Link></td>
              <td>{item.description}</td>
              <td>{item.developerCount}</td>
              <td>{item.requirementCount}</td>
              <td>{item.repositoryCount}</td>
            </tr>
          )) ?? null}
        />
      </Panel>
    </Page>
  )
}
