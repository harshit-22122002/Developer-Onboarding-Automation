import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api } from '../api'
import { useAuth } from '../auth'

export default function DeveloperDashboard() {
  const navigate = useNavigate()
  const { session, logout } = useAuth()
  const [summary, setSummary] = useState(null)
  const [projects, setProjects] = useState([])
  const [error, setError] = useState('')

  useEffect(() => {
    Promise.all([
      api('/api/dashboard/developer'),
      api('/api/projects'),
    ])
      .then(([nextSummary, nextProjects]) => {
        setSummary(nextSummary)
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
          <h1>My onboarding</h1>
          <p>{session?.email} · {session?.role}{summary ? ` · ${summary.employeeCode}` : ''}</p>
        </div>
        <button type="button" onClick={signOut}>Sign out</button>
      </header>
      {error ? <p className="error">{error}</p> : null}
      {summary ? (
        <section className="kpis developer-kpis">
          <article><span>Onboarding status</span><b>{summary.onboardingStatus}</b></article>
          <article><span>Assigned projects</span><b>{summary.assignedProjects}</b></article>
        </section>
      ) : null}
      <section className="panel">
        <h2>Assigned projects</h2>
        <p>You can view only the projects assigned to your account. Connect the Local Agent after the remaining modules are implemented.</p>
        <table>
          <thead>
            <tr><th>Name</th><th>Instructions</th></tr>
          </thead>
          <tbody>
            {projects.length === 0 ? (
              <tr><td colSpan="2">No projects are assigned to this account yet.</td></tr>
            ) : projects.map((item) => (
              <tr key={item.projectId}>
                <td>{item.name}</td>
                <td>{item.instructions}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </main>
  )
}
