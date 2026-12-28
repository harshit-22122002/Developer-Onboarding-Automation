import { useState } from 'react'
import { send } from '../../api'
import { formatDate } from '../../format'
import { SelectField, useValidation } from '../../forms'
import type { AssignedDeveloper, Developer } from '../../types'
import { Badge, Drawer, Empty, Panel, Person, Table, AddButton } from '../../ui'
import { required } from '../../validation'
import { useEditorForm } from './section'
import type { SectionProps } from './section'

export function AssignedDevelopers({
  items,
  developers,
  ...section
}: SectionProps & { items: AssignedDeveloper[]; developers: Developer[] }) {
  const [open, setOpen] = useState(false)
  const available = developers.filter(
    (developer) => developer.isActive && !items.some((item) => item.developerId === developer.developerId),
  )

  function unassign(item: AssignedDeveloper) {
    if (!window.confirm(`Unassign ${item.fullName || item.email}? Their open tasks for this project are skipped.`))
      return
    section.mutate(
      () => send(`/api/projects/${section.projectId}/developers/${item.developerId}`, 'DELETE'),
      'Developer unassigned.',
    )
  }

  return (
    <>
      <Panel
        flush
        title="Assigned developers"
        actions={
          <AddButton
            onClick={() => {
              section.action.clear()
              setOpen(true)
            }}
          >
            Assign developer
          </AddButton>
        }
      >
        {items.length === 0 ? (
          <Empty icon="users">No developers assigned.</Empty>
        ) : (
          <Table
            columns={['Developer', 'Onboarding', 'Assigned', '']}
            rows={items.map((item) => (
              <tr key={item.developerId}>
                <td>
                  <Person name={item.fullName || item.email} detail={item.fullName ? item.email : undefined} />
                </td>
                <td>
                  <Badge value={item.onboardingStatus} />
                </td>
                <td className="muted">{formatDate(item.assignedOn)}</td>
                <td className="actions">
                  <button
                    type="button"
                    className="sm danger"
                    disabled={section.action.busy}
                    onClick={() => unassign(item)}
                  >
                    Unassign
                  </button>
                </td>
              </tr>
            ))}
          />
        )}
      </Panel>
      {open ? <AssignDrawer section={section} available={available} onClose={() => setOpen(false)} /> : null}
    </>
  )
}

function AssignDrawer({
  section,
  available,
  onClose,
}: {
  section: SectionProps
  available: Developer[]
  onClose: () => void
}) {
  const { form, change, action, save, drawer } = useEditorForm(section, { developerId: '' }, onClose)
  const validation = useValidation(
    form,
    { developerId: required('Choose a developer.')(form.developerId) },
    change,
    action.fields,
  )

  function submit() {
    if (!validation.validate()) return
    save(() => send(`/api/projects/${section.projectId}/developers/${form.developerId}`, 'POST'), 'Developer assigned.')
  }

  return (
    <Drawer
      {...drawer}
      title="Assign developer"
      submitLabel="Assign"
      onSubmit={submit}
      hideError={validation.showsServerError}
    >
      <SelectField
        label="Developer"
        binding={validation.field('developerId')}
        hint={available.length === 0 ? 'Every active developer is already assigned.' : undefined}
      >
        <option value="">Select...</option>
        {available.map((developer) => (
          <option key={developer.developerId} value={developer.developerId}>
            {developer.fullName || developer.email} · {developer.employeeCode}
          </option>
        ))}
      </SelectField>
    </Drawer>
  )
}
