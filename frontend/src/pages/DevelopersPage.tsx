import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { SelectField, TextField, useValidation } from '../forms'
import { Icon } from '../icons'
import type { Developer, Project, RegistrationOptions } from '../types'
import { Badge, Drawer, IconButton, Messages, Page, Panel, PasswordRules, Person, Pills, Table, Warnings } from '../ui'
import { labelOf } from '../format'
import { send } from '../api'
import { useAction, useApi } from '../hooks'
import { EMPLOYMENT_TYPES } from '../validation'
import { createDeveloperForm, getRequiredFields, sameText, validateDeveloperForm } from './developerForm'

export default function DevelopersPage() {
  const developers = useApi<Developer[]>('/api/developers')
  const projects = useApi<Project[]>('/api/projects')
  const options = useApi<RegistrationOptions>('/api/auth/registration')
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
    action.notify(message)
    developers.reload()
  }

  async function remove(item: Developer) {
    if (!window.confirm(`Remove ${item.email}? Accounts with history are deactivated instead of deleted.`)) return
    // The server says whether the account was deleted or only deactivated.
    if (
      await action.run(
        () => send<{ message: string }>(`/api/developers/${item.developerId}`, 'DELETE'),
        (result) => result.message,
      )
    ) {
      developers.reload()
    }
  }

  async function resendInvitation(item: Developer) {
    await action.run(
      () => send<{ message: string }>(`/api/developers/${item.developerId}/invitation`, 'POST'),
      (result) => result.message,
    )
  }

  const all = developers.data
  const count = (status: string) => all?.filter((item) => item.onboardingStatus === status).length ?? 0
  const shown = all?.filter((item) => !filter || item.onboardingStatus === filter)

  return (
    <Page
      title="Developers"
      subtitle="Create accounts, assign projects and follow each developer’s onboarding."
      actions={
        <button type="button" className="primary" onClick={() => open('new')}>
          <Icon name="plus" small />
          Add developer
        </button>
      }
    >
      <Messages error={action.error} message={action.message} />
      <Messages
        error={developers.error || projects.error}
        onRetry={() => {
          developers.reload()
          projects.reload()
        }}
      />
      <Warnings title="Check these software conflicts" items={warnings} />
      <Pills
        label="Filter by onboarding status"
        value={filter}
        onChange={setFilter}
        options={[
          ['', `All ${all?.length ?? ''}`],
          ...['Pending', 'InProgress', 'Completed'].map((status): [string, string] => [
            status,
            `${labelOf(status)} ${count(status)}`,
          ]),
        ]}
      />
      <Panel flush>
        <Table
          columns={['Developer', 'Role', 'Employee code', 'Projects', 'Onboarding', 'Account', '']}
          empty="No developers found."
          rows={
            shown?.map((item) => (
              <tr key={item.developerId}>
                <td>
                  <Person name={item.fullName || item.email} detail={item.fullName ? item.email : undefined} />
                </td>
                <td>
                  {item.profile?.jobTitle || item.profile?.department ? (
                    <>
                      <div>{item.profile.jobTitle || item.profile.department}</div>
                      {item.profile.jobTitle && item.profile.department ? (
                        <div className="muted small">{item.profile.department}</div>
                      ) : null}
                    </>
                  ) : (
                    <span className="muted">—</span>
                  )}
                </td>
                <td className="mono">{item.employeeCode}</td>
                <td>
                  {item.projects.length ? (
                    <div className="row">
                      {item.projects.map((project) => (
                        <Link key={project.projectId} className="chip" to={`/admin/projects/${project.projectId}`}>
                          {project.name}
                        </Link>
                      ))}
                    </div>
                  ) : (
                    <Link to="/admin/projects">Assign a project</Link>
                  )}
                </td>
                <td>
                  <Badge value={item.onboardingStatus} />
                </td>
                <td>
                  <Badge value={accountBadge(item)} />
                </td>
                <td className="actions">
                  {item.isActive && item.accountState === 'Invited' ? (
                    <IconButton
                      icon="mail"
                      label={`Resend invitation to ${item.email}`}
                      onClick={() => resendInvitation(item)}
                      disabled={action.busy}
                    />
                  ) : null}
                  <IconButton icon="edit" label={`Edit ${item.email}`} onClick={() => open(item)} />
                  <IconButton
                    icon="trash"
                    danger
                    label={`Remove ${item.email}`}
                    onClick={() => remove(item)}
                    disabled={action.busy}
                  />
                </td>
              </tr>
            )) ?? (developers.error ? [] : null)
          }
        />
      </Panel>
      {editing ? (
        <DeveloperDrawer
          developer={editing === 'new' ? null : editing}
          others={(all ?? []).filter((item) => editing === 'new' || item.developerId !== editing.developerId)}
          projects={projects.data ?? []}
          canInvite={options.data?.emailLinks ?? false}
          invitationExpiresIn={options.data?.invitationExpiresIn ?? ''}
          onClose={close}
          onSaved={saved}
          onReload={() => {
            close()
            developers.reload()
          }}
        />
      ) : null}
    </Page>
  )
}

function accountBadge(item: Developer): string {
  if (!item.isActive) return 'Inactive'
  return item.accountState && item.accountState !== 'Ready' ? item.accountState : 'Active'
}

interface DrawerInput {
  developer: Developer | null
  others: Developer[]
  projects: Project[]
  canInvite: boolean
  invitationExpiresIn: string
  onClose: () => void
  onSaved: (message: string, developer: Developer) => void
  onReload: () => void
}

const DEPARTMENTS = ['Engineering', 'Quality Assurance', 'DevOps', 'Data', 'Security', 'Design', 'Product', 'IT']

function DeveloperDrawer({
  developer,
  others,
  projects,
  canInvite,
  invitationExpiresIn,
  onClose,
  onSaved,
  onReload,
}: DrawerInput) {
  const action = useAction()
  const [form, setForm] = useState(() => createDeveloperForm(developer))
  const [isActive, setIsActive] = useState(developer?.isActive ?? true)
  const [projectIds, setProjectIds] = useState<number[]>([])
  const [wantsInvitation, setWantsInvitation] = useState(true)
  const invites = !developer && canInvite && wantsInvitation
  const requiredFields = getRequiredFields(developer)
  const errors = validateDeveloperForm(form, developer, others, requiredFields)
  const validation = useValidation(
    form,
    invites ? { ...errors, password: '' } : errors,
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  function toggleProject(id: number) {
    setProjectIds((previous) => (previous.includes(id) ? previous.filter((item) => item !== id) : [...previous, id]))
  }

  async function submit() {
    if (!validation.validate()) return
    const { password: temporary, newPassword, employeeCode: code, ...details } = form
    const common = Object.fromEntries(Object.entries(details).map(([key, value]) => [key, value.trim()]))
    const result = await action.run(() =>
      developer
        ? send<Developer>(`/api/developers/${developer.developerId}`, 'PUT', {
            ...common,
            employeeCode: code.trim(),
            isActive,
            newPassword: newPassword || null,
            revision: developer.revision,
          })
        : send<Developer>('/api/developers', 'POST', {
            ...common,
            employeeCode: code.trim() || null,
            password: invites ? null : temporary,
            sendInvitation: invites,
            projectIds,
          }),
    )
    if (result)
      onSaved(
        developer
          ? 'Developer updated.'
          : invites
            ? 'Developer account created. An invitation is on its way.'
            : 'Developer account created. A welcome email is on its way.',
        result.value,
      )
  }

  const signsOut = developer && (form.newPassword || !sameText(form.email, developer.email))

  return (
    <Drawer
      wide
      title={developer ? 'Edit developer' : 'Add developer'}
      submitLabel={developer ? 'Save changes' : 'Create developer'}
      action={action}
      onClose={onClose}
      onSubmit={submit}
      hideError={validation.showsServerError}
      onReload={developer ? onReload : undefined}
    >
      <fieldset className="form-section">
        <legend>Personal details</legend>
        <TextField
          label="Full name"
          optional={!requiredFields.fullName}
          counter={150}
          binding={validation.field('fullName')}
          autoComplete="off"
        />
        <TextField
          label="Work email"
          type="email"
          binding={validation.field('email')}
          placeholder="name@company.com"
          autoComplete="off"
        />
        <TextField
          label="Phone number"
          optional
          type="tel"
          binding={validation.field('phoneNumber')}
          placeholder="+91 98765 43210"
          autoComplete="off"
        />
        <TextField
          label="Employee code"
          optional={!developer}
          counter={30}
          binding={validation.field('employeeCode')}
          placeholder={developer ? '' : 'Generated automatically'}
          hint={developer ? undefined : 'Leave empty to generate one.'}
          autoComplete="off"
        />
      </fieldset>
      <fieldset className="form-section">
        <legend>Employment</legend>
        <TextField
          label="Job title"
          optional={!requiredFields.jobTitle}
          counter={100}
          binding={validation.field('jobTitle')}
          placeholder="Software Engineer"
          autoComplete="off"
        />
        <TextField
          label="Department"
          optional={!requiredFields.department}
          counter={100}
          binding={validation.field('department')}
          list="departments"
          placeholder="Engineering"
          autoComplete="off"
        />
        <datalist id="departments">
          {DEPARTMENTS.map((item) => (
            <option key={item} value={item} />
          ))}
        </datalist>
        <TextField
          label="Team"
          optional
          counter={100}
          binding={validation.field('team')}
          placeholder="Payments"
          autoComplete="off"
        />
        <TextField
          label="Location"
          optional
          counter={100}
          binding={validation.field('location')}
          placeholder="Office or Remote"
          autoComplete="off"
        />
        <SelectField
          label="Employment type"
          optional={!requiredFields.employmentType}
          binding={validation.field('employmentType')}
        >
          {requiredFields.employmentType ? null : <option value="">Not set</option>}
          {EMPLOYMENT_TYPES.map((item) => (
            <option key={item} value={item}>
              {item}
            </option>
          ))}
        </SelectField>
        <TextField
          label="Start date"
          optional={!requiredFields.startDate}
          type="date"
          binding={validation.field('startDate')}
        />
      </fieldset>
      <fieldset className="form-section">
        <legend>Reporting manager</legend>
        <TextField
          label="Manager name"
          optional
          counter={150}
          binding={validation.field('managerName')}
          autoComplete="off"
        />
        <TextField
          label="Manager email"
          optional
          type="email"
          binding={validation.field('managerEmail')}
          placeholder="manager@company.com"
          hint="Gets an email when onboarding starts and finishes."
          autoComplete="off"
        />
      </fieldset>
      <fieldset className="form-section single">
        <legend>Account access</legend>
        {developer ? (
          <>
            <TextField
              label="New password"
              optional
              type="password"
              binding={validation.field('newPassword')}
              placeholder="Leave empty to keep"
              hint="The developer must replace this temporary password at their next sign-in."
              autoComplete="new-password"
            />
            {form.newPassword ? <PasswordRules password={form.newPassword} /> : null}
            <label className="check">
              <input type="checkbox" checked={isActive} onChange={(event) => setIsActive(event.target.checked)} />
              Account active
            </label>
            {developer.isActive && !isActive ? (
              <p className="alert warn">
                Deactivating signs this developer out, disconnects their computers and skips their open tasks. Project
                .env values are removed from their computers, and you will be reminded to rotate shared secrets.
              </p>
            ) : signsOut ? (
              <p className="alert warn">Saving signs this developer out of their current sessions.</p>
            ) : null}
          </>
        ) : (
          <>
            {canInvite ? (
              <label className="check">
                <input
                  type="checkbox"
                  checked={wantsInvitation}
                  onChange={(event) => setWantsInvitation(event.target.checked)}
                />
                Email an invitation so the developer chooses their own password
              </label>
            ) : null}
            {invites && invitationExpiresIn ? (
              <p className="muted small">
                The invitation link works once and expires in {invitationExpiresIn}.
              </p>
            ) : invites ? null : (
              <>
                <TextField
                  label="Temporary password"
                  type="password"
                  binding={validation.field('password')}
                  autoComplete="new-password"
                  hint="Share this password privately. The developer must replace it at their first sign-in."
                />
                <PasswordRules password={form.password} />
              </>
            )}
            {projects.length ? (
              <div className="project-choices" role="group" aria-label="Assign projects">
                <b>Assign projects</b>
                {projects.map((project) => (
                  <label key={project.projectId} className="check">
                    <input
                      type="checkbox"
                      checked={projectIds.includes(project.projectId)}
                      onChange={() => toggleProject(project.projectId)}
                    />
                    {project.name}
                  </label>
                ))}
              </div>
            ) : null}
          </>
        )}
      </fieldset>
    </Drawer>
  )
}
