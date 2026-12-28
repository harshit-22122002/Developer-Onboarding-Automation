export type Tone = 'good' | 'warn' | 'bad' | 'info' | 'neutral' | ''

const TONES: Record<string, Tone> = {
  Completed: 'good',
  Installed: 'good',
  Connected: 'good',
  Active: 'good',
  Approved: 'info',
  Running: 'info',
  InProgress: 'info',
  AwaitingApproval: 'warn',
  Pending: 'warn',
  Outdated: 'warn',
  Unknown: 'warn',
  Skipped: 'neutral',
  Disconnected: 'neutral',
  Inactive: 'neutral',
  Failed: 'bad',
  Rejected: 'bad',
  Missing: 'bad',
  Revoked: 'bad',
  Sent: 'good',
  Previewed: 'info',
  Invited: 'info',
  Created: 'good',
  Updated: 'info',
  Deleted: 'bad',
  Viewed: 'warn',
  Unverified: 'warn',
  TemporaryPassword: 'warn',
  Compliant: 'good',
  OutOfCompliance: 'bad',
  Unreachable: 'bad',
  Cancelled: 'neutral',
}

const LABELS: Record<string, string> = {
  AwaitingApproval: 'Awaiting approval',
  InProgress: 'In progress',
  Unknown: 'Could not check',
  Connected: 'Online',
  Disconnected: 'Offline',
  Revoked: 'Disconnected',
  Unverified: 'Email not verified',
  TemporaryPassword: 'Temporary password',
  OutOfCompliance: 'Out of compliance',
}

export function toneOf(value: string): Tone {
  return TONES[value] || 'neutral'
}

export function labelOf(value: string): string {
  return LABELS[value] || value
}

export function formatDate(value: string | null | undefined): string {
  return value ? new Date(value).toLocaleString() : '—'
}

export function timeAgo(value: string | null | undefined): string {
  if (!value) return 'Never'
  const seconds = Math.round((Date.now() - new Date(value).getTime()) / 1000)
  if (seconds < 45) return 'Just now'
  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `${minutes} min ago`
  const hours = Math.round(minutes / 60)
  if (hours < 24) return `${hours} hr ago`
  const days = Math.round(hours / 24)
  if (days < 7) return days === 1 ? 'Yesterday' : `${days} days ago`
  return new Date(value).toLocaleDateString()
}

export function plural(count: number, word: string): string {
  return `${count} ${word}${count === 1 ? '' : 's'}`
}
