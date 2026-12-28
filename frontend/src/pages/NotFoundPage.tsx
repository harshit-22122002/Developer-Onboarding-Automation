import { Link } from 'react-router-dom'
import { homePath } from '../session'
import { useAuth } from '../auth'
import Layout from '../Layout'
import { Empty, Page, Panel } from '../ui'
import { AuthLayout } from './AuthLayout'

const MESSAGE = 'The page you opened does not exist or has moved.'

export default function NotFoundPage() {
  const { session, ready } = useAuth()
  if (!ready) return <p className="status">Checking your session...</p>

  if (!session) {
    return (
      <AuthLayout>
        <div className="auth-form">
          <h1>Page not found</h1>
          <p className="muted">{MESSAGE}</p>
          <Link className="button primary block" to="/">
            Go to sign in
          </Link>
        </div>
      </AuthLayout>
    )
  }

  return (
    <Layout>
      <Page title="Page not found">
        <Panel>
          <Empty icon="search">
            <p>{MESSAGE}</p>
            <Link className="button primary" to={homePath(session.role)}>
              Go to your dashboard
            </Link>
          </Empty>
        </Panel>
      </Page>
    </Layout>
  )
}
