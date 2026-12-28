import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { SelectField, TextArea, TextField, useValidation } from './forms'
import { summarizeTemplate } from './templates'
import type { Project, ProjectDetail, SetupTemplate } from './types'
import { Drawer, Messages, Panel } from './ui'
import { send } from './api'
import { useAction, useApi } from './hooks'
import { check, folderName, maxLength, meaningful, required, singleLine, uniqueName } from './validation'

function useProjectForm(project: ProjectDetail | undefined, onSaved: (projectId: number) => void) {
  const action = useAction()
  const projects = useApi<Project[]>('/api/projects')
  const templates = useApi<SetupTemplate[]>(project ? null : '/api/templates')
  const [form, setForm] = useState({
    name: project?.name ?? '',
    description: project?.description ?? '',
    instructions: project?.instructions ?? '',
    templateId: '',
  })
  const template = templates.data?.find((item) => String(item.setupTemplateId) === form.templateId)
  const others = (projects.data ?? []).filter((item) => item.projectId !== project?.projectId).map((item) => item.name)
  const validation = useValidation(
    form,
    {
      name: check(
        form.name,
        required('Enter a project name.'),
        singleLine('Project name'),
        maxLength(150, 'Project name'),
        meaningful('Project name'),
        uniqueName(others, 'project'),
      ),
      description: maxLength(1000, 'Description')(form.description),
      instructions: maxLength(4000, 'Instructions')(form.instructions),
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function submit() {
    if (action.busy || !validation.validate()) return
    if (!project && templates.data === null) return
    const body = {
      name: form.name.trim(),
      description: form.description.trim(),
      instructions: form.instructions.trim(),
    }
    const saved = await action.run(() =>
      project
        ? send<ProjectDetail>(`/api/projects/${project.projectId}`, 'PUT', { ...body, revision: project.revision })
        : send<ProjectDetail>('/api/projects', 'POST', {
            ...body,
            templateId: form.templateId ? Number(form.templateId) : null,
          }),
    )
    if (saved) onSaved(saved.value.projectId)
  }

  const folder = project?.folderName || (form.name.trim() ? folderName(form.name) : '')
  const fields = (
    <>
      <TextField
        label="Project name"
        binding={validation.field('name')}
        counter={150}
        hint={
          folder ? (
            <>
              Workspace folder: <span className="mono">DevOnboarding\{folder}</span>
              {project ? ' (stays the same when renamed)' : ''}
            </>
          ) : undefined
        }
      />
      <TextField label="Description" optional counter={1000} binding={validation.field('description')} />
      <TextArea
        label="Setup instructions"
        optional
        counter={4000}
        rows={4}
        binding={validation.field('instructions')}
        placeholder="Anything developers should know"
      />
      {project ? null : templates.error ? (
        <Messages error={templates.error} onRetry={templates.reload} />
      ) : templates.data === null ? (
        <p className="muted small">Loading templates...</p>
      ) : templates.data.length ? (
        <SelectField
          label="Setup template"
          optional
          binding={validation.field('templateId')}
          hint={template ? summarizeTemplate(template) : 'Copies the template’s requirements into this project.'}
        >
          <option value="">No template</option>
          {templates.data.map((item) => (
            <option key={item.setupTemplateId} value={item.setupTemplateId}>
              {item.name}
            </option>
          ))}
        </SelectField>
      ) : null}
    </>
  )
  return { action, validation, submit, fields }
}

export function ProjectDrawer({ onClose, onSaved }: { onClose: () => void; onSaved: (projectId: number) => void }) {
  const { action, validation, submit, fields } = useProjectForm(undefined, onSaved)
  return (
    <Drawer
      title="New project"
      submitLabel="Create project"
      action={action}
      onClose={onClose}
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      {fields}
      <p className="muted small">You can add software, repositories and environment variables next.</p>
    </Drawer>
  )
}

/** Key this by the project's revision so a saved or reloaded project starts from its stored values. */
export function ProjectForm({
  project,
  onSaved,
  onReload,
}: {
  project: ProjectDetail
  onSaved: () => void
  onReload: () => void
}) {
  const { action, validation, submit, fields } = useProjectForm(project, onSaved)

  function handle(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    submit()
  }

  return (
    <Panel title="Project details">
      <form className="stack" onSubmit={handle} noValidate>
        {action.status === 409 && !validation.showsServerError ? (
          <div className="alert error between" role="alert">
            <span>{action.error}</span>
            <button type="button" className="sm" onClick={onReload}>
              Reload
            </button>
          </div>
        ) : (
          <Messages error={validation.showsServerError ? '' : action.error} />
        )}
        {fields}
        <div>
          <button type="submit" className="primary" disabled={action.busy}>
            {action.busy ? 'Saving...' : 'Save changes'}
          </button>
        </div>
      </form>
    </Panel>
  )
}
