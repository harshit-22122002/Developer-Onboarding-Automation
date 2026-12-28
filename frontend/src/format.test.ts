import { describe, expect, it } from 'vitest'
import { labelOf, plural, timeAgo, toneOf } from './format'

describe('formatting', () => {
  it('describes statuses', () => {
    expect(labelOf('AwaitingApproval')).toBe('Awaiting approval')
    expect(toneOf('Failed')).toBe('bad')
    expect(toneOf('Other')).toBe('neutral')
  })

  it('pluralises counts', () => {
    expect(plural(1, 'task')).toBe('1 task')
    expect(plural(2, 'task')).toBe('2 tasks')
  })

  it('describes relative times', () => {
    expect(timeAgo(null)).toBe('Never')
    expect(timeAgo(new Date().toISOString())).toBe('Just now')
    expect(timeAgo(new Date(Date.now() - 5 * 60_000).toISOString())).toBe('5 min ago')
  })
})
