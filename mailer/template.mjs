const escape = (value) => String(value ?? '').replace(/[&<>"']/g, (char) => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
})[char])

// Keep this pattern aligned with Validation.cs and frontend/src/validation.ts; tests/contact-cases.json is the shared list.
const LOCAL = "[\\p{L}\\p{Nd}!#$%&'*+/=?^_`{|}~-]+"
const LABEL = '[\\p{L}\\p{Nd}](?:[\\p{L}\\p{Nd}-]*[\\p{L}\\p{Nd}])?'
const EMAIL = new RegExp(`^${LOCAL}(?:\\.${LOCAL})*@${LABEL}(?:\\.${LABEL})+$`, 'u')

/** Checks the message sent by the API. Returns an error message or an empty string. */
export function validate(message) {
  if (!message || typeof message !== 'object') return 'A message is required.'
  if (typeof message.to !== 'string' || message.to.length > 256 || !EMAIL.test(message.to) || message.to.indexOf('@') > 64) return 'The recipient is not a valid email address.'
  if (typeof message.subject !== 'string' || !message.subject.trim() || message.subject.length > 200 || /[\r\n]/.test(message.subject)) return 'The subject is invalid.'
  if (!Array.isArray(message.paragraphs) || message.paragraphs.length === 0) return 'The message has no content.'
  if (message.action && !/^https?:\/\/[^\s"<>]+$/.test(message.action.url ?? '')) return 'The action link is invalid.'
  return ''
}

export function render(message) {
  const details = (message.details ?? []).filter((item) => item?.value)
  const heading = message.heading || message.subject
  const greeting = message.name ? `Hi ${message.name},` : 'Hello,'
  const footer = message.footer || 'This is an automated message from Developer Onboarding Automation.'

  const rows = details.map((item) => `<tr>
      <td style="padding:8px 12px;color:#646a85;font-size:14px;border-bottom:1px solid #e6e8f2;width:40%">${escape(item.label)}</td>
      <td style="padding:8px 12px;color:#171a2e;font-size:14px;font-weight:600;border-bottom:1px solid #e6e8f2">${escape(item.value)}</td>
    </tr>`).join('')

  const html = `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>${escape(message.subject)}</title></head>
<body style="margin:0;padding:24px 12px;background:#f5f6fb;font-family:Segoe UI,Arial,sans-serif;color:#171a2e">
  <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center">
    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #e6e8f2">
      <tr><td style="background:#5b4cf0;background-image:linear-gradient(135deg,#6d5dfc,#4f6df5,#22a6e8);padding:20px 28px;color:#ffffff;font-size:16px;font-weight:700">Developer Onboarding</td></tr>
      <tr><td style="padding:28px">
        <h1 style="margin:0 0 16px;font-size:22px;line-height:1.3">${escape(heading)}</h1>
        <p style="margin:0 0 14px;font-size:15px;line-height:1.6">${escape(greeting)}</p>
        ${message.paragraphs.map((text) => `<p style="margin:0 0 14px;font-size:15px;line-height:1.6">${escape(text)}</p>`).join('\n        ')}
        ${rows ? `<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:8px 0 20px;background:#f5f6fb;border-radius:8px">${rows}</table>` : ''}
        ${message.action ? `<p style="margin:24px 0 8px"><a href="${escape(message.action.url)}" style="display:inline-block;background:#5b4cf0;color:#ffffff;text-decoration:none;font-weight:600;padding:12px 20px;border-radius:8px">${escape(message.action.label)}</a></p>` : ''}
      </td></tr>
      <tr><td style="padding:16px 28px;border-top:1px solid #e6e8f2;color:#646a85;font-size:12px;line-height:1.5">${escape(footer)}</td></tr>
    </table>
  </td></tr></table>
</body></html>`

  const text = [
    heading, '', greeting, '',
    ...message.paragraphs.flatMap((paragraph) => [paragraph, '']),
    ...details.map((item) => `${item.label}: ${item.value}`),
    ...(details.length ? [''] : []),
    ...(message.action ? [`${message.action.label}: ${message.action.url}`, ''] : []),
    footer,
  ].join('\n')

  return { html, text }
}
