import { existsSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

export const ROOT = dirname(fileURLToPath(import.meta.url))

/** Reads KEY=value lines from a .env file. Values already in the environment win. */
export function loadEnv(file = join(ROOT, '.env'), env = process.env) {
  if (!existsSync(file)) return env
  for (const raw of readFileSync(file, 'utf8').split(/\r?\n/)) {
    const match = /^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$/.exec(raw)
    if (!match || env[match[1]] !== undefined) continue
    const value = match[2]
    env[match[1]] = /^(["']).*\1$/.test(value) ? value.slice(1, -1) : value
  }
  return env
}

export function readConfig(env = process.env) {
  const port = Number(env.SMTP_PORT || 587)
  const host = env.SMTP_HOST?.trim() || ''
  const preview = env.MAILER_PREVIEW === 'true'
  if (!host && !preview) {
    throw new Error('Set SMTP_HOST in mailer/.env, or MAILER_PREVIEW=true to save emails to the outbox folder.')
  }
  if (host && (!Number.isInteger(port) || port < 1 || port > 65535)) throw new Error('SMTP_PORT must be a valid port.')
  if (host && !env.MAIL_FROM) throw new Error('Set MAIL_FROM to the sender address.')
  const secure = env.SMTP_SECURE ? env.SMTP_SECURE === 'true' : port === 465
  const local = ['localhost', '127.0.0.1', '::1'].includes(host)
  return {
    mode: host ? 'smtp' : 'preview',
    from: env.MAIL_FROM || 'Developer Onboarding <no-reply@localhost>',
    outbox: env.MAILER_OUTBOX || join(ROOT, 'outbox'),
    smtp: host ? {
      host,
      port,
      secure,
      requireTLS: !secure && !local,
      auth: env.SMTP_USER ? { user: env.SMTP_USER, pass: env.SMTP_PASSWORD || '' } : undefined,
      connectionTimeout: 10_000,
      greetingTimeout: 10_000,
      socketTimeout: 20_000,
    } : null,
  }
}
