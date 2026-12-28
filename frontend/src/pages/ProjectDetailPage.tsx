import { useState } from 'react'
import type { ChangeEvent, ReactNode } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { SelectField, TextArea, TextField, useValidation } from '../forms'
import { Icon } from '../icons'
import { ProjectForm } from '../ProjectDrawer'
import type { AssignedDeveloper, Catalog, CatalogOption, Developer, EnvironmentVariable, ProjectDetail, Repository, Requirement } from '../types'
import { Badge, Drawer, Empty, IconButton, Messages, Page, Panel, Person, Table, Tile, Warnings, formatDate, plural, send, useAction, useApi } from '../ui'
import type { Action } from '../ui'
import {
  branch, check, folderName, maxLength, meaningful, normalizeSubfolder, parseEnvFile, repositoryIdentity, repositoryUrl, required, singleLine, subfolder,
  uniqueName, variableName, variableValue, version,
} from '../validation'

interface SectionProps {
  projectId: string
  action: Action
  /** Runs a change, reloads the project when it succeeds, and resolves to true on success. */
  mutate: (work: () => Promise<unknown>, message: string) => Promise<boolean>
  saved: (message: string) => void
  reload: () => void
}

const TABS = ['software', 'repositories', 'environment', 'developers', 'settings'] as const
type Tab = typeof TABS[number]

const RULE_LABELS: Record<string, string> = {
  Minimum: 'Minimum — this version or newer',
  Exact: 'Exact — this version only',
  Latest: 'Latest — newest approved',
}

const DEPENDENCY_LABELS: Record<string, string> = { None: 'None', Npm: 'npm install', DotNet: 'dotnet restore' }
const MAX_VARIABLES = 100
const MAX_IMPORT_BYTES = 256 * 1024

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
    mutate: async (work, message) => {
      const result = await action.run(work, message)
      if (result) project.reload()
      return Boolean(result)
    },
    saved: (message) => {
      action.succeed(message)
      project.reload()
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
      <Messages error={action.error} message={action.message} />
      <Messages error={project.error || catalog.error || developers.error} onRetry={() => { project.reload(); catalog.reload(); developers.reload() }} />
      {data && catalog.data ? (
        <>
          <Warnings title="Software conflicts for assigned developers" items={data.warnings} />
          <div className="tabs" aria-label="Project sections">
            {tabs.map(([key, label, count]) => (
              <button key={key} type="button" aria-current={key === tab ? 'page' : undefined} onClick={() => show(key)}>
                {label}{count ? <em>{count}</em> : null}
              </button>
            ))}
          </div>
          <div className="stack">
            {tab === 'software' ? <Requirements {...section} items={data.requirements} catalog={catalog.data} /> : null}
            {tab === 'repositories' ? <Repositories {...section} items={data.repositories} catalog={catalog.data} projectFolder={data.folderName} /> : null}
            {tab === 'environment' ? <EnvironmentVariables {...section} items={data.environmentVariables} hasRepositories={data.repositories.length > 0} /> : null}
            {tab === 'developers' ? <AssignedDevelopers {...section} items={data.developers} developers={developers.data ?? []} /> : null}
            {tab === 'settings' ? (
              <>
                <ProjectForm key={`${data.projectId}-${data.revision}`} project={data} onReload={project.reload}
                  onSaved={() => section.saved('Project saved.')} />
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

/** Which item a section's drawer is editing: an existing item, 'new', or nothing. */
function useEditor<T>(action: Action) {
  const [editing, setEditing] = useState<T | 'new' | null>(null)
  return {
    editing,
    open: (target: T | 'new') => { action.clear(); setEditing(target) },
    close: () => setEditing(null),
  }
}

interface EditorProps<T> {
  section: SectionProps
  item: T | null
  items: T[]
  onClose: () => void
}

/** State and saving shared by every add/edit drawer on this page. */
function useEditorForm<K extends string>(section: SectionProps, initial: Record<K, string>, onClose: () => void) {
  const action = useAction()
  const [form, setForm] = useState(initial)
  const change = (field: K, value: string) => setForm((previous) => ({ ...previous, [field]: value }))

  async function save(work: () => Promise<unknown>, message: string) {
    if (await action.run(work)) {
      onClose()
      section.saved(message)
    }
  }

  const drawer = { action, onClose, onReload: () => { onClose(); section.reload() } }
  return { form, setForm, change, action, save, drawer }
}

function AddButton({ onClick, children, disabled }: { onClick: () => void; children: ReactNode; disabled?: boolean }) {
  return <button type="button" className="primary" onClick={onClick} disabled={disabled}><Icon name="plus" small />{children}</button>
}

function Requirements({ items, catalog, ...section }: SectionProps & { items: Requirement[]; catalog: Catalog }) {
  const editor = useEditor<Requirement>(section.action)

  function remove(item: Requirement) {
    if (!window.confirm(`Remove ${item.softwareName}?`)) return
    section.mutate(() => send(`/api/requirements/${item.requirementId}`, 'DELETE'), 'Requirement removed.')
  }

  return (
    <>
      <Panel
        flush
        title="Software requirements"
        subtitle="The agent checks for these and installs anything missing."
        actions={<AddButton onClick={() => editor.open('new')}>Add software</AddButton>}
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
                  {item.category === 'Setting' ? null : <IconButton icon="edit" label={`Edit ${item.softwareName}`} onClick={() => editor.open(item)} />}
                  <IconButton icon="trash" danger label={`Remove ${item.softwareName}`} onClick={() => remove(item)} disabled={section.action.busy} />
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {editor.editing ? (
        <RequirementDrawer section={section} item={editor.editing === 'new' ? null : editor.editing} items={items} catalog={catalog} onClose={editor.close} />
      ) : null}
    </>
  )
}

const EMPTY_REQUIREMENT = { category: 'Software', softwareKey: '', versionRule: 'Minimum', requiredVersion: '' }

function RequirementDrawer({ section, item, items, catalog, onClose }: EditorProps<Requirement> & { catalog: Catalog }) {
  const { form, setForm, change, action, save, drawer } = useEditorForm(section, item ? {
    category: item.category, softwareKey: item.softwareKey, versionRule: item.versionRule,
    requiredVersion: item.versionRule === 'Latest' ? '' : item.requiredVersion,
  } : EMPTY_REQUIREMENT, onClose)
  const isSetting = form.category === 'Setting'
  const taken = new Set(items.filter((other) => other.requirementId !== item?.requirementId).map((other) => other.softwareKey))
  const options: CatalogOption[] = isSetting ? catalog.settings : catalog.software
  const setting = isSetting ? catalog.settings.find((option) => option.key === form.softwareKey) : undefined
  const software = isSetting ? undefined : catalog.software.find((option) => option.key === form.softwareKey)
  const needsVersion = !isSetting && form.versionRule !== 'Latest'
  const validation = useValidation(form, {
    softwareKey: required(isSetting ? 'Choose a setting.' : 'Choose software.')(form.softwareKey)
      || (taken.has(form.softwareKey) ? 'This project already has a requirement for that item.' : ''),
    requiredVersion: needsVersion ? version(software?.name ?? 'This software', software?.available, form.versionRule)(form.requiredVersion) : '',
  }, (field, value) => (field === 'category' ? setForm({ ...EMPTY_REQUIREMENT, category: value }) : change(field, value)), action.fields)

  function submit() {
    if (!validation.validate()) return
    const body = isSetting ? { category: 'Setting', softwareKey: form.softwareKey } : {
      ...form, requiredVersion: needsVersion ? form.requiredVersion.trim() : null, approvedSource: item?.approvedSource,
    }
    if (item) save(() => send(`/api/requirements/${item.requirementId}`, 'PUT', { ...body, revision: item.revision }), 'Requirement saved. Open setup plans were updated.')
    else save(() => send(`/api/projects/${section.projectId}/requirements`, 'POST', body), 'Requirement added.')
  }

  const example = software?.available ? `${software.available.majors?.at(-1) ?? software.available.oldest}` : '20.x'
  return (
    <Drawer {...drawer} title={item ? 'Edit requirement' : 'Add software'} submitLabel={item ? 'Save changes' : 'Add'} onSubmit={submit} hideError={validation.showsServerError}>
      <SelectField label="Type" binding={validation.field('category')} disabled={Boolean(item)}>
        <option value="Software">Software</option>
        <option value="Setting">Environment setting</option>
      </SelectField>
      <SelectField label={isSetting ? 'Setting' : 'Software'} binding={validation.field('softwareKey')} disabled={Boolean(item)}
        hint={setting?.description ?? (options.every((option) => taken.has(option.key)) ? 'Every item of this type is already added.' : undefined)}>
        <option value="">Select...</option>
        {options.map((option) => (
          <option key={option.key} value={option.key} disabled={taken.has(option.key)}>{option.name}{taken.has(option.key) ? ' (already added)' : ''}</option>
        ))}
      </SelectField>
      {isSetting ? null : (
        <>
          <SelectField label="Version rule" binding={validation.field('versionRule')}>
            {catalog.versionRules.map((rule) => <option key={rule} value={rule}>{RULE_LABELS[rule] ?? rule}</option>)}
          </SelectField>
          {needsVersion ? (
            <TextField label="Version" binding={validation.field('requiredVersion')} placeholder={`e.g. ${example}`} autoComplete="off"
              hint={software?.available ? `Available: ${software.available.description}` : 'Use a version such as 20.x or 8.0.'} />
          ) : null}
        </>
      )}
    </Drawer>
  )
}

function Repositories({ items, catalog, projectFolder, ...section }: SectionProps & { items: Repository[]; catalog: Catalog; projectFolder: string }) {
  const editor = useEditor<Repository>(section.action)

  function remove(item: Repository) {
    if (!window.confirm(`Remove ${item.name}?`)) return
    section.mutate(() => send(`/api/repositories/${item.repositoryId}`, 'DELETE'), 'Repository removed.')
  }

  return (
    <>
      <Panel
        flush
        title="Repositories"
        subtitle={<>Cloned into <span className="mono">DevOnboarding\{projectFolder}</span> on the developer’s computer.</>}
        actions={<AddButton onClick={() => editor.open('new')}>Add repository</AddButton>}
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
                {item.dependencyType === 'None' ? null : (
                  <span className="chip">{DEPENDENCY_LABELS[item.dependencyType] ?? item.dependencyType}{item.workingFolder ? ` in ${item.workingFolder}` : ''}</span>
                )}
                <span className="nowrap">
                  <IconButton icon="edit" label={`Edit ${item.name}`} onClick={() => editor.open(item)} />
                  <IconButton icon="trash" danger label={`Remove ${item.name}`} onClick={() => remove(item)} disabled={section.action.busy} />
                </span>
              </li>
            ))}
          </ul>
        )}
      </Panel>
      {editor.editing ? (
        <RepositoryDrawer section={section} item={editor.editing === 'new' ? null : editor.editing} items={items} catalog={catalog}
          projectFolder={projectFolder} onClose={editor.close} />
      ) : null}
    </>
  )
}

const EMPTY_REPOSITORY = { name: '', url: '', branch: 'main', dependencyType: 'None', workingFolder: '' }

function RepositoryDrawer({ section, item, items, catalog, projectFolder, onClose }: EditorProps<Repository> & { catalog: Catalog; projectFolder: string }) {
  const { form, change, action, save, drawer } = useEditorForm(section, item ? {
    name: item.name, url: item.url, branch: item.branch, dependencyType: item.dependencyType, workingFolder: item.workingFolder ?? '',
  } : EMPTY_REPOSITORY, onClose)
  const others = items.filter((other) => other.repositoryId !== item?.repositoryId)
  const chosenBranch = form.branch.trim() || 'main'
  const installs = form.dependencyType !== 'None'
  const duplicate = others.find((other) => other.branch === chosenBranch && repositoryIdentity(other.url) === repositoryIdentity(form.url))
  const validation = useValidation(form, {
    name: check(form.name, required('Enter a repository name.'), singleLine('Repository name'), maxLength(100, 'Repository name'), meaningful('Repository name'),
      uniqueName(others.map((other) => other.name), 'repository')),
    url: repositoryUrl(form.url) || (duplicate ? `This repository and branch are already added as "${duplicate.name}".` : ''),
    branch: branch(form.branch),
    workingFolder: installs ? subfolder(form.workingFolder) : '',
  }, change, action.fields)

  function submit() {
    if (!validation.validate()) return
    const body = {
      name: form.name.trim(), url: form.url.trim(), branch: chosenBranch, dependencyType: form.dependencyType,
      workingFolder: installs ? normalizeSubfolder(form.workingFolder) : '',
    }
    if (item) save(() => send(`/api/repositories/${item.repositoryId}`, 'PUT', { ...body, revision: item.revision }), 'Repository saved.')
    else save(() => send(`/api/projects/${section.projectId}/repositories`, 'POST', body), 'Repository added.')
  }

  return (
    <Drawer {...drawer} title={item ? 'Edit repository' : 'Add repository'} submitLabel={item ? 'Save changes' : 'Add repository'} onSubmit={submit} hideError={validation.showsServerError}>
      <TextField label="Name" binding={validation.field('name')} counter={100} autoComplete="off"
        hint={form.name.trim() ? <>Folder: <span className="mono">{projectFolder}\{folderName(form.name)}</span></> : undefined} />
      <TextField label="Repository URL" binding={validation.field('url')} placeholder="https://github.com/org/repo.git" autoComplete="off" spellCheck={false}
        hint="An https:// or git@host:path URL without credentials." />
      <TextField label="Branch" optional binding={validation.field('branch')} counter={100} placeholder="main" autoComplete="off" spellCheck={false}
        hint="Leave empty to use main." />
      <SelectField label="Install dependencies" binding={validation.field('dependencyType')}>
        {catalog.dependencyTypes.map((type) => <option key={type} value={type}>{DEPENDENCY_LABELS[type] ?? type}</option>)}
      </SelectField>
      {installs ? (
        <TextField label="Dependency folder" optional binding={validation.field('workingFolder')} counter={200} placeholder="src/web" autoComplete="off" spellCheck={false}
          hint={`Folder inside the repository that holds ${form.dependencyType === 'Npm' ? 'package.json' : 'the .NET solution or project'}. Leave empty for the root.`} />
      ) : null}
    </Drawer>
  )
}

function EnvironmentVariables({ items, hasRepositories, ...section }: SectionProps & { items: EnvironmentVariable[]; hasRepositories: boolean }) {
  const editor = useEditor<EnvironmentVariable>(section.action)
  const [shown, setShown] = useState<number[]>([])
  const [importing, setImporting] = useState(false)

  function remove(item: EnvironmentVariable) {
    if (!window.confirm(`Remove ${item.name}? The next setup plan removes it from developers’ .env files.`)) return
    section.mutate(() => send(`/api/environment-variables/${item.environmentVariableId}`, 'DELETE'), 'Environment variable removed.')
  }

  const toggle = (variableId: number) => setShown(shown.includes(variableId) ? shown.filter((item) => item !== variableId) : [...shown, variableId])
  const full = items.length >= MAX_VARIABLES

  return (
    <>
      <Panel
        flush
        title="Environment variables"
        subtitle={<>Written to a <span className="mono">.env</span> file {hasRepositories ? 'in each cloned repository' : 'in the project folder'} after the developer approves.</>}
        actions={(
          <>
            <button type="button" onClick={() => { section.action.clear(); setImporting(true) }}><Icon name="upload" small />Import .env</button>
            <AddButton onClick={() => editor.open('new')} disabled={full}>Add variable</AddButton>
          </>
        )}
      >
        {full ? <p className="alert warn">This project has reached the limit of {MAX_VARIABLES} variables.</p> : null}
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
                    <IconButton icon="edit" label={`Edit ${item.name}`} onClick={() => editor.open(item)} />
                    <IconButton icon="trash" danger label={`Remove ${item.name}`} onClick={() => remove(item)} disabled={section.action.busy} />
                  </td>
                </tr>
              )
            })}
          />
        )}
      </Panel>
      <p className="muted small row"><Icon name="lock" small />Values are encrypted. Developers see only the names, and values are never sent to the AI.</p>
      {editor.editing ? (
        <VariableDrawer section={section} item={editor.editing === 'new' ? null : editor.editing} items={items} onClose={editor.close} />
      ) : null}
      {importing ? <ImportDrawer section={section} items={items} onClose={() => setImporting(false)} /> : null}
    </>
  )
}

function VariableDrawer({ section, item, items, onClose }: EditorProps<EnvironmentVariable>) {
  const { form, change, action, save, drawer } = useEditorForm(section, { name: item?.name ?? '', value: item?.value ?? '' }, onClose)
  const others = items.filter((other) => other.environmentVariableId !== item?.environmentVariableId)
  const validation = useValidation(form, {
    name: check(form.name, variableName, (value) => (others.some((other) => other.name.toLowerCase() === value.trim().toLowerCase())
      ? `${value.trim()} is already defined for this project.` : '')),
    value: variableValue(form.value),
  }, change, action.fields)

  function submit() {
    if (!validation.validate()) return
    const body = { name: form.name.trim(), value: form.value }
    if (item) save(() => send(`/api/environment-variables/${item.environmentVariableId}`, 'PUT', { ...body, revision: item.revision }), 'Environment variable saved.')
    else save(() => send(`/api/projects/${section.projectId}/environment-variables`, 'POST', body), 'Environment variable added.')
  }

  return (
    <Drawer {...drawer} title={item ? 'Edit environment variable' : 'Add environment variable'} submitLabel="Save variable" onSubmit={submit} hideError={validation.showsServerError}>
      <TextField label="Name" className="mono" binding={validation.field('name')} counter={100} placeholder="API_URL" autoComplete="off" spellCheck={false}
        hint="Letters, digits and underscores." />
      <TextField label="Value" className="mono" binding={validation.field('value')} type="password" counter={2000} spellCheck={false} autoComplete="off" />
    </Drawer>
  )
}

function ImportDrawer({ section, items, onClose }: { section: SectionProps; items: EnvironmentVariable[]; onClose: () => void }) {
  const { form, change, action, save, drawer } = useEditorForm(section, { variables: '' }, onClose)
  const [fileError, setFileError] = useState('')
  const parsed = parseEnvFile(form.variables)
  const existing = new Set(items.map((item) => item.name.toLowerCase()))
  const updates = parsed.entries.filter((entry) => existing.has(entry.name.toLowerCase())).length
  const added = parsed.entries.length - updates
  const tooMany = items.length + added > MAX_VARIABLES ? `A project can have at most ${MAX_VARIABLES} environment variables.` : ''
  const validation = useValidation(form, { variables: parsed.error || tooMany }, change, action.fields)

  async function load(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    event.target.value = ''
    setFileError('')
    if (!file) return
    if (file.size > MAX_IMPORT_BYTES) {
      setFileError('This file is too large. Choose a .env file under 256 KB.')
      return
    }
    try {
      const text = await file.text()
      if (text.includes('\0')) setFileError('This does not look like a text file.')
      else change('variables', text.replace(/^\uFEFF/, ''))
    } catch {
      setFileError('This file could not be read.')
    }
  }

  function submit() {
    if (!validation.validate()) return
    save(() => send(`/api/projects/${section.projectId}/environment-variables/import`, 'POST', { variables: parsed.entries }),
      `${plural(parsed.entries.length, 'environment variable')} imported.`)
  }

  return (
    <Drawer {...drawer} title="Import .env" submitLabel="Import variables" onSubmit={submit} hideError={validation.showsServerError}>
      <label>Choose a .env file
        <input type="file" onChange={load} />
      </label>
      {fileError ? <p className="field-error" role="alert">{fileError}</p> : null}
      <TextArea label="Or paste .env contents" className="mono" rows={10} binding={validation.field('variables')} spellCheck={false}
        placeholder={'API_URL=https://api.example.com\nPORT=3000'} hint="Each line becomes one variable. Existing names get the new value." />
      {parsed.entries.length && !tooMany ? (
        <p className="alert info" role="status">{plural(added, 'new variable')}{updates ? ` and ${plural(updates, 'update')} to existing ones` : ''}.</p>
      ) : null}
    </Drawer>
  )
}

function AssignedDevelopers({ items, developers, ...section }: SectionProps & { items: AssignedDeveloper[]; developers: Developer[] }) {
  const [open, setOpen] = useState(false)
  const available = developers.filter((developer) => developer.isActive && !items.some((item) => item.developerId === developer.developerId))

  function unassign(item: AssignedDeveloper) {
    if (!window.confirm(`Unassign ${item.fullName || item.email}? Their open tasks for this project are skipped.`)) return
    section.mutate(() => send(`/api/projects/${section.projectId}/developers/${item.developerId}`, 'DELETE'), 'Developer unassigned.')
  }

  return (
    <>
      <Panel flush title="Assigned developers" actions={<AddButton onClick={() => { section.action.clear(); setOpen(true) }}>Assign developer</AddButton>}>
        {items.length === 0 ? <Empty icon="users">No developers assigned.</Empty> : (
          <Table
            columns={['Developer', 'Onboarding', 'Assigned', '']}
            rows={items.map((item) => (
              <tr key={item.developerId}>
                <td><Person name={item.fullName || item.email} detail={item.fullName ? item.email : undefined} /></td>
                <td><Badge value={item.onboardingStatus} /></td>
                <td className="muted">{formatDate(item.assignedOn)}</td>
                <td className="actions">
                  <button type="button" className="sm danger" disabled={section.action.busy} onClick={() => unassign(item)}>Unassign</button>
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {open ? <AssignDrawer section={section} available={available} onClose={() => setOpen(false)} /> : null}
    </>
  )
}

function AssignDrawer({ section, available, onClose }: { section: SectionProps; available: Developer[]; onClose: () => void }) {
  const { form, change, action, save, drawer } = useEditorForm(section, { developerId: '' }, onClose)
  const validation = useValidation(form, { developerId: required('Choose a developer.')(form.developerId) }, change, action.fields)

  function submit() {
    if (!validation.validate()) return
    save(() => send(`/api/projects/${section.projectId}/developers/${form.developerId}`, 'POST'), 'Developer assigned.')
  }

  return (
    <Drawer {...drawer} title="Assign developer" submitLabel="Assign" onSubmit={submit} hideError={validation.showsServerError}>
      <SelectField label="Developer" binding={validation.field('developerId')} hint={available.length === 0 ? 'Every active developer is already assigned.' : undefined}>
        <option value="">Select...</option>
        {available.map((developer) => (
          <option key={developer.developerId} value={developer.developerId}>{developer.fullName || developer.email} · {developer.employeeCode}</option>
        ))}
      </SelectField>
    </Drawer>
  )
}
