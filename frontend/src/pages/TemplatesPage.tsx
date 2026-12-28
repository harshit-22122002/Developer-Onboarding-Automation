import { useState } from 'react'
import { send } from '../api'
import { useAction, useApi } from '../hooks'
import { Icon } from '../icons'
import { TemplateDrawer } from '../TemplateDrawer'
import { describeRequirement } from '../templates'
import type { Catalog, SetupTemplate } from '../types'
import { Empty, IconButton, Messages, Page, Panel, Tile } from '../ui'

export default function TemplatesPage() {
  const templates = useApi<SetupTemplate[]>('/api/templates')
  const catalog = useApi<Catalog>('/api/catalog')
  const action = useAction()
  const [editing, setEditing] = useState<SetupTemplate | 'new' | null>(null)

  function open(target: SetupTemplate | 'new') {
    action.clear()
    setEditing(target)
  }

  async function remove(template: SetupTemplate) {
    if (!window.confirm(`Delete the ${template.name} template? Projects that used it keep their requirements.`)) return
    if (await action.run(() => send(`/api/templates/${template.setupTemplateId}`, 'DELETE'), 'Template deleted.'))
      templates.reload()
  }

  return (
    <Page
      title="Setup templates"
      subtitle="Save a set of requirements once and apply it to any project."
      actions={
        <button type="button" className="primary" onClick={() => open('new')} disabled={!catalog.data}>
          <Icon name="plus" small />
          New template
        </button>
      }
    >
      <Messages error={action.error} message={action.message} />
      <Messages
        error={templates.error || catalog.error}
        onRetry={() => {
          templates.reload()
          catalog.reload()
        }}
      />
      {templates.data === null && !templates.error ? <p className="muted">Loading...</p> : null}
      {templates.data?.length === 0 ? (
        <Panel>
          <Empty icon="copy">
            No templates yet. Create one here, or choose Save as template on a project’s Software tab.
          </Empty>
        </Panel>
      ) : null}
      <div className="grid three">
        {templates.data?.map((template) => (
          <Panel key={template.setupTemplateId}>
            <div className="stack">
              <div className="between">
                <Tile icon="copy" tone="info" />
                <span className="nowrap">
                  <IconButton
                    icon="edit"
                    label={`Edit ${template.name}`}
                    onClick={() => open(template)}
                    disabled={!catalog.data}
                  />
                  <IconButton
                    icon="trash"
                    danger
                    label={`Delete ${template.name}`}
                    onClick={() => remove(template)}
                    disabled={action.busy}
                  />
                </span>
              </div>
              <div>
                <h2>{template.name}</h2>
                <p className="muted">{template.description || 'No description.'}</p>
              </div>
              <div className="row">
                {template.requirements.map((item) => (
                  <span key={item.softwareKey} className="chip">
                    {describeRequirement(item)}
                  </span>
                ))}
              </div>
            </div>
          </Panel>
        ))}
      </div>
      {editing && catalog.data ? (
        <TemplateDrawer
          catalog={catalog.data}
          templates={templates.data ?? []}
          template={editing === 'new' ? undefined : editing}
          onClose={() => setEditing(null)}
          onReload={() => {
            setEditing(null)
            templates.reload()
          }}
          onSaved={(message) => {
            setEditing(null)
            action.notify(message)
            templates.reload()
          }}
        />
      ) : null}
    </Page>
  )
}
