import { useSession } from '../auth'
import { useAction } from '../hooks'
import { Messages, Page, Panel, Person } from '../ui'
import ChangePasswordForm from './ChangePasswordForm'

export default function AccountPage() {
  const session = useSession()
  const action = useAction()

  return (
    <Page title="Account" subtitle="Manage your sign-in details.">
      <Messages message={action.message} />
      <Panel className="narrow">
        <Person name={session.email} detail={session.role} />
      </Panel>
      <Panel className="narrow" title="Change password">
        <ChangePasswordForm action={action} />
      </Panel>
    </Page>
  )
}
