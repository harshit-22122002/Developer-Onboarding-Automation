import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../api'
import { useAuth } from '../auth'

export default function AdminDashboard() {
  const navigate = useNavigate()
  const { session, logout } = useAuth()
  const [summary, setSummary] = useState(null)
  const [developers, setDevelopers] = useState([])
  const [projects, setProjects] = useState([])
  const [error, setError] = useState('')

  useEffect(() => {
    Promise.all([
      api('/api/dashboard/admin'),
      api('/api/developers'),
      api('/api/projects'),
    ])
      .then(([nextSummary, nextDevelopers, nextProjects]) => {
        setSummary(nextSummary)
        setDevelopers(nextDevelopers)
        setProjects(nextProjects)
      })
      .catch((err) => setError(err.message))
  }, [])

  async function signOut() {
    await logout()
    navigate('/')
  }

  return (
    <main className="app-shell">
      <header>
        <div>
          <h1>Admin dashboard</h1>
          <p>{session?.email} · {session?.role}</p>
        </div>
        <button type="button" onClick={signOut}>Sign out</button>
      </header>
      {error ? <p className="error">{error}</p> : null}
      {summary ? (
        <section className="kpis">
          <article><span>Developers</span><b>{summary.developers}</b></article>
          <article><span>Projects</span><b>{summary.projects}</b></article>
          <article><span>Connected devices</span><b>{summary.connectedDevices}</b></article>
          <article><span>Pending onboarding</span><b>{summary.pendingOnboarding}</b></article>
        </section>
      ) : null}
      <section className="panel">
        <h2>Developers</h2>
        <table>
          <thead>
            <tr><th>Code</th><th>Email</th><th>Status</th><th>Account</th></tr>
          </thead>
          <tbody>
            {developers.map((item) => (
              <tr key={item.developerId}>
                <td>{item.employeeCode}</td>
                <td>{item.email}</td>
                <td>{item.onboardingStatus}</td>
                <td>{item.isActive ? 'Active' : 'Inactive'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
      <section className="panel">
        <h2>Projects</h2>
        <table>
          <thead>
            <tr><th>Name</th><th>Description</th></tr>
          </thead>
          <tbody>
            {projects.map((item) => (
              <tr key={item.projectId}>
                <td>{item.name}</td>
                <td>{item.description}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </main>
  )
}
