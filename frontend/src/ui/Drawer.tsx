import { useEffect, useId, useRef } from 'react'
import type { ReactNode, SubmitEvent } from 'react'
import type { Action } from '../hooks'
import { IconButton } from './Display'

interface DrawerProps {
  title: string
  submitLabel: string
  action: Action
  onClose: () => void
  onSubmit: () => void
  /** Hides the banner when the error is shown beside its field. */
  hideError?: boolean
  onReload?: () => void
  wide?: boolean
  /** Shows content only, with a single Close button. */
  readOnly?: boolean
  children: ReactNode
}

/** A side panel holding one form. */
export function Drawer({
  title,
  submitLabel,
  action,
  onClose,
  onSubmit,
  hideError,
  onReload,
  wide,
  readOnly,
  children,
}: DrawerProps) {
  const titleId = useId()
  const form = useRef<HTMLFormElement>(null)
  const close = useRef(onClose)
  useEffect(() => {
    close.current = onClose
  })

  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null
    const target =
      form.current?.querySelector<HTMLElement>(
        '.drawer-body input:not(:disabled), .drawer-body select:not(:disabled), .drawer-body textarea',
      ) ?? form.current?.querySelector<HTMLElement>('header button')
    target?.focus()
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') close.current()
      if (event.key === 'Tab' && form.current) {
        const focusable = [
          ...form.current.querySelectorAll<HTMLElement>(
            'button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), a[href]',
          ),
        ]
        const first = focusable[0]
        const last = focusable[focusable.length - 1]
        if (event.shiftKey && document.activeElement === first) {
          event.preventDefault()
          last?.focus()
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault()
          first?.focus()
        }
      }
    }
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('keydown', onKey)
      previous?.focus()
    }
  }, [])

  function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!action.busy) onSubmit()
  }

  return (
    <div
      className="overlay"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !action.busy) onClose()
      }}
    >
      <form
        ref={form}
        className={wide ? 'drawer wide' : 'drawer'}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        onSubmit={submit}
        noValidate
      >
        <header>
          <h2 id={titleId}>{title}</h2>
          <IconButton icon="close" label="Close" onClick={onClose} />
        </header>
        <div className="drawer-body">
          {action.error && !hideError ? (
            <div className="alert error between" role="alert">
              <span>{action.error}</span>
              {onReload && action.status === 409 ? (
                <button type="button" className="sm" onClick={onReload}>
                  Reload
                </button>
              ) : null}
            </div>
          ) : null}
          {children}
        </div>
        <footer>
          <button type="button" onClick={onClose}>
            {readOnly ? 'Close' : 'Cancel'}
          </button>
          {readOnly ? null : (
            <button type="submit" className="primary" disabled={action.busy}>
              {action.busy ? 'Saving...' : submitLabel}
            </button>
          )}
        </footer>
      </form>
    </div>
  )
}
