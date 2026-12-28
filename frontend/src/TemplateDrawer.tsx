import { useCallback, useEffect, useState } from 'react'
import { send } from './api'
import { SelectField, TextField, useValidation } from './forms'
import { useAction } from './hooks'
import { describeRequirement, toRequirementRequest } from './templates'
import type { Catalog, SetupTemplate, TemplateRequirement } from './types'
import { Drawer, IconButton } from './ui'
import { check, maxLength, meaningful, required, singleLine, version } from './validation'

interface Props {
  catalog: Catalog
  templates: SetupTemplate[]
  template?: SetupTemplate
  /** Saves this project's requirements as a new template. */
  fromProject?: { projectId: string; name: string; requirements: TemplateRequirement[] }
  onClose: () => void
  onSaved: (message: string) => void
  onReload?: () => void
}

export function TemplateDrawer({ catalog, templates, template, fromProject, onClose, onSaved, onReload }: Props) {
  const action = useAction()
  const [form, setForm] = useState({
    name: template?.name ?? (fromProject ? `${fromProject.name} stack`.slice(0, 100) : ''),
    description: template?.description ?? '',
  })
  const [items, setItems] = useState<TemplateRequirement[]>(template?.requirements ?? fromProject?.requirements ?? [])
  const [missing, setMissing] = useState(false)
  const [unadded, setUnadded] = useState(false)
  const [pickerBlocked, setPickerBlocked] = useState(false)
  const reportPending = useCallback((pending: boolean) => {
    setUnadded(pending)
    if (!pending) setPickerBlocked(false)
  }, [])
  const taken = templates.some(
    (other) =>
      other.setupTemplateId !== template?.setupTemplateId &&
      other.name.toLowerCase() === form.name.trim().toLowerCase(),
  )
  const validation = useValidation(
    form,
    {
      name:
        check(
          form.name,
          required('Enter a template name.'),
          singleLine('Template name'),
          maxLength(100, 'Template name'),
          meaningful('Template name'),
        ) || (taken ? 'A template with this name already exists.' : ''),
      description: maxLength(500, 'Description')(form.description),
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function submit() {
    const valid = validation.validate()
    setMissing(items.length === 0)
    setPickerBlocked(unadded)
    if (!valid || items.length === 0 || unadded) return
    const details = { name: form.name.trim(), description: form.description.trim() }
    const requirements = items.map(toRequirementRequest)
    const saved = await action.run(() =>
      template
        ? send(`/api/templates/${template.setupTemplateId}`, 'PUT', {
            ...details,
            requirements,
            revision: template.revision,
          })
        : send(
            '/api/templates',
            'POST',
            fromProject ? { ...details, fromProjectId: Number(fromProject.projectId) } : { ...details, requirements },
          ),
    )
    if (saved) onSaved(template ? 'Template saved.' : `Template ${details.name} created.`)
  }

  return (
    <Drawer
      wide
      title={template ? 'Edit template' : fromProject ? 'Save as template' : 'New template'}
      submitLabel={template ? 'Save changes' : 'Create template'}
      action={action}
      onClose={onClose}
      onSubmit={submit}
      onReload={onReload}
      hideError={validation.showsServerError}
    >
      <TextField
        label="Template name"
        binding={validation.field('name')}
        counter={100}
        placeholder="e.g. Frontend stack"
        autoComplete="off"
      />
      <TextField label="Description" optional binding={validation.field('description')} counter={500} />
      <div className="stack">
        <b>Requirements</b>
        {items.length ? (
          <ul className="list">
            {items.map((item) => (
              <li key={item.softwareKey}>
                <span className="grow">{describeRequirement(item)}</span>
                {fromProject ? null : (
                  <IconButton
                    icon="trash"
                    danger
                    label={`Remove ${item.softwareName}`}
                    onClick={() => setItems(items.filter((other) => other.softwareKey !== item.softwareKey))}
                  />
                )}
              </li>
            ))}
          </ul>
        ) : (
          <p className={missing ? 'field-error' : 'muted small'} role={missing ? 'alert' : undefined}>
            {missing ? 'Add at least one requirement to the template.' : 'No requirements added yet.'}
          </p>
        )}
      </div>
      {fromProject ? null : (
        <RequirementPicker
          catalog={catalog}
          taken={new Set(items.map((item) => item.softwareKey))}
          blocked={pickerBlocked}
          onPendingChange={reportPending}
          onAdd={(item) => {
            setItems([...items, item])
            setMissing(false)
            setUnadded(false)
            setPickerBlocked(false)
          }}
        />
      )}
    </Drawer>
  )
}

const EMPTY_ITEM = { softwareKey: '', versionRule: 'Latest', requiredVersion: '' }

function RequirementPicker({
  catalog,
  taken,
  blocked,
  onPendingChange,
  onAdd,
}: {
  catalog: Catalog
  taken: Set<string>
  blocked: boolean
  onPendingChange: (pending: boolean) => void
  onAdd: (item: TemplateRequirement) => void
}) {
  const [form, setForm] = useState(EMPTY_ITEM)
  const pending = Boolean(form.softwareKey)
  const software = catalog.software.find((option) => option.key === form.softwareKey)

  useEffect(() => {
    onPendingChange(pending)
  }, [pending, onPendingChange])
  const setting = catalog.settings.find((option) => option.key === form.softwareKey)
  const needsVersion = Boolean(software) && form.versionRule !== 'Latest'
  const validation = useValidation(
    form,
    {
      softwareKey: required('Choose software or a setting.')(form.softwareKey),
      requiredVersion: needsVersion
        ? version(software!.name, software!.available, form.versionRule)(form.requiredVersion)
        : '',
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
  )

  function add() {
    if (!validation.validate()) return
    onAdd(
      setting
        ? {
            category: 'Setting',
            softwareKey: setting.key,
            softwareName: setting.name,
            requiredVersion: 'Enabled',
            versionRule: 'Latest',
            approvedSource: 'Built-in agent setting',
          }
        : {
            category: 'Software',
            softwareKey: software!.key,
            softwareName: software!.name,
            requiredVersion: needsVersion ? form.requiredVersion.trim() : 'Latest approved',
            versionRule: form.versionRule,
            approvedSource: software!.approvedSource,
          },
    )
    setForm(EMPTY_ITEM)
    validation.reset()
  }

  const available = <T extends { key: string; name: string }>(options: T[]) =>
    options.filter((option) => !taken.has(option.key)).sort((a, b) => a.name.localeCompare(b.name))

  return (
    <fieldset
      className="stack"
      onKeyDown={(event) => {
        if (event.key === 'Enter' && event.target instanceof HTMLInputElement) {
          event.preventDefault()
          add()
        }
      }}
    >
      <legend>Add a requirement</legend>
      <SelectField label="Software or setting" binding={validation.field('softwareKey')} hint={setting?.description}>
        <option value="">Select...</option>
        <optgroup label="Software">
          {available(catalog.software).map((option) => (
            <option key={option.key} value={option.key}>
              {option.name}
            </option>
          ))}
        </optgroup>
        <optgroup label="Settings">
          {available(catalog.settings).map((option) => (
            <option key={option.key} value={option.key}>
              {option.name}
            </option>
          ))}
        </optgroup>
      </SelectField>
      {software ? (
        <SelectField label="Version rule" binding={validation.field('versionRule')}>
          {catalog.versionRules.map((rule) => (
            <option key={rule} value={rule}>
              {rule}
            </option>
          ))}
        </SelectField>
      ) : null}
      {needsVersion ? (
        <TextField
          label="Version"
          binding={validation.field('requiredVersion')}
          autoComplete="off"
          hint={software!.available ? `Available: ${software!.available.description}` : undefined}
        />
      ) : null}
      <div>
        <button type="button" onClick={add}>
          Add to template
        </button>
      </div>
      {blocked ? (
        <p className="field-error" role="alert">
          Add the selected requirement, or clear the selection.
        </p>
      ) : null}
    </fieldset>
  )
}
