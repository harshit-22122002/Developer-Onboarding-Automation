import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth'

export default function RegisterPage() {
  const navigate = useNavigate()
  const { register } = useAuth()
  const [email, setEmail] = useState('')
  const [employeeCode, setEmployeeCode] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState('')
  const [submitting, setSubmitting] = useState(false)

  async function handleSubmit(event) {
    event.preventDefault()
    setSubmitting(true)
    setError('')
    try {
      await register({ email, password, employeeCode })
      navigate('/developer')
    } catch (err) {
      setError(err.message)
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-hero">
        <h1>Developer registration</h1>
        <p>Create a developer account. Admin accounts are issued by the platform owner and cannot be self-registered.</p>
      </section>
      <form className="login-card" onSubmit={handleSubmit}>
        <h2>Create developer account</h2>
        <label>
          Email
          <input value={email} onChange={(event) => setEmail(event.target.value)} type="email" required />
        </label>
        <label>
          Employee code
          <input value={employeeCode} onChange={(event) => setEmployeeCode(event.target.value)} placeholder="Optional" />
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
