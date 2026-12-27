import { useState } from 'react'
import type { SubmitEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { errorMessage } from '../api'
import { useAuth } from '../auth'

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
    <main className="login-page">
      <section className="login-hero">
        <h1>Developer registration</h1>
        <p>Create a developer account with your company email address. Admin accounts cannot be self-registered.</p>
        <p>Passwords need at least 8 characters with an upper-case letter, a lower-case letter, a number and a symbol.</p>
      </section>
      <form className="login-card" onSubmit={handleSubmit}>
        <h2>Create developer account</h2>
        <label>
          Email
          <input value={email} onChange={(event) => setEmail(event.target.value)} type="email" required />
        </label>
        <label>
          Password
          <input value={password} onChange={(event) => setPassword(event.target.value)} type="password" required minLength={8} />
        </label>
        {error ? <p className="error">{error}</p> : null}
        <button type="submit" className="primary" disabled={submitting}>{submitting ? 'Creating account...' : 'Register'}</button>
        <p className="auth-link">
          Already have an account? <Link to="/">Sign in</Link>
        </p>
      </form>
    </main>
  )
}
