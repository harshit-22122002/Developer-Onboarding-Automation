import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { send } from '../api'
import { useAuth } from '../auth'
import { TextField, useValidation } from '../forms'
import type { Action } from '../hooks'
import type { Session } from '../types'
import { PasswordRules } from '../ui'
import { password, required } from '../validation'

const EMPTY = { currentPassword: '', newPassword: '', confirmPassword: '' }

export default function ChangePasswordForm({
  action,
  onChanged,
}: {
  action: Action
  onChanged?: (session: Session) => void
}) {
  const { replaceSession } = useAuth()
  const [form, setForm] = useState(EMPTY)
  const validation = useValidation(
    form,
    {
      currentPassword:
        required('Enter your current password.')(form.currentPassword) ||
        (form.currentPassword.length > 100 ? 'Password can be at most 100 characters.' : ''),
      newPassword:
        password(form.newPassword) ||
        (form.newPassword === form.currentPassword ? 'Choose a password different from the current one.' : ''),
      confirmPassword: !form.confirmPassword
        ? 'Confirm your new password.'
        : form.confirmPassword !== form.newPassword
          ? 'The new passwords do not match.'
          : '',
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (action.busy || !validation.validate()) return
    const changed = await action.run(
      async () => {
        const result = await send<{ message: string; session: Session }>('/api/auth/change-password', 'POST', {
          currentPassword: form.currentPassword,
          newPassword: form.newPassword,
        })
        replaceSession(result.session)
        return result
      },
      (result) => result.message,
    )
    if (changed) {
      setForm(EMPTY)
      validation.reset()
      onChanged?.(changed.value.session)
    }
  }

  return (
    <form className="stack" onSubmit={submit} noValidate>
      {action.error && !validation.showsServerError ? (
        <p className="alert error" role="alert">
          {action.error}
        </p>
      ) : null}
      <p className="muted small">Changing your password signs you out on every other browser.</p>
      <TextField
        label="Current password"
        binding={validation.field('currentPassword')}
        type="password"
        autoComplete="current-password"
      />
      <TextField
        label="New password"
        binding={validation.field('newPassword')}
        type="password"
        autoComplete="new-password"
      />
      <PasswordRules password={form.newPassword} />
      <TextField
        label="Confirm new password"
        binding={validation.field('confirmPassword')}
        type="password"
        autoComplete="new-password"
      />
      <div>
        <button type="submit" className="primary" disabled={action.busy}>
          {action.busy ? 'Updating...' : 'Update password'}
        </button>
      </div>
    </form>
  )
}
