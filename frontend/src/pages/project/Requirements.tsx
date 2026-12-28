import { send } from '../../api'
import { SelectField, TextField, useValidation } from '../../forms'
import type { Catalog, CatalogOption, Requirement } from '../../types'
import { Drawer, Empty, IconButton, Panel, Table, Tile, AddButton } from '../../ui'
import { required, version } from '../../validation'
import { useEditor, useEditorForm } from './section'
import { TemplateActions } from './TemplateActions'
import type { EditorProps, SectionProps } from './section'

const RULE_LABELS: Record<string, string> = {
  Minimum: 'Minimum — this version or newer',
  Exact: 'Exact — this version only',
  Latest: 'Latest — newest approved',
}

export function Requirements({
  items,
  catalog,
  projectName,
  ...section
}: SectionProps & { items: Requirement[]; catalog: Catalog; projectName: string }) {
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
        actions={
          <>
            <TemplateActions section={section} projectName={projectName} items={items} catalog={catalog} />
            <AddButton onClick={() => editor.open('new')}>Add software</AddButton>
          </>
        }
      >
        {items.length === 0 ? (
          <Empty>No software requirements yet.</Empty>
        ) : (
          <Table
            columns={['Software', 'Required version', 'Rule', 'Source', '']}
            rows={items.map((item) => (
              <tr key={item.requirementId}>
                <td>
                  <div className="person">
                    <Tile icon="box" small />
                    <b>{item.softwareName}</b>
                  </div>
                </td>
                <td className="mono">
                  {item.category === 'Setting'
                    ? '—'
                    : item.versionRule === 'Latest'
                      ? 'Latest'
                      : item.requiredVersion || 'Any'}
                </td>
                <td>
                  <span className="chip">{item.category === 'Setting' ? 'Setting' : item.versionRule}</span>
                </td>
                <td className="muted">{item.approvedSource}</td>
                <td className="actions">
                  {item.category === 'Setting' ? null : (
                    <IconButton icon="edit" label={`Edit ${item.softwareName}`} onClick={() => editor.open(item)} />
                  )}
                  <IconButton
                    icon="trash"
                    danger
                    label={`Remove ${item.softwareName}`}
                    onClick={() => remove(item)}
                    disabled={section.action.busy}
                  />
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {editor.editing ? (
        <RequirementDrawer
          section={section}
          item={editor.editing === 'new' ? null : editor.editing}
          items={items}
          catalog={catalog}
          onClose={editor.close}
        />
      ) : null}
    </>
  )
}

const EMPTY_REQUIREMENT = { category: 'Software', softwareKey: '', versionRule: 'Minimum', requiredVersion: '' }

function RequirementDrawer({
  section,
  item,
  items,
  catalog,
  onClose,
}: EditorProps<Requirement> & { catalog: Catalog }) {
  const { form, setForm, change, action, save, drawer } = useEditorForm(
    section,
    item
      ? {
          category: item.category,
          softwareKey: item.softwareKey,
          versionRule: item.versionRule,
          requiredVersion: item.versionRule === 'Latest' ? '' : item.requiredVersion,
        }
      : EMPTY_REQUIREMENT,
    onClose,
  )
  const isSetting = form.category === 'Setting'
  const taken = new Set(
    items.filter((other) => other.requirementId !== item?.requirementId).map((other) => other.softwareKey),
  )
  const options: CatalogOption[] = isSetting
    ? catalog.settings
    : [...catalog.software].sort((a, b) => a.name.localeCompare(b.name))
  const setting = isSetting ? catalog.settings.find((option) => option.key === form.softwareKey) : undefined
  const software = isSetting ? undefined : catalog.software.find((option) => option.key === form.softwareKey)
  const needsVersion = !isSetting && form.versionRule !== 'Latest'
  const validation = useValidation(
    form,
    {
      softwareKey:
        required(isSetting ? 'Choose a setting.' : 'Choose software.')(form.softwareKey) ||
        (taken.has(form.softwareKey) ? 'This project already has a requirement for that item.' : ''),
      requiredVersion: needsVersion
        ? version(software?.name ?? 'This software', software?.available, form.versionRule)(form.requiredVersion)
        : '',
    },
    (field, value) =>
      field === 'category' ? setForm({ ...EMPTY_REQUIREMENT, category: value }) : change(field, value),
    action.fields,
  )

  function submit() {
    if (!validation.validate()) return
    const body = isSetting
      ? { category: 'Setting', softwareKey: form.softwareKey }
      : {
          ...form,
          requiredVersion: needsVersion ? form.requiredVersion.trim() : null,
          approvedSource: item?.approvedSource,
        }
    if (item)
      save(
        () => send(`/api/requirements/${item.requirementId}`, 'PUT', { ...body, revision: item.revision }),
        'Requirement saved. Open setup plans were updated.',
      )
    else save(() => send(`/api/projects/${section.projectId}/requirements`, 'POST', body), 'Requirement added.')
  }

  const example = software?.available ? `${software.available.majors?.at(-1) ?? software.available.oldest}` : '20.x'
  return (
    <Drawer
      {...drawer}
      title={item ? 'Edit requirement' : 'Add software'}
      submitLabel={item ? 'Save changes' : 'Add'}
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      <SelectField label="Type" binding={validation.field('category')} disabled={Boolean(item)}>
        <option value="Software">Software</option>
        <option value="Setting">Environment setting</option>
      </SelectField>
      <SelectField
        label={isSetting ? 'Setting' : 'Software'}
        binding={validation.field('softwareKey')}
        disabled={Boolean(item)}
        hint={
          setting?.description ??
          (options.every((option) => taken.has(option.key)) ? 'Every item of this type is already added.' : undefined)
        }
      >
        <option value="">Select...</option>
        {options.map((option) => (
          <option key={option.key} value={option.key} disabled={taken.has(option.key)}>
            {option.name}
            {taken.has(option.key) ? ' (already added)' : ''}
          </option>
        ))}
      </SelectField>
      {isSetting ? null : (
        <>
          <SelectField label="Version rule" binding={validation.field('versionRule')}>
            {catalog.versionRules.map((rule) => (
              <option key={rule} value={rule}>
                {RULE_LABELS[rule] ?? rule}
              </option>
            ))}
          </SelectField>
          {needsVersion ? (
            <TextField
              label="Version"
              binding={validation.field('requiredVersion')}
              placeholder={`e.g. ${example}`}
              autoComplete="off"
              hint={
                software?.available
                  ? `Available: ${software.available.description}`
                  : 'Use a version such as 20.x or 8.0.'
              }
            />
          ) : null}
        </>
      )}
    </Drawer>
  )
}
