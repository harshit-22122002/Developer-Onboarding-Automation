import type { VersionRange } from './types'

/** Returns an error message, or an empty string when the value is fine. */
export type Rule = (value: string) => string

export function check(value: string, ...rules: Rule[]): string {
  for (const rule of rules) {
    const error = rule(value)
    if (error) return error
  }
  return ''
}

export const required =
  (message: string): Rule =>
  (value) =>
    value.trim() ? '' : message
export const maxLength =
  (limit: number, label: string): Rule =>
  (value) =>
    value.trim().length > limit ? `${label} can be at most ${limit} characters.` : ''
export const singleLine =
  (label: string): Rule =>
  (value) =>
    /\p{Cc}/u.test(value) ? `${label} cannot contain line breaks or control characters.` : ''

export const personName =
  (label: string): Rule =>
  (value) => {
    const text = value.trim()
    return !text || /^[\p{L}\p{M}][\p{L}\p{M} .'’-]*$/u.test(text)
      ? ''
      : `${label} can contain only letters, spaces, apostrophes, hyphens and full stops.`
  }
export const meaningful =
  (label: string): Rule =>
  (value) =>
    !value.trim() || /[\p{L}\p{Nd}]/u.test(value) ? '' : `${label} must include at least one letter or number.`

// Keep these patterns aligned with Validation.cs and mailer/template.mjs; tests/contact-cases.json is the shared list.
const LOCAL = "[\\p{L}\\p{Nd}!#$%&'*+/=?^_`{|}~-]+"
const LABEL = '[\\p{L}\\p{Nd}](?:[\\p{L}\\p{Nd}-]*[\\p{L}\\p{Nd}])?'
const EMAIL = new RegExp(`^${LOCAL}(?:\\.${LOCAL})*@${LABEL}(?:\\.${LABEL})+$`, 'u')

export const email: Rule = (value) => {
  const text = value.trim()
  if (!text) return 'Enter an email address.'
  if (text.length > 256) return 'Email can be at most 256 characters.'
  return EMAIL.test(text) && text.indexOf('@') <= 64 ? '' : 'Enter a valid email address, such as name@company.com.'
}

export const companyEmail =
  (domains: string[]): Rule =>
  (value) => {
    if (!domains.length) return ''
    const domain = value.trim().toLowerCase().split('@').pop() ?? ''
    return domains.includes(domain)
      ? ''
      : `Use your company email address (${domains.map((item) => `@${item}`).join(', ')}).`
  }

export const PASSWORD_RULES: [string, (value: string) => boolean][] = [
  ['8+ characters', (value) => value.length >= 8],
  ['Upper-case letter', (value) => /\p{Lu}/u.test(value)],
  ['Lower-case letter', (value) => /\p{Ll}/u.test(value)],
  ['Number', (value) => /\p{Nd}/u.test(value)],
  ['Symbol', (value) => /[^\p{L}\p{Nd}]/u.test(value)],
]

export const password: Rule = (value) => {
  if (!value) return 'Enter a password.'
  if (value.length > 100) return 'Password can be at most 100 characters.'
  const missing = PASSWORD_RULES.filter(([, test]) => !test(value)).map(([label]) => label.toLowerCase())
  return missing.length ? `Password needs: ${missing.join(', ')}.` : ''
}

export const employeeCode: Rule = (value) => {
  const text = value.trim()
  if (!text) return ''
  if (text.length > 30) return 'Employee code can be at most 30 characters.'
  return /^[A-Za-z0-9][A-Za-z0-9_-]*$/.test(text) ? '' : 'Use only letters, numbers, hyphens and underscores.'
}

export const EMPLOYMENT_TYPES = ['Full-time', 'Part-time', 'Contract', 'Intern']

// Keep this pattern aligned with DeveloperService.PhonePattern; tests/contact-cases.json is the shared list.
export const phone: Rule = (value) => {
  const text = value.trim()
  if (!text) return ''
  const digits = text.replace(/\D/g, '').length
  return text.length <= 20 && /^\+?(?:\(\d+\)|\d)(?:[ -]?(?:\(\d+\)|\d))*$/.test(text) && digits >= 7 && digits <= 15
    ? ''
    : 'Enter a valid phone number with 7 to 15 digits, such as +91 98765 43210.'
}

export const startDate: Rule = (value) => {
  if (!value) return ''
  const date = new Date(`${value}T00:00:00Z`)
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || Number.isNaN(date.getTime())) return 'Enter a valid start date.'
  const limit = new Date()
  limit.setUTCFullYear(limit.getUTCFullYear() + 1)
  return date.getUTCFullYear() < 1970 || date > limit
    ? 'Start date must be from 1 January 1970 up to one year from today.'
    : ''
}

const RESERVED = /^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$/i

export function folderName(name: string): string {
  const cleaned = name.replace(/[^A-Za-z0-9_-]+/g, '-').replace(/^-+|-+$/g, '')
  if (!cleaned) return 'project'
  if (RESERVED.test(cleaned)) return `${cleaned}-folder`
  return cleaned.slice(0, 60)
}

/** Flags a name that another item already uses, including names that map to the same folder. */
export const uniqueName =
  (others: string[], kind: string): Rule =>
  (value) => {
    const text = value.trim()
    const folder = folderName(text).toLowerCase()
    const clash = others.find((other) => folderName(other).toLowerCase() === folder)
    if (!clash) return ''
    return clash.toLowerCase() === text.toLowerCase()
      ? `A ${kind} with this name already exists.`
      : `This name uses the same folder as "${clash}". Choose a different name.`
  }

const HTTPS_REPOSITORY = /^https:\/\/[A-Za-z0-9][A-Za-z0-9.-]*(:\d{1,5})?(\/[A-Za-z0-9_.~-]+)+\/?$/
const SSH_REPOSITORY = /^git@[A-Za-z0-9][A-Za-z0-9.-]*:[A-Za-z0-9_~][A-Za-z0-9_.~-]*(\/[A-Za-z0-9_.~-]+)*$/

export const repositoryUrl: Rule = (value) => {
  const text = value.trim()
  if (!text) return 'Enter the repository URL.'
  if (text.length > 500) return 'Repository URL can be at most 500 characters.'
  if (/^https?:\/\/[^/]*@/.test(text)) return 'Remove the username or token from the URL.'
  if (text.startsWith('http://')) return 'Use an https:// URL.'
  return !text.includes('..') && (HTTPS_REPOSITORY.test(text) || SSH_REPOSITORY.test(text))
    ? ''
    : 'Enter an https:// or git@host:path repository URL.'
}

export function repositoryIdentity(url: string): string {
  let value = url.trim()
  if (value.startsWith('https://')) value = value.slice(8)
  else if (value.startsWith('git@')) value = value.slice(4).replace(':', '/')
  value = value.replace(/\/+$/, '').replace(/\.git$/i, '')
  const slash = value.indexOf('/')
  if (slash < 0) return value.toLowerCase()
  const host = value.slice(0, slash).toLowerCase()
  return ['github.com', 'gitlab.com', 'bitbucket.org'].includes(host) ? value.toLowerCase() : host + value.slice(slash)
}

export const branch: Rule = (value) => {
  const text = value.trim()
  if (!text) return ''
  const valid =
    /^[A-Za-z0-9_][A-Za-z0-9_./-]{0,99}$/.test(text) &&
    !text.includes('..') &&
    !text.includes('//') &&
    !text.endsWith('/') &&
    !text.endsWith('.') &&
    !text.endsWith('.lock')
  return valid ? '' : 'Enter a valid branch name, such as main or release/1.0.'
}

export function normalizeSubfolder(value: string): string {
  return value
    .trim()
    .replace(/\\/g, '/')
    .replace(/^\/+|\/+$/g, '')
}

export const subfolder: Rule = (value) => {
  const text = normalizeSubfolder(value)
  if (!text) return ''
  if (text.length > 200) return 'Working folder can be at most 200 characters.'
  const valid = text
    .split('/')
    .every(
      (part) =>
        /^[A-Za-z0-9_][A-Za-z0-9_.-]{0,59}$/.test(part) && !part.endsWith('.') && !RESERVED.test(part.split('.')[0]),
    )
  return valid ? '' : 'Enter a folder inside the repository, such as src/web.'
}

export const variableName: Rule = (value) => {
  const text = value.trim()
  if (!text) return 'Enter a variable name.'
  if (text.length > 100) return 'Variable name can be at most 100 characters.'
  if (/^\d/.test(text)) return 'Variable name cannot start with a digit.'
  return /^[A-Za-z_][A-Za-z0-9_]*$/.test(text) ? '' : 'Use only letters, digits and underscores.'
}

export const variableValue: Rule = (value) => {
  if (!value.trim()) return 'Enter a value.'
  if (value.length > 2000) return 'Value can be at most 2000 characters.'
  return /\p{Cc}/u.test(value) ? 'Enter the value on a single line.' : ''
}

function parts(version: string): number[] {
  const result: number[] = []
  for (const part of version.split('.')) {
    if (!/^\d+$/.test(part)) break
    result.push(Number(part))
  }
  return result
}

function compare(a: number[], b: number[]): number {
  for (let index = 0; index < b.length; index++) {
    const difference = (a[index] ?? 0) - b[index]
    if (difference) return difference
  }
  return 0
}

function provides(range: VersionRange, version: string, rule: string): boolean {
  const wanted = parts(version)
  if (range.majors)
    return rule === 'Minimum' ? wanted[0] <= Math.max(...range.majors) : range.majors.includes(wanted[0])
  const newest = parts(range.newest)
  const tooNew = range.newest.includes('.') ? compare(newest, wanted) < 0 : wanted[0] > newest[0]
  if (tooNew) return false
  const oldest = parts(range.oldest)
  return rule === 'Minimum' || compare(wanted, oldest) >= 0 || compare(oldest, wanted) === 0
}

export const version =
  (software: string, range: VersionRange | null | undefined, rule: string): Rule =>
  (value) => {
    const text = value.trim()
    if (!text) return 'Enter a version.'
    if (!/^\d{1,4}(\.\d{1,6}){0,3}$/.test(text) && !/^\d{1,4}(\.\d{1,6}){0,2}\.x$/.test(text)) {
      return 'Enter a version such as 20.x or 8.0. A wildcard x can only be the last part.'
    }
    if (range && !provides(range, text, rule))
      return `${software} is available in ${range.description}. Choose a version in that range.`
    return ''
  }

export interface EnvEntry {
  name: string
  value: string
}

/** Reads NAME=value lines, skipping blanks and comments. */
export function parseEnvFile(text: string): { entries: EnvEntry[]; error: string } {
  const entries = new Map<string, EnvEntry>()
  const lines = text.split(/\r?\n/)
  for (let index = 0; index < lines.length; index++) {
    const line = lines[index].trim()
    if (!line || line.startsWith('#')) continue
    const match = /^(?:export\s+)?([^=\s]+)\s*=\s*(.*)$/.exec(line)
    if (!match) return { entries: [], error: `Line ${index + 1} is not a NAME=value entry.` }
    const name = match[1]
    const nameError = variableName(name)
    if (nameError) return { entries: [], error: `Line ${index + 1}: ${nameError}` }
    let value = match[2].trim()
    const quoted = /^'([^']*)'\s*(#.*)?$/.exec(value)
    const double = /^"((?:\\.|[^"\\])*)"\s*(#.*)?$/.exec(value)
    if (quoted) value = quoted[1]
    else if (double) value = double[1].replace(/\\([\\"])/g, '$1')
    else value = value.replace(/\s+#.*$/, '')
    const valueError = variableValue(value)
    if (valueError) return { entries: [], error: `Line ${index + 1} (${name}): ${valueError}` }
    const key = name.toLowerCase()
    if (entries.has(key)) return { entries: [], error: `Line ${index + 1}: ${name} appears more than once.` }
    entries.set(key, { name, value })
  }
  if (entries.size === 0) return { entries: [], error: 'Paste at least one NAME=value line.' }
  if (entries.size > 100) return { entries: [], error: 'Import at most 100 variables at once.' }
  return { entries: [...entries.values()], error: '' }
}
