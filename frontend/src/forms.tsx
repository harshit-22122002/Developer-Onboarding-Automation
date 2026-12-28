import { useEffect, useId, useRef, useState } from 'react'
import type { ChangeEvent, InputHTMLAttributes, ReactNode, SelectHTMLAttributes, TextareaHTMLAttributes } from 'react'
import { Icon } from './icons'

type Errors<K extends string> = Partial<Record<K, string>>

interface ControlProps {
  id: string
  name: string
  value: string
  onChange: (event: ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => void
  onBlur: () => void
  'aria-invalid': boolean
  'aria-describedby': string | undefined
}

export interface FieldBinding {
  control: ControlProps
  error: string
  valid: boolean
}

const NO_ERRORS: Record<string, string> = {}

/**
 * Live validation. An error appears once a field has been edited or left, and updates on every keystroke.
 * Errors returned by the server stay on their field until that field changes.
 */
export function useValidation<K extends string>(
  values: Record<K, string>,
  errors: Errors<K>,
  onChange: (field: K, value: string) => void,
  server: Record<string, string> = NO_ERRORS,
) {
  const prefix = useId()
  const [touched, setTouched] = useState<Partial<Record<K, boolean>>>({})
  const [submitted, setSubmitted] = useState(false)
  const [dismissed, setDismissed] = useState<{ source: Record<string, string>; fields: string[] }>({
    source: server,
    fields: [],
  })
  const hidden = dismissed.source === server ? dismissed.fields : []

  const fields = Object.keys(values) as K[]
  const serverError = (field: K) => (hidden.includes(field) ? '' : (server[field] ?? ''))
  const errorOf = (field: K) => errors[field] || serverError(field)
  const firstServerError = fields.find((name) => server[name])

  useEffect(() => {
    if (firstServerError) document.getElementById(`${prefix}-${firstServerError}`)?.focus()
  }, [server, firstServerError, prefix])

  function field(name: K): FieldBinding {
    const error = errorOf(name)
    const shown = submitted || touched[name] || Boolean(serverError(name)) ? error : ''
    const id = `${prefix}-${name}`
    return {
      error: shown,
      valid: !error && Boolean(values[name].trim()) && Boolean(touched[name]),
      control: {
        id,
        name,
        value: values[name],
        onChange: (event) => {
          onChange(name, event.target.value)
          setTouched((previous) => ({ ...previous, [name]: true }))
          if (server[name]) setDismissed({ source: server, fields: [...hidden, name] })
        },
        // Leaving an untouched empty field is not reported; submitting the form reports it.
        onBlur: () => {
          if (values[name]) setTouched((previous) => ({ ...previous, [name]: true }))
        },
        'aria-invalid': Boolean(shown),
        'aria-describedby': `${id}-help`,
      },
    }
  }

  /** Shows every error and focuses the first invalid field. Returns true when the form can be sent. */
  function validate(): boolean {
    setSubmitted(true)
    const first = fields.find((name) => errors[name])
    if (!first) return true
    document.getElementById(`${prefix}-${first}`)?.focus()
    return false
  }

  function reset() {
    setTouched({})
    setSubmitted(false)
  }

  /** True when the server error is already shown beside a field. */
  const showsServerError = fields.some((name) => server[name])

  return { field, validate, reset, showsServerError }
}

interface FieldProps {
  label: string
  binding: FieldBinding
  hint?: ReactNode
  optional?: boolean
  counter?: number
}

function FieldShell({ label, binding, hint, optional, counter, children }: FieldProps & { children: ReactNode }) {
  const { control, error } = binding
  return (
    <div className={error ? 'field invalid' : 'field'}>
      <label htmlFor={control.id}>
        {label}
        {optional ? <span className="optional"> (optional)</span> : null}
      </label>
      {children}
      <div className="field-help" id={`${control.id}-help`} aria-live="polite">
        {error ? (
          <span className="field-error">
            <Icon name="alert" small />
            {error}
          </span>
        ) : hint ? (
          <span className="hint">{hint}</span>
        ) : null}
        {counter && control.value.length > counter * 0.8 ? (
          <span className="counter">
            {control.value.length}/{counter}
          </span>
        ) : null}
      </div>
    </div>
  )
}

type InputProps = Omit<InputHTMLAttributes<HTMLInputElement>, keyof ControlProps>

export function TextField({
  label,
  binding,
  hint,
  optional,
  counter,
  type = 'text',
  ...rest
}: FieldProps & InputProps) {
  const [visible, setVisible] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  const isPassword = type === 'password'
  return (
    <FieldShell label={label} binding={binding} hint={hint} optional={optional} counter={counter}>
      <div className="control">
        <input
          ref={input}
          {...rest}
          {...binding.control}
          type={isPassword && visible ? 'text' : type}
          aria-required={!optional}
        />
        {isPassword ? (
          <button
            type="button"
            className="reveal"
            aria-label={visible ? `Hide ${label.toLowerCase()}` : `Show ${label.toLowerCase()}`}
            onClick={() => {
              setVisible(!visible)
              input.current?.focus()
            }}
          >
            <Icon name={visible ? 'eyeOff' : 'eye'} small />
          </button>
        ) : binding.valid && type !== 'date' ? (
          <span className="valid-mark" aria-hidden="true">
            <Icon name="check" small />
          </span>
        ) : null}
      </div>
    </FieldShell>
  )
}

type AreaProps = Omit<TextareaHTMLAttributes<HTMLTextAreaElement>, keyof ControlProps>

export function TextArea({ label, binding, hint, optional, counter, ...rest }: FieldProps & AreaProps) {
  return (
    <FieldShell label={label} binding={binding} hint={hint} optional={optional} counter={counter}>
      <textarea {...rest} {...binding.control} aria-required={!optional} />
    </FieldShell>
  )
}

type SelectProps = Omit<SelectHTMLAttributes<HTMLSelectElement>, keyof ControlProps>

export function SelectField({ label, binding, hint, optional, children, ...rest }: FieldProps & SelectProps) {
  return (
    <FieldShell label={label} binding={binding} hint={hint} optional={optional}>
      <select {...rest} {...binding.control} aria-required={!optional}>
        {children}
      </select>
    </FieldShell>
  )
}
