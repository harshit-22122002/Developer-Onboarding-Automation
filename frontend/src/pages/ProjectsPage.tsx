import { useState } from 'react'
import type { ChangeEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { Icon } from '../icons'
import type { AdminDashboardData, Project } from '../types'
import { Drawer, Empty, Messages, Page, Panel, Progress, Tile, send, useAction, useApi } from '../ui'
import type { Tone } from '../ui'

const EMPTY = { name: '', description: '', instructions: '' }
const TONES: Tone[] = ['', 'info', 'good', 'warn']

export default function ProjectsPage() {
  const navigate = useNavigate()
  const projects = useApi<Project[]>('/api/projects')
  const dashboard = useApi<AdminDashboardData>('/api/dashboard/admin')
  const action = useAction()
  const [params, setParams] = useSearchParams()
  const [open, setOpen] = useState(params.has('new'))
  const [form, setForm] = useState(EMPTY)
  const set = (field: keyof typeof EMPTY) => (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: event.target.value })

  function close() {
    setOpen(false)
    setForm(EMPTY)
    action.clear()
    if (params.has('new')) setParams({}, { replace: true })
  }

  async function submit() {
    const created = await action.run(() => send<Project>('/api/projects', 'POST', form))
    if (created) navigate(`/admin/projects/${created.value.projectId}`)
  }

  return (
    <Page
      title="Projects"
      subtitle="Each project defines the software, repositories and environment variables a developer needs."
      actions={<button type="button" className="primary" onClick={() => setOpen(true)}><Icon name="plus" small />New project</button>}
    >
      <Messages error={projects.error} />
      {projects.data === null && !projects.error ? <p className="muted">Loading...</p> : null}
      {projects.data?.length === 0 ? <Panel><Empty icon="folder">No projects yet. Create one to get started.</Empty></Panel> : null}
      <div className="grid three">
        {projects.data?.map((item, index) => {
          const progress = dashboard.data?.projectProgress.find((entry) => entry.projectId === item.projectId)
          return (
            <Link key={item.projectId} className="panel project-card" to={`/admin/projects/${item.projectId}`}>
              <div className="between">
                <Tile icon="folder" tone={TONES[index % TONES.length]} />
                {item.developerCount === 0 ? <span className="badge neutral">No developers</span> : null}
              </div>
              <div>
                <h2>{item.name}</h2>
                <p className="muted">{item.description || 'No description.'}</p>
              </div>
              {progress?.totalTasks ? <Progress done={progress.completedTasks} total={progress.totalTasks} /> : dashboard.data ? <span className="muted small">No setup tasks yet</span> : null}
              <div className="stats3">
                <div><b>{item.developerCount}</b><span className="muted small">Developers</span></div>
                <div><b>{item.requirementCount}</b><span className="muted small">Software</span></div>
                <div><b>{item.repositoryCount}</b><span className="muted small">Repositories</span></div>
              </div>
            </Link>
          )
        })}
      </div>
      {open ? (
        <Drawer title="New project" submitLabel="Create project" action={action} onClose={close} onSubmit={submit}>
          <label>Project name<input value={form.name} onChange={set('name')} required maxLength={150} /></label>
          <label>Description<input value={form.description} onChange={set('description')} maxLength={1000} /></label>
          <label>Setup instructions<textarea rows={4} value={form.instructions} onChange={set('instructions')} maxLength={4000} placeholder="Anything developers should know" /></label>
          <p className="muted small">You can add software, repositories and environment variables next.</p>
        </Drawer>
      ) : null}
    </Page>
  )
}
