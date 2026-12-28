import { useState } from 'react'
import { useAction } from '../../hooks'
import type { Action } from '../../hooks'

export interface SectionProps {
  projectId: string
  action: Action
  /** Runs a change, reloads the project when it succeeds, and resolves to true on success. */
  mutate: (work: () => Promise<unknown>, message: string) => Promise<boolean>
  /** Shows a success message and reloads the project. */
  saved: (message: string) => void
  reload: () => void
}

/** Which item a section's drawer is editing: an existing item, 'new', or nothing. */
export function useEditor<T>(action: Action) {
  const [editing, setEditing] = useState<T | 'new' | null>(null)
  return {
    editing,
    open: (target: T | 'new') => {
      action.clear()
      setEditing(target)
    },
    close: () => setEditing(null),
  }
}

export interface EditorProps<T> {
  section: SectionProps
  item: T | null
  items: T[]
  onClose: () => void
}

/** State and saving shared by every add/edit drawer on this page. */
export function useEditorForm<K extends string>(
  section: SectionProps,
  initial: Record<K, string>,
  onClose: () => void,
) {
  const action = useAction()
  const [form, setForm] = useState(initial)
  const change = (field: K, value: string) => setForm((previous) => ({ ...previous, [field]: value }))

  async function save(work: () => Promise<unknown>, message: string) {
    if (await action.run(work)) {
      onClose()
      section.saved(message)
    }
  }

  const drawer = {
    action,
    onClose,
    onReload: () => {
      onClose()
      section.reload()
    },
  }
  return { form, setForm, change, action, save, drawer }
}
