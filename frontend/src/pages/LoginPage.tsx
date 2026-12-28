import { useState } from 'react'
import type { ReactNode, SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { errorMessage } from '../api'
import { useAuth } from '../auth'
import { Icon } from '../icons'
import { Brand } from '../Layout'

export function AuthLayout({ children }: { children: ReactNode }) {
  return (
    <main className="auth">
      <section className="auth-hero">
        <Brand />
        <div>
          <h2>From new laptop to first commit, faster.</h2>
          <p className="lead">Scan your computer, review an AI-explained setup plan and install exactly what your project needs.</p>
          <ul className="glass">
            {['Required software installed', 'Project repository cloned', 'Environment variables in place'].map((item) => (
              <li key={item}><span className="ok"><Icon name="check" small /></span>{item}</li>
            ))}
          </ul>
        </div>
        <span className="small foot">Developer Onboarding Automation</span>
      </section>
      <section className="auth-side">{children}</section>
    </main>
  )
}

export default function LoginPage() {
  const navigate = useNavigate()
  const { login } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      const session = await login(email, password)
      navigate(session.role === 'Admin' ? '/admin' : '/developer')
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
          <h1>Welcome back</h1>
          <p className="muted">Sign in to continue your onboarding.</p>
        </div>
        {error ? <p className="alert error" role="alert">{error}</p> : null}
        <label>Work email
          <input value={email} onChange={(event) => setEmail(event.target.value)} type="email" required placeholder="you@company.com" autoComplete="username" />
        </label>
        <label>Password
          <input value={password} onChange={(event) => setPassword(event.target.value)} type="password" required minLength={8} placeholder="Enter your password" autoComplete="current-password" />
        </label>
        <button type="submit" className="primary block" disabled={submitting}>{submitting ? 'Signing in...' : 'Sign in'}</button>
        <p className="muted auth-link">New developer? <Link to="/register">Create an account</Link></p>
      </form>
    </AuthLayout>
  )
}
