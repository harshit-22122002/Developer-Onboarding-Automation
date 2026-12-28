import { loadEnv, readConfig } from './config.mjs'
import { createMailerServer, createSender } from './delivery.mjs'

const env = loadEnv()
const config = readConfig(env)
const sender = createSender(config)
const server = createMailerServer({ token: env.MAILER_TOKEN, sender, mode: config.mode })
const host = env.MAILER_HOST || '127.0.0.1'
const port = Number(env.MAILER_PORT ?? 5055)

server.listen(port, host, () => {
  console.log(`MAILER_READY ${server.address().port} ${config.mode}`)
})

function stop() {
  server.close(() => { sender.close(); process.exit(0) })
  setTimeout(() => process.exit(0), 5000).unref()
}

process.on('SIGINT', stop)
process.on('SIGTERM', stop)

// When the API starts the mailer, closing its input means the API has stopped.
if (env.MAILER_PARENT === 'true') {
  process.stdin.on('end', stop)
  process.stdin.resume()
}
