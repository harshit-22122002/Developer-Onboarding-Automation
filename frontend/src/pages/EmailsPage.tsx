import { Fragment, useState } from 'react'
import { Icon } from '../icons'
import type { EmailNotification } from '../types'
import { Badge, Drawer, IconButton, Messages, Page, Panel, Pills, Table, When } from '../ui'
import { formatDate } from '../format'
import { send } from '../api'
import { useAction, useApi } from '../hooks'

const KINDS: Record<string, string> = {
  Welcome: 'Welcome',
  Registration: 'Registration',
  NewDeveloper: 'New developer',
  ManagerNotice: 'Manager notice',
  ProjectAssigned: 'Project assigned',
  ProjectRemoved: 'Project removed',
  PasswordChanged: 'Password changed',
  PasswordReset: 'Password reset',
  EmailChanged: 'Email changed',
  AccountDeactivated: 'Account deactivated',
  AccountReactivated: 'Account reactivated',
  AccountLocked: 'Account locked',
  DevicePaired: 'Computer connected',
  DeviceDisconnected: 'Computer disconnected',
  PlanOutdated: 'Plan outdated',
  TaskFailed: 'Task failed',
  OnboardingCompleted: 'Onboarding completed',
  RotateSecrets: 'Rotate secrets',
  ComplianceIssue: 'Compliance issue',
  OnboardingOverdue: 'Onboarding overdue',
  PasswordResetLink: 'Password reset link',
  EmailVerification: 'Email verification',
  Invitation: 'Invitation',
}

const kindOf = (kind: string) => KINDS[kind] ?? kind

export default function EmailsPage() {
  const [status, setStatus] = useState('')
  const emails = useApi<EmailNotification[]>(status ? `/api/emails?status=${status}` : '/api/emails', 10000)
  const action = useAction()
  const [open, setOpen] = useState<EmailNotification | null>(null)
  const preview = emails.data?.some((item) => item.status === 'Previewed')

  async function retry(item: EmailNotification) {
    if (await action.run(() => send(`/api/emails/${item.emailId}/retry`, 'POST'), 'Email queued again.'))
      emails.reload()
  }

  return (
    <Page title="Emails" subtitle="Notifications sent to developers, managers and administrators.">
      <Messages error={action.error} message={action.message} />
      <Messages error={emails.error} onRetry={emails.reload} />
      {preview ? (
        <p className="alert info">
          Preview mode is on. Emails are saved to the mailer/outbox folder. Add SMTP settings in mailer/.env to deliver
          them.
        </p>
      ) : null}
      <Pills
        label="Filter emails"
        value={status}
        onChange={setStatus}
        options={[
          ['', 'All'],
          ['Sent', 'Sent'],
          ['Previewed', 'Previewed'],
          ['Pending', 'Pending'],
          ['Failed', 'Failed'],
        ]}
      />
      <Panel flush>
        <Table
          columns={['Subject', 'Recipient', 'Status', 'Created', '']}
          empty={status ? `No ${status.toLowerCase()} emails.` : 'No emails yet.'}
          rows={
            emails.data?.map((item) => (
              <tr key={item.emailId}>
                <td>
                  <div>{item.subject}</div>
                  <div className="muted small">{kindOf(item.kind)}</div>
                </td>
                <td>{item.recipient}</td>
                <td>
                  <Badge value={item.status} />
                </td>
                <td>
                  <When value={item.createdAt} />
                </td>
                <td className="actions">
                  <IconButton icon="eye" label={`View ${item.subject}`} onClick={() => setOpen(item)} />
                  {item.status === 'Failed' ? (
                    <button type="button" className="sm" onClick={() => retry(item)} disabled={action.busy}>
                      <Icon name="refresh" small />
                      Retry
                    </button>
                  ) : null}
                </td>
              </tr>
            )) ?? (emails.error ? [] : null)
          }
        />
      </Panel>
      {open ? (
        <Drawer
          wide
          readOnly
          title={kindOf(open.kind)}
          submitLabel=""
          action={action}
          onClose={() => setOpen(null)}
          onSubmit={() => setOpen(null)}
          hideError
        >
          <dl>
            <dt>To</dt>
            <dd>{open.recipient}</dd>
            <dt>Status</dt>
            <dd>
              <Badge value={open.status} />
            </dd>
            <dt>Created</dt>
            <dd>{formatDate(open.createdAt)}</dd>
            {open.sentAt ? (
              <>
                <dt>Delivered</dt>
                <dd>{formatDate(open.sentAt)}</dd>
              </>
            ) : null}
            {open.nextAttemptAt ? (
              <>
                <dt>Next attempt</dt>
                <dd>{formatDate(open.nextAttemptAt)}</dd>
              </>
            ) : null}
            <dt>Attempts</dt>
            <dd>{open.attempts}</dd>
          </dl>
          {open.lastError ? <p className="alert error">{open.lastError}</p> : null}
          {open.content ? (
            <article className="email-preview" aria-label="Email preview">
              <div className="email-preview-head">Developer Onboarding</div>
              <div className="email-preview-body">
                <h3>{open.content.heading}</h3>
                <p>{open.content.name ? `Hi ${open.content.name},` : 'Hello,'}</p>
                {open.content.paragraphs.map((paragraph) => (
                  <p key={paragraph}>{paragraph}</p>
                ))}
                {open.content.details.length ? (
                  <dl>
                    {open.content.details.map((detail) => (
                      <Fragment key={detail.label}>
                        <dt>{detail.label}</dt>
                        <dd>{detail.value}</dd>
                      </Fragment>
                    ))}
                  </dl>
                ) : null}
                {open.content.action ? <span className="email-preview-action">{open.content.action.label}</span> : null}
              </div>
            </article>
          ) : null}
        </Drawer>
      ) : null}
    </Page>
  )
}
