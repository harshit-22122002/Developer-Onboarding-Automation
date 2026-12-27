import { useState } from 'react'
import type { ChangeEvent, SubmitEvent } from 'react'
import type { Developer, Project } from '../types'
import { Badge, Messages, Page, Panel, Table, send, useAction, useApi } from '../ui'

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
  const [editingId, setEditingId] = useState<number | null>(null)
  const [form, setForm] = useState(EMPTY)

  const set = (field: TextField) => (event: ChangeEvent<HTMLInputElement>) => setForm({ ...form, [field]: event.target.value })

  function reset() {
    setEditingId(null)
    setForm(EMPTY)
  }

  function edit(item: Developer) {
    setEditingId(item.developerId)
    setForm({ ...EMPTY, email: item.email, fullName: item.fullName, employeeCode: item.employeeCode, isActive: item.isActive })
  }

  function toggleProject(id: number) {
    const projectIds = form.projectIds.includes(id) ? form.projectIds.filter((item) => item !== id) : [...form.projectIds, id]
    setForm({ ...form, projectIds })
  }

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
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
      reset()
      developers.reload()
    }
  }

  async function remove(item: Developer) {
    if (!window.confirm(`Remove ${item.email}? Accounts with history are deactivated instead of deleted.`)) return
    // The server says whether the account was deleted or only deactivated.
    if (await action.run(() => send<{ message: string }>(`/api/developers/${item.developerId}`, 'DELETE'), (result) => result.message)) {
      reset()
      developers.reload()
    }
  }

  return (
    <Page title="Developers" subtitle="Create developer accounts and follow their onboarding.">
      <Messages error={action.error || developers.error || projects.error} message={action.message} />
      <Panel title={editingId ? 'Edit developer' : 'Add developer'}>
        <form className="form-grid" onSubmit={submit}>
          <label>Full name<input value={form.fullName} onChange={set('fullName')} maxLength={150} /></label>
          <label>Email<input type="email" value={form.email} onChange={set('email')} required /></label>
          <label>Employee code<input value={form.employeeCode} onChange={set('employeeCode')} required={Boolean(editingId)} placeholder={editingId ? '' : 'Generated if empty'} /></label>
          {editingId ? (
            <>
              <label>New password<input type="password" value={form.newPassword} onChange={set('newPassword')} minLength={8} placeholder="Leave empty to keep" autoComplete="new-password" /></label>
              <label className="check">
                <input type="checkbox" checked={form.isActive} onChange={(event) => setForm({ ...form, isActive: event.target.checked })} />
                Account active
              </label>
            </>
          ) : (
            <>
              <label>Temporary password<input type="password" value={form.password} onChange={set('password')} required minLength={8} autoComplete="new-password" /></label>
              <fieldset>
                <legend>Assign projects</legend>
                {projects.data?.map((project) => (
                  <label key={project.projectId} className="check">
                    <input type="checkbox" checked={form.projectIds.includes(project.projectId)} onChange={() => toggleProject(project.projectId)} />
                    {project.name}
                  </label>
                ))}
              </fieldset>
            </>
          )}
          <div className="row">
            <button type="submit" className="primary" disabled={action.busy}>{editingId ? 'Save changes' : 'Create developer'}</button>
            {editingId ? <button type="button" onClick={reset}>Cancel</button> : null}
          </div>
        </form>
      </Panel>
      <Panel title="All developers">
        <Table
          columns={['Code', 'Name', 'Email', 'Onboarding', 'Account', 'Projects', '']}
          rows={developers.data?.map((item) => (
            <tr key={item.developerId}>
              <td>{item.employeeCode}</td>
              <td>{item.fullName || '—'}</td>
              <td>{item.email}</td>
              <td><Badge value={item.onboardingStatus} /></td>
              <td>{item.isActive ? 'Active' : 'Inactive'}</td>
              <td>{item.projects.map((project) => project.name).join(', ') || '—'}</td>
              <td className="row">
                <button type="button" onClick={() => edit(item)}>Edit</button>
                <button type="button" className="danger" onClick={() => remove(item)}>Remove</button>
              </td>
            </tr>
          )) ?? null}
        />
      </Panel>
    </Page>
  )
}
