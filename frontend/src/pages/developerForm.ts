import type { Developer } from '../types'
import {
  check,
  email,
  employeeCode,
  maxLength,
  meaningful,
  password,
  personName,
  phone,
  required,
  singleLine,
  startDate,
} from '../validation'
import type { Rule } from '../validation'

const pass: Rule = () => ''

export const sameText = (left: string, right: string) => left.trim().toLowerCase() === right.trim().toLowerCase()

/** Keys follow the order of the fields on screen, so the first invalid field gets focus. */
export function createDeveloperForm(developer: Developer | null) {
  const profile = developer?.profile
  return {
    fullName: developer?.fullName ?? '',
    email: developer?.email ?? '',
    phoneNumber: profile?.phoneNumber ?? '',
    employeeCode: developer?.employeeCode ?? '',
    jobTitle: profile?.jobTitle ?? '',
    department: profile?.department ?? '',
    team: profile?.team ?? '',
    location: profile?.location ?? '',
    employmentType: profile?.employmentType ?? (developer ? '' : 'Full-time'),
    startDate: profile?.startDate ?? '',
    managerName: profile?.managerName ?? '',
    managerEmail: profile?.managerEmail ?? '',
    password: '',
    newPassword: '',
  }
}

export type DeveloperForm = ReturnType<typeof createDeveloperForm>

/** Older accounts may lack these details, but details that were filled in cannot be cleared. */
export function getRequiredFields(developer: Developer | null) {
  const profile = developer?.profile
  return {
    fullName: !developer || Boolean(developer.fullName),
    jobTitle: !developer || Boolean(profile?.jobTitle),
    department: !developer || Boolean(profile?.department),
    employmentType: !developer || Boolean(profile?.employmentType),
    startDate: !developer || Boolean(profile?.startDate),
  }
}

export type RequiredFields = ReturnType<typeof getRequiredFields>

export function validateDeveloperForm(
  form: DeveloperForm,
  developer: Developer | null,
  others: Developer[],
  requiredFields: RequiredFields,
) {
  const requireIf = (field: keyof RequiredFields, message: string): Rule =>
    requiredFields[field] ? required(message) : pass
  const unchanged = (value: string, stored: string | undefined) => Boolean(developer) && value.trim() === (stored ?? '').trim()
  const validateDetail = (value: string, stored: string | undefined, label: string, presence: Rule = pass) =>
    check(value, presence, singleLine(label), maxLength(100, label), unchanged(value, stored) ? pass : meaningful(label))
  const unique =
    (field: 'email' | 'employeeCode', message: string): Rule =>
    (value) =>
      value.trim() && others.some((other) => sameText(other[field], value)) ? message : ''

  return {
    fullName: check(
      form.fullName,
      requireIf('fullName', 'Enter the developer’s full name.'),
      singleLine('Full name'),
      maxLength(150, 'Full name'),
      unchanged(form.fullName, developer?.fullName) ? pass : personName('Full name'),
    ),
    email: check(form.email, unchanged(form.email, developer?.email) ? pass : email, unique('email', 'Email is already registered.')),
    phoneNumber: unchanged(form.phoneNumber, developer?.profile?.phoneNumber) ? '' : phone(form.phoneNumber),
    employeeCode: check(
      form.employeeCode,
      developer ? required('Enter an employee code.') : pass,
      employeeCode,
      unique('employeeCode', 'Employee code is already in use.'),
    ),
    jobTitle: validateDetail(form.jobTitle, developer?.profile?.jobTitle, 'Job title', requireIf('jobTitle', 'Enter a job title.')),
    department: validateDetail(form.department, developer?.profile?.department, 'Department', requireIf('department', 'Enter a department.')),
    team: validateDetail(form.team, developer?.profile?.team, 'Team'),
    location: validateDetail(form.location, developer?.profile?.location, 'Location'),
    employmentType: check(form.employmentType, requireIf('employmentType', 'Choose an employment type.')),
    startDate: check(
      form.startDate,
      requireIf('startDate', 'Choose a start date.'),
      form.startDate === developer?.profile?.startDate ? pass : startDate,
    ),
    managerName: check(
      form.managerName,
      singleLine('Manager name'),
      maxLength(150, 'Manager name'),
      unchanged(form.managerName, developer?.profile?.managerName) ? pass : personName('Manager name'),
    ),
    managerEmail: form.managerEmail.trim()
      ? check(
          form.managerEmail,
          unchanged(form.managerEmail, developer?.profile?.managerEmail) ? pass : email,
          (value) => (sameText(value, form.email) ? 'The manager’s email must be different from the developer’s email.' : ''),
        )
      : '',
    password: developer ? '' : password(form.password),
    newPassword: form.newPassword ? password(form.newPassword) : '',
  }
}
