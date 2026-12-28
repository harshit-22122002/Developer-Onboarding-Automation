import { createHash, timingSafeEqual } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { createServer } from 'node:http'
import { join } from 'node:path'
import nodemailer from 'nodemailer'
import { render, validate } from './template.mjs'

const MAX_BODY = 64 * 1024

export function createSender(config) {
  const transport = config.mode === 'smtp'
    ? nodemailer.createTransport({ ...config.smtp, disableFileAccess: true, disableUrlAccess: true })
    : nodemailer.createTransport({ streamTransport: true, buffer: true, newline: 'windows', disableFileAccess: true, disableUrlAccess: true })

  async function send(message) {
    const { html, text } = render(message)
    const info = await transport.sendMail({
      from: config.from,
      to: message.to,
      subject: message.subject,
      html,
      text,
      headers: { 'Auto-Submitted': 'auto-generated', 'X-Auto-Response-Suppress': 'All' },
    })
    if (config.mode === 'preview') {
      await mkdir(config.outbox, { recursive: true })
      const stamp = new Date().toISOString().replace(/[:.]/g, '-')
      const kind = String(message.kind || 'email').replace(/[^A-Za-z0-9-]/g, '')
      const base = join(config.outbox, `${stamp}-${Number(message.id) || 0}-${kind}`)
      await writeFile(`${base}.eml`, info.message)
      await writeFile(`${base}.html`, html)
    } else if (info.rejected?.length) {
      throw Object.assign(new Error('The recipient was rejected.'), { responseCode: 550 })
    }
    return { messageId: info.messageId, mode: config.mode }
  }

  return { send, verify: () => (config.mode === 'smtp' ? transport.verify() : Promise.resolve(true)), close: () => transport.close() }
}

const digest = (value) => createHash('sha256').update(String(value)).digest()

function reply(response, status, body) {
  response.writeHead(status, { 'Content-Type': 'application/json' })
  response.end(JSON.stringify(body))
}

async function readJson(request) {
  const chunks = []
  let size = 0
  for await (const chunk of request) {
    size += chunk.length
    if (size > MAX_BODY) throw Object.assign(new Error('Too large'), { status: 413 })
    chunks.push(chunk)
  }
  try {
    return JSON.parse(Buffer.concat(chunks).toString('utf8'))
  } catch {
    throw Object.assign(new Error('Invalid JSON'), { status: 400 })
  }
}

export function createMailerServer({ token, sender, mode, log = console.log }) {
  if (!token || token.length < 32) throw new Error('MAILER_TOKEN must be at least 32 characters.')
  const expected = digest(`Bearer ${token}`)

  return createServer(async (request, response) => {
    if (!timingSafeEqual(digest(request.headers.authorization ?? ''), expected)) return reply(response, 401, { message: 'Unauthorized.' })
    if (request.method === 'GET' && request.url === '/health') return reply(response, 200, { status: 'ok', mode })
    if (request.method !== 'POST' || request.url !== '/send') return reply(response, 404, { message: 'Not found.' })

    let message
    try {
      message = await readJson(request)
    } catch (error) {
      return reply(response, error.status ?? 400, { message: error.message, retryable: false })
    }
    const problem = validate(message)
    if (problem) return reply(response, 400, { message: problem, retryable: false })

    try {
      const result = await sender.send(message)
      log(`Email ${message.id ?? ''} ${message.kind ?? ''} ${mode === 'smtp' ? 'sent' : 'saved to outbox'}`)
      return reply(response, 200, result)
    } catch (error) {
      // 5xx SMTP replies are permanent, except for authentication problems an operator can fix.
      const permanent = error.responseCode >= 500 && error.code !== 'EAUTH'
      log(`Email ${message.id ?? ''} failed: ${error.code ?? error.responseCode ?? 'error'}`)
      return reply(response, permanent ? 422 : 502, { message: String(error.message).slice(0, 300), retryable: !permanent })
    }
  })
}
