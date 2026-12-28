import { useState } from 'react'
import type { ChangeEvent } from 'react'
import { send } from '../../api'
import { plural } from '../../format'
import { TextArea, TextField, useValidation } from '../../forms'
import { Icon } from '../../icons'
import type { EnvironmentVariable } from '../../types'
import { Drawer, Empty, IconButton, Panel, Table, AddButton } from '../../ui'
import { check, parseEnvFile, variableName, variableValue } from '../../validation'
import { useEditor, useEditorForm } from './section'
import type { EditorProps, SectionProps } from './section'

const MAX_VARIABLES = 100
const MAX_IMPORT_BYTES = 256 * 1024

export function EnvironmentVariables({
  items,
  hasRepositories,
  ...section
}: SectionProps & { items: EnvironmentVariable[]; hasRepositories: boolean }) {
  const editor = useEditor<EnvironmentVariable>(section.action)
  const [shown, setShown] = useState<Record<number, EnvironmentVariable>>({})
  const [importing, setImporting] = useState(false)

  async function reveal(item: EnvironmentVariable) {
    const result = await section.action.run(() =>
      send<EnvironmentVariable>(`/api/environment-variables/${item.environmentVariableId}/reveal`, 'POST'),
    )
    return result?.value
  }

  async function edit(item: EnvironmentVariable) {
    const revealed = await reveal(item)
    if (revealed) editor.open(revealed)
  }

  async function toggle(item: EnvironmentVariable) {
    const id = item.environmentVariableId
    if (shown[id]?.revision === item.revision) {
      setShown(({ [id]: _hidden, ...rest }) => rest)
      return
    }
    const revealed = await reveal(item)
    if (revealed) setShown((previous) => ({ ...previous, [id]: revealed }))
  }

  function remove(item: EnvironmentVariable) {
    if (!window.confirm(`Remove ${item.name}? The next setup plan removes it from developers’ .env files.`)) return
    section.mutate(
      () => send(`/api/environment-variables/${item.environmentVariableId}`, 'DELETE'),
      'Environment variable removed.',
    )
  }

  const full = items.length >= MAX_VARIABLES

  return (
    <>
      <Panel
        flush
        title="Environment variables"
        subtitle={
          <>
            Written to a <span className="mono">.env</span> file{' '}
            {hasRepositories ? 'in each cloned repository' : 'in the project folder'} after the developer approves.
          </>
        }
        actions={
          <>
            <button
              type="button"
              onClick={() => {
                section.action.clear()
                setImporting(true)
              }}
            >
              <Icon name="upload" small />
              Import .env
            </button>
            <AddButton onClick={() => editor.open('new')} disabled={full}>
              Add variable
            </AddButton>
          </>
        }
      >
        {full ? <p className="alert warn">This project has reached the limit of {MAX_VARIABLES} variables.</p> : null}
        {items.length === 0 ? (
          <Empty icon="key">No environment variables added.</Empty>
        ) : (
          <Table
            columns={['Name', 'Value', '']}
            rows={items.map((item) => {
              const revealed = shown[item.environmentVariableId]
              const visible = revealed?.revision === item.revision
              return (
                <tr key={item.environmentVariableId}>
                  <td className="mono">
                    <b>{item.name}</b>
                  </td>
                  <td>
                    {item.unreadable ? (
                      <span className="muted">Enter this value again</span>
                    ) : (
                      <div className="row">
                        <span className="mono break">{visible ? revealed.value : '••••••••••'}</span>
                        <IconButton
                          icon={visible ? 'eyeOff' : 'eye'}
                          label={`${visible ? 'Hide' : 'Show'} ${item.name}`}
                          onClick={() => toggle(item)}
                          disabled={!visible && section.action.busy}
                        />
                      </div>
                    )}
                  </td>
                  <td className="actions">
                    <IconButton
                      icon="edit"
                      label={`Edit ${item.name}`}
                      onClick={() => edit(item)}
                      disabled={section.action.busy}
                    />
                    <IconButton
                      icon="trash"
                      danger
                      label={`Remove ${item.name}`}
                      onClick={() => remove(item)}
                      disabled={section.action.busy}
                    />
                  </td>
                </tr>
              )
            })}
          />
        )}
      </Panel>
      <p className="muted small row">
        <Icon name="lock" small />
        Values are encrypted. Developers see only the names, values are never sent to the AI, and viewing one is
        recorded in the audit log.
      </p>
      {editor.editing ? (
        <VariableDrawer
          section={section}
          item={editor.editing === 'new' ? null : editor.editing}
          items={items}
          onClose={editor.close}
        />
      ) : null}
      {importing ? <ImportDrawer section={section} items={items} onClose={() => setImporting(false)} /> : null}
    </>
  )
}

function VariableDrawer({ section, item, items, onClose }: EditorProps<EnvironmentVariable>) {
  const { form, change, action, save, drawer } = useEditorForm(
    section,
    { name: item?.name ?? '', value: item?.value ?? '' },
    onClose,
  )
  const others = items.filter((other) => other.environmentVariableId !== item?.environmentVariableId)
  const validation = useValidation(
    form,
    {
      name: check(form.name, variableName, (value) =>
        others.some((other) => other.name.toLowerCase() === value.trim().toLowerCase())
          ? `${value.trim()} is already defined for this project.`
          : '',
      ),
      value: variableValue(form.value),
    },
    change,
    action.fields,
  )

  function submit() {
    if (!validation.validate()) return
    const body = { name: form.name.trim(), value: form.value }
    if (item)
      save(
        () =>
          send(`/api/environment-variables/${item.environmentVariableId}`, 'PUT', { ...body, revision: item.revision }),
        'Environment variable saved.',
      )
    else
      save(
        () => send(`/api/projects/${section.projectId}/environment-variables`, 'POST', body),
        'Environment variable added.',
      )
  }

  return (
    <Drawer
      {...drawer}
      title={item ? 'Edit environment variable' : 'Add environment variable'}
      submitLabel="Save variable"
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      <TextField
        label="Name"
        className="mono"
        binding={validation.field('name')}
        counter={100}
        placeholder="API_URL"
        autoComplete="off"
        spellCheck={false}
        hint="Letters, digits and underscores."
      />
      <TextField
        label="Value"
        className="mono"
        binding={validation.field('value')}
        type="password"
        counter={2000}
        spellCheck={false}
        autoComplete="off"
      />
    </Drawer>
  )
}

function ImportDrawer({
  section,
  items,
  onClose,
}: {
  section: SectionProps
  items: EnvironmentVariable[]
  onClose: () => void
}) {
  const { form, change, action, save, drawer } = useEditorForm(section, { variables: '' }, onClose)
  const [fileError, setFileError] = useState('')
  const parsed = parseEnvFile(form.variables)
  const existing = new Set(items.map((item) => item.name.toLowerCase()))
  const updates = parsed.entries.filter((entry) => existing.has(entry.name.toLowerCase())).length
  const added = parsed.entries.length - updates
  const tooMany =
    items.length + added > MAX_VARIABLES ? `A project can have at most ${MAX_VARIABLES} environment variables.` : ''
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
    save(
      () =>
        send(`/api/projects/${section.projectId}/environment-variables/import`, 'POST', { variables: parsed.entries }),
      `${plural(parsed.entries.length, 'environment variable')} imported.`,
    )
  }

  return (
    <Drawer
      {...drawer}
      title="Import .env"
      submitLabel="Import variables"
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      <label>
        Choose a .env file
        <input type="file" onChange={load} />
      </label>
      {fileError ? (
        <p className="field-error" role="alert">
          {fileError}
        </p>
      ) : null}
      <TextArea
        label="Or paste .env contents"
        className="mono"
        rows={10}
        binding={validation.field('variables')}
        spellCheck={false}
        placeholder={'API_URL=https://api.example.com\nPORT=3000'}
        hint="Each line becomes one variable. Existing names get the new value."
      />
      {parsed.entries.length && !tooMany ? (
        <p className="alert info" role="status">
          {plural(added, 'new variable')}
          {updates ? ` and ${plural(updates, 'update')} to existing ones` : ''}.
        </p>
      ) : null}
    </Drawer>
  )
}
