import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { endedSession, landingPath } from '../session'
import { useAuth } from '../auth'
import { TextField, useValidation } from '../forms'
import type { RegistrationOptions } from '../types'
import { useAction, useApi } from '../hooks'
import { email, required } from '../validation'
import { ResendVerification } from './AccountLinkPages'
import { AuthLayout } from './AuthLayout'

export default function LoginPage() {
  const navigate = useNavigate()
  const from = (useLocation().state as { from?: string } | null)?.from
  const { login } = useAuth()
  const [form, setForm] = useState({ email: '', password: '' })
  const [ended] = useState(() => endedSession()?.message ?? '')
  const action = useAction()
  const registration = useApi<RegistrationOptions>('/api/auth/registration')
  const validation = useValidation(
    form,
    {
      email: email(form.email),
      password:
        required('Enter your password.')(form.password) ||
        (form.password.length > 100 ? 'Password can be at most 100 characters.' : ''),
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (action.busy || !validation.validate()) return
    const result = await action.run(() => login(form.email.trim(), form.password))
    if (result) navigate(landingPath(result.value, from), { replace: true })
  }

  return (
    <AuthLayout>
      <form className="auth-form" onSubmit={handleSubmit} noValidate>
        <div>
          <h1>Welcome back</h1>
          <p className="muted">Sign in to continue your onboarding.</p>
        </div>
        {ended && !action.error ? (
          <p className="alert warn" role="status">
            {ended}
          </p>
        ) : null}
        {action.error && !validation.showsServerError ? (
          <p className="alert error" role="alert">
            {action.error}
          </p>
        ) : null}
        {action.fields.verification ? <ResendVerification address={form.email.trim()} /> : null}
        <TextField
          label="Work email"
          binding={validation.field('email')}
          type="email"
          placeholder="you@company.com"
          autoComplete="username"
          autoFocus
        />
        <TextField
          label="Password"
          binding={validation.field('password')}
          type="password"
          placeholder="Enter your password"
          autoComplete="current-password"
        />
        {registration.data?.emailLinks ? (
          <p className="small auth-link">
            <Link to="/forgot-password">Forgot password?</Link>
          </p>
        ) : null}
        <button type="submit" className="primary block" disabled={action.busy}>
          {action.busy ? 'Signing in...' : 'Sign in'}
        </button>
        {registration.data?.enabled === false ? null : (
          <p className="muted auth-link">
            New developer? <Link to="/register">Create an account</Link>
          </p>
        )}
      </form>
    </AuthLayout>
  )
}
