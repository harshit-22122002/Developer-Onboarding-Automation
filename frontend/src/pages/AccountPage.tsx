import { useState } from 'react'
import type { ChangeEvent, SubmitEvent } from 'react'
import { Messages, Page, Panel, send, useAction } from '../ui'

const EMPTY = { currentPassword: '', newPassword: '', confirmPassword: '' }

export default function AccountPage() {
  const [form, setForm] = useState(EMPTY)
  const action = useAction()
  const set = (field: keyof typeof EMPTY) => (event: ChangeEvent<HTMLInputElement>) => setForm({ ...form, [field]: event.target.value })

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    const changed = await action.run(async () => {
      if (form.newPassword !== form.confirmPassword) throw new Error('The new passwords do not match.')
      return send('/api/auth/change-password', 'POST', {
        currentPassword: form.currentPassword,
        newPassword: form.newPassword,
      })
    }, 'Password changed.')
    if (changed) setForm(EMPTY)
  }

  return (
    <Page title="Change password" subtitle="At least 8 characters with an upper-case letter, a lower-case letter, a number and a symbol.">
      <Messages error={action.error} message={action.message} />
      <Panel>
        <form className="form-grid" onSubmit={submit}>
          <label>Current password<input type="password" value={form.currentPassword} onChange={set('currentPassword')} required autoComplete="current-password" /></label>
          <label>New password<input type="password" value={form.newPassword} onChange={set('newPassword')} required minLength={8} autoComplete="new-password" /></label>
          <label>Confirm new password<input type="password" value={form.confirmPassword} onChange={set('confirmPassword')} required minLength={8} autoComplete="new-password" /></label>
          <div className="row"><button type="submit" className="primary" disabled={action.busy}>Change password</button></div>
        </form>
      </Panel>
    </Page>
  )
}
