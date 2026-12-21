import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth'

export default function LoginPage() {
  const navigate = useNavigate()
  const { login } = useAuth()
  const [role, setRole] = useState('Admin')
  const [email, setEmail] = useState('admin@company.local')
  const [password, setPassword] = useState('Admin#2026')
  const [error, setError] = useState('')
  const [submitting, setSubmitting] = useState(false)

  function chooseRole(nextRole) {
    setRole(nextRole)
    setEmail(nextRole === 'Admin' ? 'admin@company.local' : 'dev2041@company.local')
    setPassword(nextRole === 'Admin' ? 'Admin#2026' : 'Dev#2026')
    setError('')
  }

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      const session = await login(email, password)
      navigate(session.role === 'Admin' ? '/admin' : '/developer')
    } catch (err) {
      setError(err.message)
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-hero">
        <h1>Developer Onboarding Automation</h1>
        <p>Sign in to manage projects, connect a Local Agent, and complete environment setup.</p>
      </section>
      <form className="login-card" onSubmit={handleSubmit}>
        <h2>Sign in</h2>
        <div className="role-switch">
          <button type="button" className={role === 'Admin' ? 'active' : ''} onClick={() => chooseRole('Admin')}>Admin</button>
          <button type="button" className={role === 'Developer' ? 'active' : ''} onClick={() => chooseRole('Developer')}>Developer</button>
        </div>
        <label>
          Email
          <input value={email} onChange={(event) => setEmail(event.target.value)} type="email" required />
        </label>
        <label>
          Password
          <input value={password} onChange={(event) => setPassword(event.target.value)} type="password" required minLength={8} />
        </label>
        {error ? <p className="error">{error}</p> : null}
        <button type="submit" className="primary" disabled={submitting}>{submitting ? 'Signing in...' : 'Sign in'}</button>
        <p className="auth-link">
          New developer? <Link to="/register">Create an account</Link>
        </p>
      </form>
    </main>
  )
}
