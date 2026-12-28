import { useState } from 'react'
import type { ReactNode, SubmitEvent } from 'react'
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { errorMessage, send } from '../api'
import { useAuth, useSession } from '../auth'
import { TextField, useValidation } from '../forms'
import { useAction } from '../hooks'
import { homePath } from '../session'
import { PasswordRules } from '../ui'
import { email, password } from '../validation'
import ChangePasswordForm from './ChangePasswordForm'
import { AuthLayout } from './AuthLayout'

type Reply = { message: string }

function useLinkToken(): string {
  const { hash } = useLocation()
  return new URLSearchParams(hash.slice(1)).get('token') ?? ''
}

function ErrorAlert({ message }: { message: string }) {
  return message ? (
    <p className="alert error" role="alert">
      {message}
    </p>
  ) : null
}

function Outcome({ title, message, children }: { title: string; message: string; children?: ReactNode }) {
  return (
    <AuthLayout>
      <div className="auth-form">
        <h1>{title}</h1>
        <p className="muted" role="status">
          {message}
        </p>
        {children}
        <Link className="button primary block" to="/">
          Go to sign in
        </Link>
      </div>
    </AuthLayout>
  )
}

export function ResendVerification({ address }: { address: string }) {
  const action = useAction()
  return (
    <div className="stack">
      <button
        type="button"
        disabled={action.busy}
        onClick={() =>
          action.run(
            () => send<Reply>('/api/auth/resend-verification', 'POST', { email: address }),
            (reply) => reply.message,
          )
        }
      >
        {action.busy ? 'Sending...' : 'Send a new verification link'}
      </button>
      {action.message ? (
        <p className="muted small" role="status">
          {action.message}
        </p>
      ) : null}
      <ErrorAlert message={action.error} />
    </div>
  )
}

export function ForgotPasswordPage() {
  const [form, setForm] = useState({ email: '' })
  const action = useAction()
  const validation = useValidation(
    form,
    { email: email(form.email) },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (action.busy || !validation.validate()) return
    await action.run(
      () => send<Reply>('/api/auth/forgot-password', 'POST', { email: form.email.trim() }),
      (reply) => reply.message,
    )
  }

  if (action.message) return <Outcome title="Check your email" message={action.message} />

  return (
    <AuthLayout>
      <form className="auth-form" onSubmit={submit} noValidate>
        <div>
          <h1>Forgot your password?</h1>
          <p className="muted">Enter your work email and we will send you a link to choose a new password.</p>
        </div>
        <ErrorAlert message={validation.showsServerError ? '' : action.error} />
        <TextField
          label="Work email"
          binding={validation.field('email')}
          type="email"
          placeholder="you@company.com"
          autoComplete="username"
          autoFocus
        />
        <button type="submit" className="primary block" disabled={action.busy}>
          {action.busy ? 'Sending...' : 'Send reset link'}
        </button>
        <p className="muted auth-link">
          <Link to="/">Back to sign in</Link>
        </p>
      </form>
    </AuthLayout>
  )
}

function SetPasswordPage({
  title,
  intro,
  endpoint,
  submitLabel,
}: {
  title: string
  intro: string
  endpoint: string
  submitLabel: string
}) {
  const token = useLinkToken()
  const [form, setForm] = useState({ newPassword: '', confirmPassword: '' })
  const action = useAction()
  const validation = useValidation(
    form,
    {
      newPassword: password(form.newPassword),
      confirmPassword: !form.confirmPassword
        ? 'Confirm your new password.'
        : form.confirmPassword !== form.newPassword
          ? 'The passwords do not match.'
          : '',
    },
    (field, value) => setForm((previous) => ({ ...previous, [field]: value })),
    action.fields,
  )

  async function submit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    if (action.busy || !validation.validate()) return
    await action.run(
      () => send<Reply>(endpoint, 'POST', { token, newPassword: form.newPassword }),
      (reply) => reply.message,
    )
  }

  if (!token) return <Outcome title="Link incomplete" message="Open the full link from your email again." />
  if (action.message) return <Outcome title="All set" message={action.message} />

  return (
    <AuthLayout>
      <form className="auth-form" onSubmit={submit} noValidate>
        <div>
          <h1>{title}</h1>
          <p className="muted">{intro}</p>
        </div>
        <ErrorAlert message={validation.showsServerError ? '' : action.error} />
        <TextField
          label="New password"
          binding={validation.field('newPassword')}
          type="password"
          autoComplete="new-password"
          autoFocus
        />
        <PasswordRules password={form.newPassword} />
        <TextField
          label="Confirm new password"
          binding={validation.field('confirmPassword')}
          type="password"
          autoComplete="new-password"
        />
        <button type="submit" className="primary block" disabled={action.busy}>
          {action.busy ? 'Saving...' : submitLabel}
        </button>
        {action.status === 400 && !validation.showsServerError ? (
          <p className="muted auth-link">
            <Link to="/forgot-password">Request a new link</Link>
          </p>
        ) : null}
      </form>
    </AuthLayout>
  )
}

export function ResetPasswordPage() {
  return (
    <SetPasswordPage
      title="Choose a new password"
      intro="Saving signs you out everywhere."
      endpoint="/api/auth/reset-password"
      submitLabel="Reset password"
    />
  )
}

export function AcceptInvitationPage() {
  return (
    <SetPasswordPage
      title="Welcome aboard"
      intro="Choose a password to activate your Developer Onboarding account."
      endpoint="/api/auth/accept-invitation"
      submitLabel="Activate account"
    />
  )
}

/** Verification waits for a click, so email scanners that open links cannot use it up. */
export function VerifyEmailPage() {
  const token = useLinkToken()
  const action = useAction()
  if (!token) return <Outcome title="Link incomplete" message="Open the full link from your email again." />
  if (action.message) return <Outcome title="Email verified" message={action.message} />

  return (
    <AuthLayout>
      <div className="auth-form">
        <div>
          <h1>Verify your email</h1>
          <p className="muted">Confirm your email address to finish creating your account.</p>
        </div>
        <ErrorAlert message={action.error} />
        <button
          type="button"
          className="primary block"
          disabled={action.busy}
          onClick={() =>
            action.run(
              () => send<Reply>('/api/auth/verify-email', 'POST', { token }),
              (reply) => reply.message,
            )
          }
        >
          {action.busy ? 'Verifying...' : 'Verify email'}
        </button>
        <p className="muted auth-link">
          <Link to="/">Back to sign in</Link>
        </p>
      </div>
    </AuthLayout>
  )
}

export function RequiredPasswordChangePage() {
  const session = useSession()
  const { logout } = useAuth()
  const navigate = useNavigate()
  const action = useAction()
  const [signOutError, setSignOutError] = useState('')
  if (!session.mustChangePassword) return <Navigate to={homePath(session.role)} replace />

  async function signOut() {
    setSignOutError('')
    try {
      await logout()
    } catch (error) {
      setSignOutError(errorMessage(error))
    }
  }

  return (
    <AuthLayout>
      <div className="auth-form">
        <div>
          <h1>Replace your temporary password</h1>
          <p className="muted">Choose your own password for {session.email} before you continue.</p>
        </div>
        <ChangePasswordForm action={action} onChanged={(next) => navigate(homePath(next.role), { replace: true })} />
        <ErrorAlert message={signOutError} />
        <button type="button" className="ghost" onClick={() => signOut()}>
          Sign out
        </button>
      </div>
    </AuthLayout>
  )
}
