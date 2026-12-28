import assert from 'node:assert/strict'
import { mkdtemp, readdir, readFile, rm } from 'node:fs/promises'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { test } from 'node:test'
import { readConfig } from './config.mjs'
import { createMailerServer, createSender } from './delivery.mjs'
import { render, validate } from './template.mjs'

const TOKEN = 't'.repeat(40)
const message = {
  id: 7, kind: 'Welcome', to: 'dev@company.local', subject: 'Welcome aboard', name: 'Asha <b>',
  paragraphs: ['Your account is ready.'], details: [{ label: 'Employee code', value: 'DEV-1' }, { label: 'Team', value: '' }],
  action: { label: 'Sign in', url: 'http://localhost:5173/' },
}

/** A minimal SMTP server that keeps every message it receives. */
async function fakeSmtp(reject = false) {
  const received = []
  const server = createServer((socket) => {
    let data = null
    let buffer = ''
    socket.write('220 test ESMTP\r\n')
    socket.on('data', (chunk) => {
      buffer += chunk
      let end
      while ((end = buffer.indexOf('\r\n')) >= 0) {
        const line = buffer.slice(0, end)
        buffer = buffer.slice(end + 2)
        if (data !== null) {
          if (line === '.') { received.push(data); data = null; socket.write('250 queued\r\n') } else data += `${line}\n`
        } else if (/^EHLO|^HELO/i.test(line)) socket.write('250 test\r\n')
        else if (/^RCPT/i.test(line)) socket.write(reject ? '550 no such user\r\n' : '250 ok\r\n')
        else if (/^DATA/i.test(line)) { data = ''; socket.write('354 go\r\n') }
        else if (/^QUIT/i.test(line)) socket.end('221 bye\r\n')
        else socket.write('250 ok\r\n')
      }
    })
    socket.on('error', () => {})
  })
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve))
  return { received, port: server.address().port, close: () => server.close() }
}

async function startMailer(config) {
  const sender = createSender(config)
  const server = createMailerServer({ token: TOKEN, sender, mode: config.mode, log: () => {} })
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve))
  const url = `http://127.0.0.1:${server.address().port}`
  const post = (body, token = TOKEN) => fetch(`${url}/send`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: JSON.stringify(body) })
  return { post, close: () => { server.closeAllConnections(); server.close(); sender.close() } }
}

test('templates escape values and skip empty details', () => {
  const { html, text } = render(message)
  assert.match(html, /Asha &lt;b&gt;/)
  assert.doesNotMatch(html, /Team/)
  assert.match(text, /Employee code: DEV-1/)
})

test('invalid messages are refused', () => {
  assert.equal(validate(message), '')
  assert.ok(validate({ ...message, to: 'a@b.com,c@d.com' }))
  assert.ok(validate({ ...message, subject: 'Hi\r\nBcc: x@y.z' }))
  assert.ok(validate({ ...message, action: { label: 'x', url: 'javascript:alert(1)' } }))
})

test('SMTP settings are required outside preview mode', () => {
  assert.throws(() => readConfig({}), /SMTP_HOST/)
  const config = readConfig({ SMTP_HOST: 'smtp.example.com', MAIL_FROM: 'a@example.com' })
  assert.equal(config.smtp.requireTLS, true)
})

test('preview mode saves the email', async () => {
  const outbox = await mkdtemp(join(tmpdir(), 'doa-mail-'))
  const mailer = await startMailer(readConfig({ MAILER_PREVIEW: 'true', MAILER_OUTBOX: outbox }))
  try {
    assert.equal((await mailer.post(message, 'wrong')).status, 401)
    assert.equal((await mailer.post(message)).status, 200)
    const files = await readdir(outbox)
    const eml = await readFile(join(outbox, files.find((file) => file.endsWith('.eml'))), 'utf8')
    assert.match(eml, /To: dev@company.local/)
    assert.match(eml, /Subject: Welcome aboard/)
  } finally {
    mailer.close()
    await rm(outbox, { recursive: true, force: true })
  }
})

test('SMTP mode delivers through Nodemailer', async () => {
  const smtp = await fakeSmtp()
  const mailer = await startMailer(readConfig({ SMTP_HOST: '127.0.0.1', SMTP_PORT: String(smtp.port), MAIL_FROM: 'no-reply@example.com' }))
  try {
    const response = await mailer.post(message)
    assert.equal(response.status, 200)
    assert.equal((await response.json()).mode, 'smtp')
    assert.match(smtp.received[0], /Subject: Welcome aboard/)
  } finally {
    mailer.close()
    smtp.close()
  }
})

test('shared contact cases match the mailer email rule', async () => {
  const cases = JSON.parse(await readFile(new URL('../tests/contact-cases.json', import.meta.url), 'utf8'))
  for (const address of cases.emails.valid) assert.equal(validate({ ...message, to: address }), '')
  for (const address of cases.emails.invalid) assert.equal(validate({ ...message, to: address }), 'The recipient is not a valid email address.')
})

test('a rejected recipient is not retried', async () => {
  const smtp = await fakeSmtp(true)
  const mailer = await startMailer(readConfig({ SMTP_HOST: '127.0.0.1', SMTP_PORT: String(smtp.port), MAIL_FROM: 'no-reply@example.com' }))
  try {
    const response = await mailer.post(message)
    assert.equal(response.status, 422)
    assert.equal((await response.json()).retryable, false)
  } finally {
    mailer.close()
    smtp.close()
  }
})
