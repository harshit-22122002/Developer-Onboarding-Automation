import { useState } from 'react'
import type { ChangeEvent, ReactNode, SubmitEvent } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { errorMessage } from '../api'
import { Icon } from '../icons'
import type { AssignedDeveloper, Catalog, CatalogOption, Developer, EnvironmentVariable, ProjectDetail, Repository, Requirement } from '../types'
import { Badge, Drawer, Empty, IconButton, Messages, Page, Panel, Person, Table, Tile, formatDate, plural, send, useAction, useApi } from '../ui'
import type { Action } from '../ui'

interface SectionProps {
  projectId: string
  action: Action
  /** Runs a change, reloads the project when it succeeds, and resolves to true on success. */
  mutate: (work: () => Promise<unknown>, message: string) => Promise<boolean>
}

const TABS = ['software', 'repositories', 'environment', 'developers', 'settings'] as const
type Tab = typeof TABS[number]

const RULE_LABELS: Record<string, string> = {
  Minimum: 'Minimum — this version or newer',
  Exact: 'Exact — this version only',
  Latest: 'Latest — newest approved',
}

const DEPENDENCY_LABELS: Record<string, string> = { None: 'None', Npm: 'npm install', DotNet: 'dotnet restore' }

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
  const tabs: [Tab, string, number][] = data ? [
    ['software', 'Software', data.requirements.length],
    ['repositories', 'Repositories', data.repositories.length],
    ['environment', 'Environment variables', data.environmentVariables.length],
    ['developers', 'Developers', data.developers.length],
    ['settings', 'Settings', 0],
  ] : []

  return (
    <Page
      back={['/admin/projects', 'All projects']}
      title={data?.name ?? 'Project'}
      subtitle={data?.description}
      actions={data && tab !== 'settings' ? <button type="button" onClick={() => show('settings')}>Edit details</button> : null}
    >
      <Messages error={action.error || project.error || catalog.error || developers.error} message={action.message} />
      {data && catalog.data ? (
        <>
          <div className="tabs" aria-label="Project sections">
            {tabs.map(([key, label, count]) => (
              <button key={key} type="button" aria-current={key === tab ? 'page' : undefined} onClick={() => show(key)}>
                {label}{count ? <em>{count}</em> : null}
              </button>
            ))}
          </div>
          <div className="stack">
            {tab === 'software' ? <Requirements {...section} items={data.requirements} catalog={catalog.data} /> : null}
            {tab === 'repositories' ? <Repositories {...section} items={data.repositories} catalog={catalog.data} /> : null}
            {tab === 'environment' ? (
              <EnvironmentVariables {...section} items={data.environmentVariables} hasRepositories={data.repositories.length > 0} reload={project.reload} />
            ) : null}
            {tab === 'developers' ? <AssignedDevelopers {...section} items={data.developers} developers={developers.data ?? []} /> : null}
            {tab === 'settings' ? (
              <>
                <ProjectForm key={data.projectId} project={data} busy={action.busy} onSave={(body) => section.mutate(() => send(`/api/projects/${id}`, 'PUT', body), 'Project saved.')} />
                <Panel className="danger-zone">
                  <div className="between">
                    <div>
                      <h2>Delete project</h2>
                      <p className="muted small">Projects with setup history are archived so logs stay intact.</p>
                    </div>
                    <button type="button" className="danger" onClick={removeProject} disabled={action.busy}>Delete project</button>
                  </div>
                </Panel>
              </>
            ) : null}
          </div>
        </>
      ) : project.error || catalog.error ? null : <p className="muted">Loading...</p>}
    </Page>
  )
}

/** Open and close state for a section's add/edit drawer. */
function useEditor<T>(empty: T, action: Action) {
  const [state, setState] = useState<{ id: number | null; form: T } | null>(null)
  return {
    open: state !== null,
    id: state?.id ?? null,
    form: state?.form ?? empty,
    add: () => { action.clear(); setState({ id: null, form: empty }) },
    edit: (id: number, form: T) => { action.clear(); setState({ id, form }) },
    set: (form: T) => setState((previous) => (previous ? { ...previous, form } : previous)),
    close: () => setState(null),
    cancel: () => { action.clear(); setState(null) },
  }
}

function AddButton({ onClick, children }: { onClick: () => void; children: ReactNode }) {
  return <button type="button" className="primary" onClick={onClick}><Icon name="plus" small />{children}</button>
}

type ProjectDetails = Pick<ProjectDetail, 'name' | 'description' | 'instructions'>

function ProjectForm({ project, busy, onSave }: { project: ProjectDetail; busy: boolean; onSave: (body: ProjectDetails) => void }) {
  const [form, setForm] = useState<ProjectDetails>({ name: project.name, description: project.description, instructions: project.instructions })
  const set = (field: keyof ProjectDetails) => (event: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: event.target.value })

  function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    onSave(form)
  }

  return (
    <Panel title="Project details">
      <form className="stack" onSubmit={submit}>
        <div className="grid two">
          <label>Name<input value={form.name} onChange={set('name')} required maxLength={150} /></label>
          <label>Description<input value={form.description} onChange={set('description')} maxLength={1000} /></label>
        </div>
        <label>Setup instructions<textarea rows={4} value={form.instructions} onChange={set('instructions')} maxLength={4000} /></label>
        <div><button type="submit" className="primary" disabled={busy}>Save changes</button></div>
      </form>
    </Panel>
  )
}

const EMPTY_REQUIREMENT = { category: 'Software', softwareKey: '', requiredVersion: '', versionRule: 'Minimum', approvedSource: '' }

function Requirements({ projectId, action, mutate, items, catalog }: SectionProps & { items: Requirement[]; catalog: Catalog }) {
  const editor = useEditor(EMPTY_REQUIREMENT, action)
  const { form, id } = editor
  const isSetting = form.category === 'Setting'
  const options: CatalogOption[] = isSetting ? catalog.settings : catalog.software
  const setting = isSetting ? catalog.settings.find((item) => item.key === form.softwareKey) : undefined

  async function submit() {
    const body = isSetting ? { category: 'Setting', softwareKey: form.softwareKey } : form
    const saved = await mutate(
      () => (id ? send(`/api/requirements/${id}`, 'PUT', body) : send(`/api/projects/${projectId}/requirements`, 'POST', body)),
      id ? 'Requirement updated. Affected tasks need a new approval.' : 'Requirement added.',
    )
    if (saved) editor.close()
  }

  function remove(item: Requirement) {
    if (!window.confirm(`Remove ${item.softwareName}?`)) return
    mutate(() => send(`/api/requirements/${item.requirementId}`, 'DELETE'), 'Requirement removed.')
  }

  return (
    <>
      <Panel
        flush
        title="Software requirements"
        subtitle="The agent checks for these and installs anything missing."
        actions={<AddButton onClick={editor.add}>Add software</AddButton>}
      >
        {items.length === 0 ? <Empty>No software requirements yet.</Empty> : (
          <Table
            columns={['Software', 'Required version', 'Rule', 'Source', '']}
            rows={items.map((item) => (
              <tr key={item.requirementId}>
                <td><div className="person"><Tile icon="box" small /><b>{item.softwareName}</b></div></td>
                <td className="mono">{item.category === 'Setting' ? '—' : item.versionRule === 'Latest' ? 'Latest' : item.requiredVersion || 'Any'}</td>
                <td><span className="chip">{item.category === 'Setting' ? 'Setting' : item.versionRule}</span></td>
                <td className="muted">{item.approvedSource}</td>
                <td className="actions">
                  {item.category === 'Setting' ? null : (
                    <IconButton icon="edit" label={`Edit ${item.softwareName}`} onClick={() => editor.edit(item.requirementId, {
                      category: item.category, softwareKey: item.softwareKey, requiredVersion: item.versionRule === 'Latest' ? '' : item.requiredVersion,
                      versionRule: item.versionRule, approvedSource: item.approvedSource,
                    })} />
                  )}
                  <IconButton icon="trash" danger label={`Remove ${item.softwareName}`} onClick={() => remove(item)} disabled={action.busy} />
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {editor.open ? (
        <Drawer title={id ? 'Edit requirement' : 'Add software'} submitLabel={id ? 'Save changes' : 'Add'} action={action} onClose={editor.cancel} onSubmit={submit}>
          <label>Type
            <select value={form.category} onChange={(event) => editor.set({ ...EMPTY_REQUIREMENT, category: event.target.value })} disabled={Boolean(id)}>
              <option value="Software">Software</option>
              <option value="Setting">Environment setting</option>
            </select>
          </label>
          <label>{isSetting ? 'Setting' : 'Software'}
            <select value={form.softwareKey} onChange={(event) => editor.set({ ...form, softwareKey: event.target.value })} required disabled={Boolean(id)}>
              <option value="">Select...</option>
              {options.map((option) => <option key={option.key} value={option.key}>{option.name}</option>)}
            </select>
            {setting ? <span className="hint">{setting.description}</span> : null}
          </label>
          {isSetting ? null : (
            <>
              <label>Version rule
                <select value={form.versionRule} onChange={(event) => editor.set({ ...form, versionRule: event.target.value })}>
                  {catalog.versionRules.map((rule) => <option key={rule} value={rule}>{RULE_LABELS[rule] ?? rule}</option>)}
                </select>
              </label>
              {form.versionRule === 'Latest' ? null : (
                <label>Version
                  <input value={form.requiredVersion} onChange={(event) => editor.set({ ...form, requiredVersion: event.target.value })} placeholder="e.g. 20.x or 8.0" required />
                </label>
              )}
            </>
          )}
        </Drawer>
      ) : null}
    </>
  )
}

const EMPTY_REPOSITORY = { name: '', url: '', branch: 'main', dependencyType: 'None' }

function Repositories({ projectId, action, mutate, items, catalog }: SectionProps & { items: Repository[]; catalog: Catalog }) {
  const editor = useEditor(EMPTY_REPOSITORY, action)
  const { form, id } = editor
  const set = (field: keyof typeof EMPTY_REPOSITORY) => (event: ChangeEvent<HTMLInputElement | HTMLSelectElement>) => editor.set({ ...form, [field]: event.target.value })

  async function submit() {
    const saved = await mutate(
      () => (id ? send(`/api/repositories/${id}`, 'PUT', form) : send(`/api/projects/${projectId}/repositories`, 'POST', form)),
      id ? 'Repository updated.' : 'Repository added.',
    )
    if (saved) editor.close()
  }

  function remove(item: Repository) {
    if (!window.confirm(`Remove ${item.name}?`)) return
    mutate(() => send(`/api/repositories/${item.repositoryId}`, 'DELETE'), 'Repository removed.')
  }

  return (
    <>
      <Panel
        flush
        title="Repositories"
        subtitle="Cloned into the developer’s DevOnboarding workspace."
        actions={<AddButton onClick={editor.add}>Add repository</AddButton>}
      >
        {items.length === 0 ? <Empty icon="git">No repositories added.</Empty> : (
          <ul className="list">
            {items.map((item) => (
              <li key={item.repositoryId}>
                <Tile icon="git" tone="info" />
                <div className="grow">
                  <b>{item.name}</b>
                  <div className="muted small mono break">{item.url}</div>
                </div>
                <span className="chip"><Icon name="git" small />{item.branch}</span>
                {item.dependencyType === 'None' ? null : <span className="chip">{DEPENDENCY_LABELS[item.dependencyType] ?? item.dependencyType}</span>}
                <span className="nowrap">
                  <IconButton icon="edit" label={`Edit ${item.name}`} onClick={() => editor.edit(item.repositoryId, { name: item.name, url: item.url, branch: item.branch, dependencyType: item.dependencyType })} />
                  <IconButton icon="trash" danger label={`Remove ${item.name}`} onClick={() => remove(item)} disabled={action.busy} />
                </span>
              </li>
            ))}
          </ul>
        )}
      </Panel>
      {editor.open ? (
        <Drawer title={id ? 'Edit repository' : 'Add repository'} submitLabel={id ? 'Save changes' : 'Add repository'} action={action} onClose={editor.cancel} onSubmit={submit}>
          <label>Name<input value={form.name} onChange={set('name')} required maxLength={100} /></label>
          <label>Repository URL<input value={form.url} onChange={set('url')} required placeholder="https://github.com/org/repo.git" /></label>
          <label>Branch<input value={form.branch} onChange={set('branch')} maxLength={100} /></label>
          <label>Install dependencies
            <select value={form.dependencyType} onChange={set('dependencyType')}>
              {catalog.dependencyTypes.map((type) => <option key={type} value={type}>{DEPENDENCY_LABELS[type] ?? type}</option>)}
            </select>
          </label>
        </Drawer>
      ) : null}
    </>
  )
}

const EMPTY_VARIABLE = { name: '', value: '' }
const VARIABLE_NAME = /^[A-Za-z_][A-Za-z0-9_]*$/

/** Reads NAME=value lines, skipping blanks and comments. */
function parseEnvFile(text: string): { name: string; value: string }[] {
  const entries = new Map<string, string>()
  text.split(/\r?\n/).forEach((raw, index) => {
    const line = raw.trim()
    if (!line || line.startsWith('#')) return
    const match = /^(?:export\s+)?([^=\s]+)\s*=\s*(.*)$/.exec(line)
    if (!match || !VARIABLE_NAME.test(match[1])) throw new Error(`Line ${index + 1} is not a valid NAME=value entry.`)
    let value = match[2].trim()
    const quote = value[0]
    if (quote === '"' || quote === "'") {
      const end = value.indexOf(quote, 1)
      if (end > 0) value = value.slice(1, end)
    } else {
      value = value.replace(/\s+#.*$/, '').trim()
    }
    if (!value) throw new Error(`Line ${index + 1} has no value for ${match[1]}.`)
    entries.set(match[1], value)
  })
  if (entries.size === 0) throw new Error('Paste at least one NAME=value line.')
  return [...entries].map(([name, value]) => ({ name, value }))
}

function EnvironmentVariables({ projectId, action, mutate, items, hasRepositories, reload }: SectionProps & {
  items: EnvironmentVariable[]; hasRepositories: boolean; reload: () => void
}) {
  const editor = useEditor(EMPTY_VARIABLE, action)
  const { form, id } = editor
  const [shown, setShown] = useState<number[]>([])
  const [importing, setImporting] = useState<string | null>(null)
  const path = `/api/projects/${projectId}/environment-variables`

  async function submit() {
    const saved = await mutate(
      () => (id ? send(`/api/environment-variables/${id}`, 'PUT', form) : send(path, 'POST', form)),
      id ? 'Environment variable updated.' : 'Environment variable added.',
    )
    if (saved) editor.close()
  }

  async function importFile() {
    const result = await action.run(async () => {
      const entries = parseEnvFile(importing ?? '')
      let saved = 0
      try {
        for (const entry of entries) {
          const existing = items.find((item) => item.name.toLowerCase() === entry.name.toLowerCase())
          try {
            await (existing ? send(`/api/environment-variables/${existing.environmentVariableId}`, 'PUT', entry) : send(path, 'POST', entry))
          } catch (err) {
            throw new Error(`${entry.name}: ${errorMessage(err)}${saved ? ` (${plural(saved, 'variable')} saved before this.)` : ''}`)
          }
          saved++
        }
      } finally {
        if (saved) reload()
      }
      return saved
    }, (saved) => `${plural(saved, 'environment variable')} imported.`)
    if (result) setImporting(null)
  }

  function remove(item: EnvironmentVariable) {
    if (!window.confirm(`Remove ${item.name}?`)) return
    mutate(() => send(`/api/environment-variables/${item.environmentVariableId}`, 'DELETE'), 'Environment variable removed.')
  }

  const toggle = (variableId: number) => setShown(shown.includes(variableId) ? shown.filter((item) => item !== variableId) : [...shown, variableId])

  return (
    <>
      <Panel
        flush
        title="Environment variables"
        subtitle={<>Written to a <span className="mono">.env</span> file {hasRepositories ? 'in each cloned repository' : 'in the project folder'} after the developer approves.</>}
        actions={(
          <>
            <button type="button" onClick={() => { action.clear(); setImporting('') }}><Icon name="upload" small />Import .env</button>
            <AddButton onClick={editor.add}>Add variable</AddButton>
          </>
        )}
      >
        {items.length === 0 ? <Empty icon="key">No environment variables added.</Empty> : (
          <Table
            columns={['Name', 'Value', '']}
            rows={items.map((item) => {
              const visible = shown.includes(item.environmentVariableId)
              return (
                <tr key={item.environmentVariableId}>
                  <td className="mono"><b>{item.name}</b></td>
                  <td>
                    {item.value === null ? <span className="muted">Enter this value again</span> : (
                      <div className="row">
                        <span className="mono break">{visible ? item.value : '••••••••••'}</span>
                        <IconButton icon={visible ? 'eyeOff' : 'eye'} label={`${visible ? 'Hide' : 'Show'} ${item.name}`} onClick={() => toggle(item.environmentVariableId)} />
                      </div>
                    )}
                  </td>
                  <td className="actions">
                    <IconButton icon="edit" label={`Edit ${item.name}`} onClick={() => editor.edit(item.environmentVariableId, { name: item.name, value: item.value ?? '' })} />
                    <IconButton icon="trash" danger label={`Remove ${item.name}`} onClick={() => remove(item)} disabled={action.busy} />
                  </td>
                </tr>
              )
            })}
          />
        )}
      </Panel>
      <p className="muted small row"><Icon name="lock" small />Values are encrypted. Developers see only the names, and values are never sent to the AI.</p>
      {editor.open ? (
        <Drawer title={id ? 'Edit environment variable' : 'Add environment variable'} submitLabel="Save variable" action={action} onClose={editor.cancel} onSubmit={submit}>
          <label>Name
            <input
              className="mono"
              value={form.name}
              onChange={(event) => editor.set({ ...form, name: event.target.value })}
              required
              maxLength={100}
              pattern="[A-Za-z_][A-Za-z0-9_]*"
              title="Letters, digits and underscores. Cannot start with a digit."
              placeholder="API_URL"
              autoComplete="off"
            />
            <span className="hint">Letters, digits and underscores.</span>
          </label>
          <label>Value
            <input className="mono" type="password" value={form.value} onChange={(event) => editor.set({ ...form, value: event.target.value })} required maxLength={2000} spellCheck={false} autoComplete="new-password" />
          </label>
        </Drawer>
      ) : null}
      {importing !== null ? (
        <Drawer title="Import .env" submitLabel="Import variables" action={action} onClose={() => { action.clear(); setImporting(null) }} onSubmit={importFile}>
          <label>Paste .env contents
            <textarea className="mono" rows={10} value={importing} onChange={(event) => setImporting(event.target.value)} required spellCheck={false} placeholder={'API_URL=https://api.example.com\nPORT=3000'} />
            <span className="hint">Each line becomes one variable. Existing names get the new value.</span>
          </label>
        </Drawer>
      ) : null}
    </>
  )
}

function AssignedDevelopers({ projectId, action, mutate, items, developers }: SectionProps & { items: AssignedDeveloper[]; developers: Developer[] }) {
  const editor = useEditor('', action)
  const available = developers.filter((developer) => developer.isActive && !items.some((item) => item.developerId === developer.developerId))

  async function assign() {
    if (await mutate(() => send(`/api/projects/${projectId}/developers/${editor.form}`, 'POST'), 'Developer assigned.')) editor.close()
  }

  return (
    <>
      <Panel flush title="Assigned developers" actions={<AddButton onClick={editor.add}>Assign developer</AddButton>}>
        {items.length === 0 ? <Empty icon="users">No developers assigned.</Empty> : (
          <Table
            columns={['Developer', 'Onboarding', 'Assigned', '']}
            rows={items.map((item) => (
              <tr key={item.developerId}>
                <td><Person name={item.fullName || item.email} detail={item.fullName ? item.email : undefined} /></td>
                <td><Badge value={item.onboardingStatus} /></td>
                <td className="muted">{formatDate(item.assignedOn)}</td>
                <td className="actions">
                  <button type="button" className="sm danger" disabled={action.busy} onClick={() => mutate(() => send(`/api/projects/${projectId}/developers/${item.developerId}`, 'DELETE'), 'Developer unassigned.')}>Unassign</button>
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {editor.open ? (
        <Drawer title="Assign developer" submitLabel="Assign" action={action} onClose={editor.cancel} onSubmit={assign}>
          <label>Developer
            <select value={editor.form} onChange={(event) => editor.set(event.target.value)} required>
              <option value="">Select...</option>
              {available.map((developer) => (
                <option key={developer.developerId} value={developer.developerId}>{developer.fullName || developer.email} · {developer.employeeCode}</option>
              ))}
            </select>
            {available.length === 0 ? <span className="hint">Every active developer is already assigned.</span> : null}
          </label>
        </Drawer>
      ) : null}
    </>
  )
}
