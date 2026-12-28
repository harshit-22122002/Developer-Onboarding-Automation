import { describe, expect, it } from 'vitest'
import {
  branch,
  check,
  companyEmail,
  email,
  employeeCode,
  folderName,
  maxLength,
  meaningful,
  normalizeSubfolder,
  parseEnvFile,
  password,
  personName,
  phone,
  repositoryIdentity,
  repositoryUrl,
  required,
  singleLine,
  startDate,
  subfolder,
  uniqueName,
  variableName,
  variableValue,
  version,
} from './validation'
import type { Rule } from './validation'

function expectRules(rule: Rule, valid: string[], invalid: string[]) {
  for (const value of valid) expect(rule(value), value).toBe('')
  for (const value of invalid) expect(rule(value), value).not.toBe('')
}

describe('text rules', () => {
  it('returns the first failing rule', () => {
    expect(check('', required('Required'), maxLength(3, 'Name'))).toBe('Required')
    expect(check('abcd', required('Required'), maxLength(3, 'Name'))).toBe('Name can be at most 3 characters.')
  })

  it('rejects line breaks', () => expectRules(singleLine('Name'), ['One line'], ['Two\nlines']))

  it('accepts names with letters and common punctuation', () =>
    expectRules(
      personName('Full name'),
      ['', "Ana O'Neil", 'Jean-Luc Picard', 'Dr. Rao', 'Zoë'],
      ['R2D2', '-Ana', 'Ana@home'],
    ))

  it('requires a letter or number', () => expectRules(meaningful('Team'), ['', 'Team 1'], ['---', '!!!']))
})

describe('account rules', () => {
  it('validates email addresses', () =>
    expectRules(
      email,
      ['name@company.com', 'first.last+tag@mail.company.co'],
      ['', 'name', 'name@company', 'a..b@company.com', 'name@-company.com', `${'a'.repeat(65)}@company.com`],
    ))

  it('limits registration to company domains', () => {
    expectRules(companyEmail(['company.com']), ['me@Company.com'], ['me@other.com'])
    expect(companyEmail([])('me@other.com')).toBe('')
  })

  it('lists the missing password requirements', () => {
    expect(password('Secret#2026')).toBe('')
    expect(password('secret')).toBe('Password needs: 8+ characters, upper-case letter, number, symbol.')
    expect(password('')).toBe('Enter a password.')
  })

  it('validates employee codes', () =>
    expectRules(employeeCode, ['', 'DEV-2041', 'dev_1'], ['-DEV', 'DEV 1', 'a'.repeat(31)]))
})

describe('profile rules', () => {
  it('validates phone numbers', () =>
    expectRules(
      phone,
      ['', '+91 98765 43210', '(020) 7946-0958'],
      ['12345', '98765abc10', '+1 234 567 890 123 456', '98765--43210'],
    ))

  it('keeps start dates in range', () => {
    const tooLate = `${new Date().getUTCFullYear() + 2}-01-01`
    expectRules(startDate, ['', '1970-01-01', '2026-01-05'], ['1969-12-31', tooLate, '05/01/2026', '2026-13-01'])
  })
})

describe('project rules', () => {
  it('creates safe folder names', () => {
    expect(folderName('Web App!')).toBe('Web-App')
    expect(folderName('CON')).toBe('CON-folder')
    expect(folderName('***')).toBe('project')
  })

  it('detects names that share a folder', () => {
    const rule = uniqueName(['web app'], 'project')
    expect(rule('Web App')).toBe('A project with this name already exists.')
    expect(rule('web-app')).toContain('same folder')
    expect(rule('api')).toBe('')
  })

  it('validates repository URLs', () => {
    expectRules(
      repositoryUrl,
      ['https://github.com/org/repo.git', 'git@github.com:org/repo.git'],
      ['', 'http://github.com/org/repo', 'https://user:token@github.com/org/repo', 'https://github.com/org/../repo'],
    )
  })

  it('treats https and ssh URLs of one repository as the same', () =>
    expect(repositoryIdentity('git@github.com:Org/Repo.git')).toBe(repositoryIdentity('https://github.com/org/repo/')))

  it('validates branches', () => expectRules(branch, ['', 'main', 'release/1.0'], ['a..b', 'a//b', 'main/', 'x.lock']))

  it('validates working folders', () => {
    expect(normalizeSubfolder('\\src\\web\\')).toBe('src/web')
    expectRules(subfolder, ['', 'src/web'], ['../web', 'src/CON', 'src web'])
  })

  it('validates versions against the available range', () => {
    const range = { oldest: '18', newest: '24', majors: [18, 20, 22, 24], description: '18 to 24' }
    expectRules(version('Node.js', range, 'Exact'), ['20.x', '22.1'], ['', 'x.1', '19', '20.x.1'])
    expect(version('Node.js', range, 'Minimum')('19')).toBe('')
    expect(version('Node.js', range, 'Minimum')('26')).toContain('available in 18 to 24')
  })
})

describe('environment variable rules', () => {
  it('validates names and values', () => {
    expectRules(variableName, ['API_URL', '_private'], ['', '1API', 'API-URL'])
    expectRules(variableValue, ['value'], ['', ' ', 'a\nb', 'a'.repeat(2001)])
  })

  it('parses .env files', () => {
    const { entries, error } = parseEnvFile('# comment\nexport A=1\nB="two words" # note\nC=\'three\'\nD=four # note')
    expect(error).toBe('')
    expect(entries).toEqual([
      { name: 'A', value: '1' },
      { name: 'B', value: 'two words' },
      { name: 'C', value: 'three' },
      { name: 'D', value: 'four' },
    ])
  })

  it('reports the line that is wrong', () => {
    expect(parseEnvFile('A=1\nbroken').error).toBe('Line 2 is not a NAME=value entry.')
    expect(parseEnvFile('A=1\na=2').error).toContain('more than once')
    expect(parseEnvFile('').error).toBe('Paste at least one NAME=value line.')
  })
})
