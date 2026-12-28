import { useState } from 'react'
import type { ChangeEvent, SubmitEvent } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import type { AssignedDeveloper, Catalog, CatalogOption, Developer, EnvironmentVariable, ProjectDetail, Repository, Requirement } from '../types'
import { Badge, Messages, Page, Panel, Table, formatDate, send, useAction, useApi } from '../ui'

/** Runs a change, reloads the project when it succeeds, and resolves to a truthy value on success. */
type Mutate = (work: () => Promise<unknown>, message: string) => Promise<unknown>

export default function ProjectDetailPage() {
  const { id = '' } = useParams()
  const navigate = useNavigate()
  const project = useApi<ProjectDetail>(`/api/projects/${id}`)
  const catalog = useApi<Catalog>('/api/catalog')
  const developers = useApi<Developer[]>('/api/developers')
  const action = useAction()

  const mutate: Mutate = async (work, message) => {
    const result = await action.run(work, message)
    if (result) project.reload()
    return result
  }

  async function removeProject() {
    if (!window.confirm('Delete this project? Projects with setup plans are archived instead.')) return
    if (await action.run(() => send(`/api/projects/${id}`, 'DELETE'))) navigate('/admin/projects')
  }

  const data = project.data

  return (
    <Page
      title={data?.name ?? 'Project'}
      subtitle={data?.description}
      actions={<button type="button" className="danger" onClick={removeProject}>Delete project</button>}
    >
      <Messages error={action.error || project.error || catalog.error || developers.error} message={action.message} />
      {data && catalog.data ? (
        <>
          <ProjectForm key={data.projectId} project={data} busy={action.busy} onSave={(body) => mutate(() => send(`/api/projects/${id}`, 'PUT', body), 'Project saved.')} />
          <Requirements projectId={id} items={data.requirements} catalog={catalog.data} busy={action.busy} mutate={mutate} />
          <Repositories projectId={id} items={data.repositories} catalog={catalog.data} busy={action.busy} mutate={mutate} />
          <EnvironmentVariables projectId={id} items={data.environmentVariables} hasRepositories={data.repositories.length > 0} busy={action.busy} mutate={mutate} />
          <AssignedDevelopers projectId={id} items={data.developers} developers={developers.data ?? []} busy={action.busy} mutate={mutate} />
        </>
      ) : null}
    </Page>
  )
}

type ProjectDetails = Pick<ProjectDetail, 'name' | 'description' | 'instructions'>

function ProjectForm({ project, busy, onSave }: { project: ProjectDetail; busy: boolean; onSave: (body: ProjectDetails) => void }) {
  const [form, setForm] = useState<ProjectDetails>({ name: project.name, description: project.description, instructions: project.instructions })
  const set = (field: keyof ProjectDetails) => (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: event.target.value })

  return (
    <Panel title="Details">
      <form className="form-grid" onSubmit={(event) => { event.preventDefault(); onSave(form) }}>
        <label>Name<input value={form.name} onChange={set('name')} required maxLength={150} /></label>
        <label>Description<input value={form.description} onChange={set('description')} maxLength={1000} /></label>
        <label className="wide">Setup instructions<textarea rows={3} value={form.instructions} onChange={set('instructions')} maxLength={4000} /></label>
        <div className="row"><button type="submit" className="primary" disabled={busy}>Save details</button></div>
      </form>
    </Panel>
  )
}

const EMPTY_REQUIREMENT = { category: 'Software', softwareKey: '', requiredVersion: '', versionRule: 'Minimum', approvedSource: '' }

interface RequirementsProps {
  projectId: string
  items: Requirement[]
  catalog: Catalog
  busy: boolean
  mutate: Mutate
}

function Requirements({ projectId, items, catalog, busy, mutate }: RequirementsProps) {
  const [editingId, setEditingId] = useState<number | null>(null)
  const [form, setForm] = useState(EMPTY_REQUIREMENT)
  const isSetting = form.category === 'Setting'
  const options: CatalogOption[] = isSetting ? catalog.settings : catalog.software

  function reset() {
    setEditingId(null)
    setForm(EMPTY_REQUIREMENT)
  }

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    const body = isSetting ? { category: 'Setting', softwareKey: form.softwareKey } : form
    const saved = await mutate(
      () => (editingId
        ? send(`/api/requirements/${editingId}`, 'PUT', body)
        : send(`/api/projects/${projectId}/requirements`, 'POST', body)),
      editingId ? 'Requirement updated. Affected tasks need a new approval.' : 'Requirement added.',
    )
    if (saved) reset()
  }

  return (
    <Panel title="Software requirements">
      <form className="form-row" onSubmit={submit}>
        <label>Type
          <select value={form.category} onChange={(event) => setForm({ ...EMPTY_REQUIREMENT, category: event.target.value })} disabled={Boolean(editingId)}>
            <option value="Software">Software</option>
            <option value="Setting">Environment setting</option>
          </select>
        </label>
        <label>{isSetting ? 'Setting' : 'Software'}
          <select value={form.softwareKey} onChange={(event) => setForm({ ...form, softwareKey: event.target.value })} required disabled={Boolean(editingId)}>
            <option value="">Select...</option>
            {options.map((option) => <option key={option.key} value={option.key}>{option.name}</option>)}
          </select>
        </label>
        {isSetting ? null : (
          <>
            <label>Version rule
              <select value={form.versionRule} onChange={(event) => setForm({ ...form, versionRule: event.target.value })}>
                {catalog.versionRules.map((rule) => <option key={rule}>{rule}</option>)}
              </select>
            </label>
            <label>Version
              <input value={form.requiredVersion} onChange={(event) => setForm({ ...form, requiredVersion: event.target.value })} placeholder="e.g. 20.x or 8.0" required={form.versionRule !== 'Latest'} disabled={form.versionRule === 'Latest'} />
            </label>
          </>
        )}
        <button type="submit" className="primary" disabled={busy}>{editingId ? 'Save' : 'Add'}</button>
        {editingId ? <button type="button" onClick={reset}>Cancel</button> : null}
      </form>
      <Table
        columns={['Item', 'Version', 'Rule', 'Approved source', '']}
        empty="No requirements configured."
        rows={items.map((item) => (
          <tr key={item.requirementId}>
            <td>{item.softwareName}</td>
            <td>{item.category === 'Setting' ? '—' : item.requiredVersion || 'Any'}</td>
            <td>{item.category === 'Setting' ? 'Setting' : item.versionRule}</td>
            <td>{item.approvedSource}</td>
            <td className="row">
              {item.category === 'Setting' ? null : (
                <button type="button" onClick={() => {
                  setEditingId(item.requirementId)
                  setForm({ category: item.category, softwareKey: item.softwareKey, requiredVersion: item.requiredVersion, versionRule: item.versionRule, approvedSource: item.approvedSource })
                }}>Edit</button>
              )}
              <button type="button" className="danger" disabled={busy} onClick={async () => {
                const removed = await mutate(() => send(`/api/requirements/${item.requirementId}`, 'DELETE'), 'Requirement removed.')
                if (removed && editingId === item.requirementId) reset()
              }}>Remove</button>
            </td>
          </tr>
        ))}
      />
    </Panel>
  )
}

const EMPTY_REPOSITORY = { name: '', url: '', branch: 'main', dependencyType: 'None' }

interface RepositoriesProps {
  projectId: string
  items: Repository[]
  catalog: Catalog
  busy: boolean
  mutate: Mutate
}

function Repositories({ projectId, items, catalog, busy, mutate }: RepositoriesProps) {
  const [editingId, setEditingId] = useState<number | null>(null)
  const [form, setForm] = useState(EMPTY_REPOSITORY)
  const set = (field: keyof typeof EMPTY_REPOSITORY) => (event: ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setForm({ ...form, [field]: event.target.value })

  function reset() {
    setEditingId(null)
    setForm(EMPTY_REPOSITORY)
  }

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    const saved = await mutate(
      () => (editingId
        ? send(`/api/repositories/${editingId}`, 'PUT', form)
        : send(`/api/projects/${projectId}/repositories`, 'POST', form)),
      editingId ? 'Repository updated.' : 'Repository added.',
    )
    if (saved) reset()
  }

  return (
    <Panel title="Repositories">
      <form className="form-row" onSubmit={submit}>
        <label>Name<input value={form.name} onChange={set('name')} required maxLength={100} /></label>
        <label className="grow">URL<input value={form.url} onChange={set('url')} required placeholder="https://github.com/org/repo.git" /></label>
        <label>Branch<input value={form.branch} onChange={set('branch')} maxLength={100} /></label>
        <label>Dependencies
          <select value={form.dependencyType} onChange={set('dependencyType')}>
            {catalog.dependencyTypes.map((type) => <option key={type}>{type}</option>)}
          </select>
        </label>
        <button type="submit" className="primary" disabled={busy}>{editingId ? 'Save' : 'Add'}</button>
        {editingId ? <button type="button" onClick={reset}>Cancel</button> : null}
      </form>
      <Table
        columns={['Name', 'URL', 'Branch', 'Dependencies', '']}
        empty="No repositories added."
        rows={items.map((item) => (
          <tr key={item.repositoryId}>
            <td>{item.name}</td>
            <td className="break">{item.url}</td>
            <td>{item.branch}</td>
            <td>{item.dependencyType}</td>
            <td className="row">
              <button type="button" onClick={() => {
                setEditingId(item.repositoryId)
                setForm({ name: item.name, url: item.url, branch: item.branch, dependencyType: item.dependencyType })
              }}>Edit</button>
              <button type="button" className="danger" disabled={busy} onClick={async () => {
                const removed = await mutate(() => send(`/api/repositories/${item.repositoryId}`, 'DELETE'), 'Repository removed.')
                if (removed && editingId === item.repositoryId) reset()
              }}>Remove</button>
            </td>
          </tr>
        ))}
      />
    </Panel>
  )
}

const EMPTY_VARIABLE = { name: '', value: '' }

interface EnvironmentVariablesProps {
  projectId: string
  items: EnvironmentVariable[]
  hasRepositories: boolean
  busy: boolean
  mutate: Mutate
}

function EnvironmentVariables({ projectId, items, hasRepositories, busy, mutate }: EnvironmentVariablesProps) {
  const [editingId, setEditingId] = useState<number | null>(null)
  const [form, setForm] = useState(EMPTY_VARIABLE)
  const [showValues, setShowValues] = useState(false)
  const [showFormValue, setShowFormValue] = useState(false)

  function reset() {
    setEditingId(null)
    setForm(EMPTY_VARIABLE)
    setShowFormValue(false)
  }

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    const saved = await mutate(
      () => (editingId
        ? send(`/api/environment-variables/${editingId}`, 'PUT', form)
        : send(`/api/projects/${projectId}/environment-variables`, 'POST', form)),
      editingId ? 'Environment variable updated.' : 'Environment variable added.',
    )
    if (saved) reset()
  }

  return (
    <Panel
      title="Environment variables"
      actions={items.length > 0 ? (
        <button type="button" onClick={() => setShowValues(!showValues)}>{showValues ? 'Hide values' : 'Show values'}</button>
      ) : null}
    >
      <p>
        The setup plan adds a step that writes these variables to a .env file
        {hasRepositories ? ' in each cloned repository.' : ' in the project folder.'}
      </p>
      <form className="form-row" onSubmit={submit} autoComplete="off">
        <label>Variable name
          <input
            value={form.name}
            onChange={(event) => setForm({ ...form, name: event.target.value })}
            required
            maxLength={100}
            pattern="[A-Za-z_][A-Za-z0-9_]*"
            title="Letters, digits and underscores. Cannot start with a digit."
            placeholder="e.g. API_URL"
          />
        </label>
        <label className="grow">Value
          <input
            type={showFormValue ? 'text' : 'password'}
            value={form.value}
            onChange={(event) => setForm({ ...form, value: event.target.value })}
            required
            maxLength={2000}
            spellCheck={false}
            autoComplete="new-password"
            placeholder="e.g. https://api.example.com"
          />
        </label>
        <button type="button" onClick={() => setShowFormValue(!showFormValue)}>{showFormValue ? 'Hide value' : 'Show value'}</button>
        <button type="submit" className="primary" disabled={busy}>{editingId ? 'Save' : 'Add'}</button>
        {editingId ? <button type="button" onClick={reset}>Cancel</button> : null}
      </form>
      <Table
        columns={['Variable', 'Value', '']}
        empty="No environment variables added."
        rows={items.map((item) => (
          <tr key={item.environmentVariableId}>
            <td>{item.name}</td>
            <td className="break">{item.value === null ? 'Enter this value again' : showValues ? item.value : '••••••••'}</td>
            <td className="row">
              <button type="button" onClick={() => {
                setEditingId(item.environmentVariableId)
                setForm({ name: item.name, value: item.value ?? '' })
              }}>Edit</button>
              <button type="button" className="danger" disabled={busy} onClick={async () => {
                const removed = await mutate(() => send(`/api/environment-variables/${item.environmentVariableId}`, 'DELETE'), 'Environment variable removed.')
                if (removed && editingId === item.environmentVariableId) reset()
              }}>Remove</button>
            </td>
          </tr>
        ))}
      />
    </Panel>
  )
}

interface AssignedDevelopersProps {
  projectId: string
  items: AssignedDeveloper[]
  developers: Developer[]
  busy: boolean
  mutate: Mutate
}

function AssignedDevelopers({ projectId, items, developers, busy, mutate }: AssignedDevelopersProps) {
  const [selected, setSelected] = useState('')
  const available = developers.filter((developer) => developer.isActive && !items.some((item) => item.developerId === developer.developerId))

  async function assign(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (await mutate(() => send(`/api/projects/${projectId}/developers/${selected}`, 'POST'), 'Developer assigned.')) setSelected('')
  }

  return (
    <Panel title="Assigned developers">
      <form className="form-row" onSubmit={assign}>
        <label className="grow">Developer
          <select value={selected} onChange={(event) => setSelected(event.target.value)} required>
            <option value="">Select...</option>
            {available.map((developer) => (
              <option key={developer.developerId} value={developer.developerId}>{developer.employeeCode} · {developer.email}</option>
            ))}
          </select>
        </label>
        <button type="submit" className="primary" disabled={busy}>Assign</button>
      </form>
      <Table
        columns={['Name', 'Email', 'Onboarding', 'Assigned on', '']}
        empty="No developers assigned."
        rows={items.map((item) => (
          <tr key={item.developerId}>
            <td>{item.fullName || '—'}</td>
            <td>{item.email}</td>
            <td><Badge value={item.onboardingStatus} /></td>
            <td>{formatDate(item.assignedOn)}</td>
            <td><button type="button" className="danger" disabled={busy} onClick={() => mutate(() => send(`/api/projects/${projectId}/developers/${item.developerId}`, 'DELETE'), 'Developer unassigned.')}>Unassign</button></td>
          </tr>
        ))}
      />
    </Panel>
  )
}
