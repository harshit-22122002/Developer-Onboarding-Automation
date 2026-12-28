import { loadEnv, readConfig } from './config.mjs'
import { createSender } from './delivery.mjs'

const config = readConfig(loadEnv())
const sender = createSender(config)
try {
  await sender.verify()
  console.log(config.mode === 'smtp' ? `Connected to ${config.smtp.host}:${config.smtp.port}.` : `Preview mode. Emails are saved to ${config.outbox}.`)
} catch (error) {
  console.error(`Could not connect to the SMTP server: ${error.message}`)
  process.exitCode = 1
} finally {
  sender.close()
}
