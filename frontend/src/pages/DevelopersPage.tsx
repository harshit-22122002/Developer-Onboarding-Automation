import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { TextField, useValidation } from '../forms'
import { Icon } from '../icons'
import type { Developer, Project } from '../types'
import { Badge, Drawer, IconButton, Messages, Page, Panel, PasswordRules, Person, Pills, Table, Warnings, labelOf, send, useAction, useApi } from '../ui'
import { check, email, employeeCode, maxLength, password, required, singleLine } from '../validation'

export default function DevelopersPage() {
  const developers = useApi<Developer[]>('/api/developers')
  const projects = useApi<Project[]>('/api/projects')
  const action = useAction()
  const [params, setParams] = useSearchParams()
  const [editing, setEditing] = useState<Developer | 'new' | null>(params.has('new') ? 'new' : null)
  const [filter, setFilter] = useState('')
  const [warnings, setWarnings] = useState<string[]>([])

  function close() {
    setEditing(null)
    if (params.has('new')) setParams({}, { replace: true })
  }

  function open(target: Developer | 'new') {
    action.clear()
    setWarnings([])
    setEditing(target)
  }

  function saved(message: string, developer: Developer) {
    close()
    setWarnings(developer.warnings ?? [])
    action.run(async () => undefined, message)
    developers.reload()
  }

  async function remove(item: Developer) {
    if (!window.confirm(`Remove ${item.email}? Accounts with history are deactivated instead of deleted.`)) return
    // The server says whether the account was deleted or only deactivated.
    if (await action.run(() => send<{ message: string }>(`/api/developers/${item.developerId}`, 'DELETE'), (result) => result.message)) {
      developers.reload()
    }
  }

  const all = developers.data
  const count = (status: string) => all?.filter((item) => item.onboardingStatus === status).length ?? 0
  const shown = all?.filter((item) => !filter || item.onboardingStatus === filter)

  return (
    <Page
      title="Developers"
      subtitle="Create accounts, assign projects and follow each developer’s onboarding."
      actions={<button type="button" className="primary" onClick={() => open('new')}><Icon name="plus" small />Add developer</button>}
    >
      <Messages error={action.error} message={action.message} />
      <Messages error={developers.error || projects.error} onRetry={() => { developers.reload(); projects.reload() }} />
      <Warnings title="Check these software conflicts" items={warnings} />
      <Pills
        label="Filter by onboarding status"
        value={filter}
        onChange={setFilter}
        options={[['', `All ${all?.length ?? ''}`], ...['Pending', 'InProgress', 'Completed'].map((status): [string, string] => [status, `${labelOf(status)} ${count(status)}`])]}
      />
      <Panel flush>
        <Table
          columns={['Developer', 'Employee code', 'Projects', 'Onboarding', 'Account', '']}
          empty="No developers found."
          rows={shown?.map((item) => (
            <tr key={item.developerId}>
              <td><Person name={item.fullName || item.email} detail={item.fullName ? item.email : undefined} /></td>
              <td className="mono">{item.employeeCode}</td>
              <td>
                {item.projects.length ? (
                  <div className="row">{item.projects.map((project) => <Link key={project.projectId} className="chip" to={`/admin/projects/${project.projectId}`}>{project.name}</Link>)}</div>
                ) : <Link to="/admin/projects">Assign a project</Link>}
              </td>
              <td><Badge value={item.onboardingStatus} /></td>
              <td><Badge value={item.isActive ? 'Active' : 'Inactive'} /></td>
              <td className="actions">
                <IconButton icon="edit" label={`Edit ${item.email}`} onClick={() => open(item)} />
                <IconButton icon="trash" danger label={`Remove ${item.email}`} onClick={() => remove(item)} disabled={action.busy} />
              </td>
            </tr>
          )) ?? (developers.error ? [] : null)}
        />
      </Panel>
      {editing ? (
        <DeveloperDrawer
          developer={editing === 'new' ? null : editing}
          others={(all ?? []).filter((item) => editing === 'new' || item.developerId !== editing.developerId)}
          projects={projects.data ?? []}
          onClose={close}
          onSaved={saved}
          onReload={() => { close(); developers.reload() }}
        />
      ) : null}
    </Page>
  )
}

interface DrawerInput {
  developer: Developer | null
  others: Developer[]
  projects: Project[]
  onClose: () => void
  onSaved: (message: string, developer: Developer) => void
  onReload: () => void
}

function DeveloperDrawer({ developer, others, projects, onClose, onSaved, onReload }: DrawerInput) {
  const action = useAction()
  const [form, setForm] = useState({
    fullName: developer?.fullName ?? '', email: developer?.email ?? '', employeeCode: developer?.employeeCode ?? '', password: '', newPassword: '',
  })
  const [isActive, setIsActive] = useState(developer?.isActive ?? true)
  const [projectIds, setProjectIds] = useState<number[]>([])
  const same = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase()

  const validation = useValidation(form, {
    fullName: check(form.fullName, singleLine('Full name'), maxLength(150, 'Full name')),
    email: check(form.email, email, (value) => (others.some((item) => same(item.email, value)) ? 'Email is already registered.' : '')),
    employeeCode: check(form.employeeCode, developer ? required('Enter an employee code.') : () => '', employeeCode,
      (value) => (value.trim() && others.some((item) => same(item.employeeCode, value)) ? 'Employee code is already in use.' : '')),
    password: developer ? '' : password(form.password),
    newPassword: form.newPassword ? password(form.newPassword) : '',
  }, (field, value) => setForm((previous) => ({ ...previous, [field]: value })), action.fields)

  function toggleProject(id: number) {
    setProjectIds((previous) => (previous.includes(id) ? previous.filter((item) => item !== id) : [...previous, id]))
  }

  async function submit() {
    if (!validation.validate()) return
    const common = { email: form.email.trim(), fullName: form.fullName.trim() }
    const result = await action.run(() => (developer
      ? send<Developer>(`/api/developers/${developer.developerId}`, 'PUT', {
        ...common, employeeCode: form.employeeCode.trim(), isActive, newPassword: form.newPassword || null, revision: developer.revision,
      })
      : send<Developer>('/api/developers', 'POST', {
        ...common, employeeCode: form.employeeCode.trim() || null, password: form.password, projectIds,
      })))
    if (result) onSaved(developer ? 'Developer updated.' : 'Developer account created.', result.value)
  }

  const signsOut = developer && (form.newPassword || !same(form.email, developer.email))

  return (
    <Drawer
      title={developer ? 'Edit developer' : 'Add developer'}
      submitLabel={developer ? 'Save changes' : 'Create developer'}
      action={action}
      onClose={onClose}
      onSubmit={submit}
      hideError={validation.showsServerError}
      onReload={developer ? onReload : undefined}
    >
      <TextField label="Full name" optional counter={150} binding={validation.field('fullName')} autoComplete="off" />
      <TextField label="Work email" type="email" binding={validation.field('email')} placeholder="name@company.com" autoComplete="off" />
      <TextField label="Employee code" optional={!developer} counter={30} binding={validation.field('employeeCode')}
        placeholder={developer ? '' : 'Generated automatically'} hint={developer ? undefined : 'Leave empty to generate one.'} autoComplete="off" />
      {developer ? (
        <>
          <TextField label="New password" optional type="password" binding={validation.field('newPassword')} placeholder="Leave empty to keep" autoComplete="new-password" />
          {form.newPassword ? <PasswordRules password={form.newPassword} /> : null}
          <label className="check">
            <input type="checkbox" checked={isActive} onChange={(event) => setIsActive(event.target.checked)} />
            Account active
          </label>
          {developer.isActive && !isActive ? (
            <p className="alert warn">Deactivating signs this developer out, disconnects their computers and skips their open tasks.</p>
          ) : signsOut ? <p className="alert warn">Saving signs this developer out of their current sessions.</p> : null}
        </>
      ) : (
        <>
          <TextField label="Temporary password" type="password" binding={validation.field('password')} autoComplete="new-password" />
          <PasswordRules password={form.password} />
          {projects.length ? (
            <fieldset>
              <legend>Assign projects</legend>
              {projects.map((project) => (
                <label key={project.projectId} className="check">
                  <input type="checkbox" checked={projectIds.includes(project.projectId)} onChange={() => toggleProject(project.projectId)} />
                  {project.name}
                </label>
              ))}
            </fieldset>
          ) : null}
        </>
      )}
    </Drawer>
  )
}
