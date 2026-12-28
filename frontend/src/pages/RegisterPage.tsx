import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { errorMessage } from '../api'
import { useAuth } from '../auth'
import { PasswordRules } from '../ui'
import { AuthLayout } from './LoginPage'

export default function RegisterPage() {
  const navigate = useNavigate()
  const { register } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      await register({ email, password })
      navigate('/developer')
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <AuthLayout>
      <form className="auth-form" onSubmit={handleSubmit}>
        <div>
          <h1>Create your account</h1>
          <p className="muted">Use your company email address to join as a developer.</p>
        </div>
        {error ? <p className="alert error" role="alert">{error}</p> : null}
        <label>Work email
          <input value={email} onChange={(event) => setEmail(event.target.value)} type="email" required placeholder="you@company.com" autoComplete="username" />
        </label>
        <label>Password
          <input value={password} onChange={(event) => setPassword(event.target.value)} type="password" required minLength={8} placeholder="Choose a password" autoComplete="new-password" />
        </label>
        <PasswordRules password={password} />
        <button type="submit" className="primary block" disabled={submitting}>{submitting ? 'Creating account...' : 'Create account'}</button>
        <p className="muted auth-link">Already have an account? <Link to="/">Sign in</Link></p>
      </form>
    </AuthLayout>
  )
}
