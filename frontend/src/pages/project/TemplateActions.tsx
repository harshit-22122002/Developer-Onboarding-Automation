import { useState } from 'react'
import { Link } from 'react-router-dom'
import { send } from '../../api'
import { SelectField, useValidation } from '../../forms'
import { useAction, useApi } from '../../hooks'
import { TemplateDrawer } from '../../TemplateDrawer'
import { describeApplied, summarizeTemplate } from '../../templates'
import type { ApplyTemplateResult, Catalog, Requirement, SetupTemplate } from '../../types'
import { Drawer } from '../../ui'
import { required } from '../../validation'
import type { SectionProps } from './section'

interface Props {
  section: SectionProps
  projectName: string
  items: Requirement[]
  catalog: Catalog
}

export function TemplateActions({ section, projectName, items, catalog }: Props) {
  const templates = useApi<SetupTemplate[]>('/api/templates')
  const [open, setOpen] = useState<'apply' | 'save' | null>(null)

  function show(next: 'apply' | 'save') {
    section.action.clear()
    templates.reload()
    setOpen(next)
  }

  function done(message: string) {
    setOpen(null)
    templates.reload()
    section.saved(message)
  }

  return (
    <>
      <button type="button" onClick={() => show('apply')}>
        Apply template
      </button>
      {items.length ? (
        <button type="button" onClick={() => show('save')}>
          Save as template
        </button>
      ) : null}
      {open === 'apply' ? (
        <ApplyDrawer
          projectId={section.projectId}
          templates={templates.data ?? []}
          loadError={templates.error}
          onClose={() => setOpen(null)}
          onApplied={done}
        />
      ) : null}
      {open === 'save' ? (
        <TemplateDrawer
          catalog={catalog}
          templates={templates.data ?? []}
          fromProject={{ projectId: section.projectId, name: projectName, requirements: items }}
          onClose={() => setOpen(null)}
          onSaved={done}
        />
      ) : null}
    </>
  )
}

function ApplyDrawer({
  projectId,
  templates,
  loadError,
  onClose,
  onApplied,
}: {
  projectId: string
  templates: SetupTemplate[]
  loadError: string
  onClose: () => void
  onApplied: (message: string) => void
}) {
  const action = useAction()
  const [form, setForm] = useState({ templateId: '' })
  const validation = useValidation(form, { templateId: required('Choose a template.')(form.templateId) }, (_, value) =>
    setForm({ templateId: value }),
  )
  const chosen = templates.find((template) => String(template.setupTemplateId) === form.templateId)

  async function submit() {
    if (!validation.validate() || !chosen) return
    const result = await action.run(() =>
      send<ApplyTemplateResult>(`/api/projects/${projectId}/templates/${chosen.setupTemplateId}`, 'POST'),
    )
    if (result) onApplied(describeApplied(chosen.name, result.value))
  }

  return (
    <Drawer
      title="Apply template"
      submitLabel="Apply"
      action={action}
      onClose={onClose}
      onSubmit={submit}
      readOnly={!templates.length}
    >
      {loadError ? <p className="alert error">{loadError}</p> : null}
      {templates.length ? (
        <>
          <SelectField
            label="Template"
            binding={validation.field('templateId')}
            hint={chosen ? summarizeTemplate(chosen) : undefined}
          >
            <option value="">Select...</option>
            {templates.map((template) => (
              <option key={template.setupTemplateId} value={template.setupTemplateId}>
                {template.name}
              </option>
            ))}
          </SelectField>
          <p className="muted small">Requirements this project already has for the same software stay as they are.</p>
        </>
      ) : loadError ? null : (
        <p className="muted">
          No templates yet. <Link to="/admin/templates">Create a template</Link> first.
        </p>
      )}
    </Drawer>
  )
}
