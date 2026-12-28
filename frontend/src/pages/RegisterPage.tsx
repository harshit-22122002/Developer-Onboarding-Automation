import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { landingPath } from '../session'
import { useAuth } from '../auth'
import { TextField, useValidation } from '../forms'
import type { RegistrationOptions } from '../types'
import { PasswordRules } from '../ui'
import { useAction, useApi } from '../hooks'
import { check, companyEmail, email, maxLength, password, personName, singleLine } from '../validation'
import { ResendVerification } from './AccountLinkPages'
import { AuthLayout } from './AuthLayout'

export default function RegisterPage() {
  const navigate = useNavigate()
  const { register } = useAuth()
  const [form, setForm] = useState({ fullName: '', email: '', password: '', confirmPassword: '' })
  const [pendingEmail, setPendingEmail] = useState('')
  const action = useAction()
  const options = useApi<RegistrationOptions>('/api/auth/registration')
  const domains = options.data?.allowedDomains ?? []
  const validation = useValidation(
    form,
    {
      fullName: check(form.fullName, singleLine('Full name'), maxLength(150, 'Full name'), personName('Full name')),
      email: check(form.email, email, companyEmail(domains)),
      password: password(form.password),
      confirmPassword: !form.confirmPassword
        ? 'Confirm your password.'
        : form.confirmPassword !== form.password
          ? 'The passwords do not match.'
          : '',
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (action.busy || !validation.validate()) return
    const result = await action.run(() =>
      register({ fullName: form.fullName.trim(), email: form.email.trim(), password: form.password }),
    )
    if (result?.value.verificationRequired) setPendingEmail(result.value.email)
    else if (result) navigate(landingPath(result.value), { replace: true })
  }

  if (pendingEmail) {
    return (
      <AuthLayout>
        <div className="auth-form">
          <h1>Check your email</h1>
          <p className="muted" role="status">
            We sent a verification link to {pendingEmail}. Open it to finish creating your account.
          </p>
          <ResendVerification address={pendingEmail} />
          <Link className="button primary block" to="/">
            Go to sign in
          </Link>
        </div>
      </AuthLayout>
    )
  }

  if (options.data?.enabled === false) {
    return (
      <AuthLayout>
        <div className="auth-form">
          <h1>Registration is closed</h1>
          <p className="muted">Ask your administrator to create your account.</p>
          <Link className="button primary block" to="/">
            Back to sign in
          </Link>
        </div>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout>
      <form className="auth-form" onSubmit={handleSubmit} noValidate>
        <div>
          <h1>Create your account</h1>
          <p className="muted">Use your company email address to join as a developer.</p>
        </div>
        {action.error && !validation.showsServerError ? (
          <p className="alert error" role="alert">
            {action.error}
          </p>
        ) : null}
        <TextField
          label="Full name"
          optional
          counter={150}
          binding={validation.field('fullName')}
          placeholder="Your name"
          autoComplete="name"
        />
        <TextField
          label="Work email"
          binding={validation.field('email')}
          type="email"
          placeholder={`you@${domains[0] ?? 'company.com'}`}
          autoComplete="username"
          hint={domains.length ? `Accepted: ${domains.map((domain) => `@${domain}`).join(', ')}` : undefined}
        />
        <TextField
          label="Password"
          binding={validation.field('password')}
          type="password"
          placeholder="Choose a password"
          autoComplete="new-password"
        />
        <PasswordRules password={form.password} />
        <TextField
          label="Confirm password"
          binding={validation.field('confirmPassword')}
          type="password"
          placeholder="Repeat your password"
          autoComplete="new-password"
        />
        <button type="submit" className="primary block" disabled={action.busy}>
          {action.busy ? 'Creating account...' : 'Create account'}
        </button>
        <p className="muted auth-link">
          Already have an account? <Link to="/">Sign in</Link>
        </p>
      </form>
    </AuthLayout>
  )
}
