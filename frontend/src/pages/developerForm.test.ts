import { describe, expect, it } from 'vitest'
import type { Developer } from '../types'
import { createDeveloperForm, getRequiredFields, validateDeveloperForm } from './developerForm'

const legacy: Developer = {
  developerId: 1,
  email: 'dev@company.com',
  fullName: 'Dev One',
  employeeCode: 'DEV-1',
  onboardingStatus: 'Pending',
  isActive: true,
  connectedDevices: 0,
  deviceCount: 0,
  completedTasks: 0,
  totalTasks: 0,
  projects: [],
  revision: 1,
}

describe('developer form', () => {
  it('requires the core details of a new developer', () => {
    const errors = validateDeveloperForm(createDeveloperForm(null), null, [], getRequiredFields(null))
    expect(errors.fullName).not.toBe('')
    expect(errors.jobTitle).not.toBe('')
    expect(errors.department).not.toBe('')
    expect(errors.startDate).not.toBe('')
    expect(errors.employmentType).toBe('')
  })

  it('lets an older account stay without details it never had', () => {
    const errors = validateDeveloperForm(createDeveloperForm(legacy), legacy, [], getRequiredFields(legacy))
    expect(Object.values(errors).filter(Boolean)).toEqual([])
  })

  it('rejects an email another developer uses', () => {
    const form = { ...createDeveloperForm(null), email: 'DEV@company.com' }
    expect(validateDeveloperForm(form, null, [legacy], getRequiredFields(null)).email).toBe(
      'Email is already registered.',
    )
  })
})
