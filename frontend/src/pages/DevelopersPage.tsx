import { useState } from 'react'
import type { ChangeEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Icon } from '../icons'
import type { Developer, Project } from '../types'
import { Badge, Drawer, IconButton, Messages, Page, Panel, PasswordRules, Person, Pills, Table, labelOf, send, useAction, useApi } from '../ui'

interface DeveloperForm {
  email: string
  fullName: string
  employeeCode: string
  password: string
  newPassword: string
  isActive: boolean
  projectIds: number[]
}

type TextField = 'email' | 'fullName' | 'employeeCode' | 'password' | 'newPassword'

const EMPTY: DeveloperForm = { email: '', fullName: '', employeeCode: '', password: '', newPassword: '', isActive: true, projectIds: [] }

export default function DevelopersPage() {
  const developers = useApi<Developer[]>('/api/developers')
  const projects = useApi<Project[]>('/api/projects')
  const action = useAction()
  const [params, setParams] = useSearchParams()
  const [open, setOpen] = useState(params.has('new'))
  const [editingId, setEditingId] = useState<number | null>(null)
  const [form, setForm] = useState(EMPTY)
  const [filter, setFilter] = useState('')

  const set = (field: TextField) => (event: ChangeEvent<HTMLInputElement>) => setForm({ ...form, [field]: event.target.value })

  function close() {
    setOpen(false)
    setEditingId(null)
    setForm(EMPTY)
    if (params.has('new')) setParams({}, { replace: true })
  }

  function cancel() {
    action.clear()
    close()
  }

  function add() {
    action.clear()
    setEditingId(null)
    setForm(EMPTY)
    setOpen(true)
  }

  function edit(item: Developer) {
    action.clear()
    setEditingId(item.developerId)
    setForm({ ...EMPTY, email: item.email, fullName: item.fullName, employeeCode: item.employeeCode, isActive: item.isActive })
    setOpen(true)
  }

  function toggleProject(id: number) {
    const projectIds = form.projectIds.includes(id) ? form.projectIds.filter((item) => item !== id) : [...form.projectIds, id]
    setForm({ ...form, projectIds })
  }

  async function submit() {
    const saved = await action.run(
      () => (editingId
        ? send(`/api/developers/${editingId}`, 'PUT', {
          email: form.email, fullName: form.fullName, employeeCode: form.employeeCode,
          isActive: form.isActive, newPassword: form.newPassword || null,
        })
        : send('/api/developers', 'POST', {
          email: form.email, fullName: form.fullName, employeeCode: form.employeeCode || null,
          password: form.password, projectIds: form.projectIds,
        })),
      editingId ? 'Developer updated.' : 'Developer account created.',
    )
    if (saved) {
      close()
      developers.reload()
    }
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
      actions={<button type="button" className="primary" onClick={add}><Icon name="plus" small />Add developer</button>}
    >
      <Messages error={(open ? '' : action.error) || developers.error || projects.error} message={action.message} />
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
                <IconButton icon="edit" label={`Edit ${item.email}`} onClick={() => edit(item)} />
                <IconButton icon="trash" danger label={`Remove ${item.email}`} onClick={() => remove(item)} disabled={action.busy} />
              </td>
            </tr>
          )) ?? null}
        />
      </Panel>
      {open ? (
        <Drawer
          title={editingId ? 'Edit developer' : 'Add developer'}
          submitLabel={editingId ? 'Save changes' : 'Create developer'}
          action={action}
          onClose={cancel}
          onSubmit={submit}
        >
          <label>Full name<input value={form.fullName} onChange={set('fullName')} maxLength={150} /></label>
          <label>Work email<input type="email" value={form.email} onChange={set('email')} required /></label>
          <label>Employee code
            <input value={form.employeeCode} onChange={set('employeeCode')} required={Boolean(editingId)} placeholder={editingId ? '' : 'Generated automatically'} />
          </label>
          {editingId ? (
            <>
              <label>New password<input type="password" value={form.newPassword} onChange={set('newPassword')} minLength={8} placeholder="Leave empty to keep" autoComplete="new-password" /></label>
              {form.newPassword ? <PasswordRules password={form.newPassword} /> : null}
              <label className="check">
                <input type="checkbox" checked={form.isActive} onChange={(event) => setForm({ ...form, isActive: event.target.checked })} />
                Account active
              </label>
            </>
          ) : (
            <>
              <label>Temporary password<input type="password" value={form.password} onChange={set('password')} required minLength={8} autoComplete="new-password" /></label>
              <PasswordRules password={form.password} />
              {projects.data?.length ? (
                <fieldset>
                  <legend>Assign projects</legend>
                  {projects.data.map((project) => (
                    <label key={project.projectId} className="check">
                      <input type="checkbox" checked={form.projectIds.includes(project.projectId)} onChange={() => toggleProject(project.projectId)} />
                      {project.name}
                    </label>
                  ))}
                </fieldset>
              ) : null}
            </>
          )}
        </Drawer>
      ) : null}
    </Page>
  )
}
