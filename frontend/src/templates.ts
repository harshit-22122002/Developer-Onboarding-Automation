import type { ApplyTemplateResult, SetupTemplate, TemplateRequirement } from './types'

export function describeRequirement(item: TemplateRequirement) {
  if (item.category === 'Setting') return item.softwareName
  if (item.versionRule === 'Latest') return `${item.softwareName} (latest)`
  return `${item.softwareName} ${item.requiredVersion}${item.versionRule === 'Minimum' ? '+' : ''}`
}

export function summarizeTemplate(template: SetupTemplate) {
  return template.requirements.map(describeRequirement).join(', ')
}

export function describeApplied(name: string, { added, skipped }: ApplyTemplateResult) {
  const kept = skipped.length ? ` Kept the project's existing ${skipped.join(', ')}.` : ''
  if (added === 0) return `Nothing new to add from ${name}.${kept}`
  return `Added ${added} requirement${added === 1 ? '' : 's'} from ${name}.${kept}`
}

export function toRequirementRequest(item: TemplateRequirement) {
  return {
    category: item.category,
    softwareKey: item.softwareKey,
    versionRule: item.versionRule,
    requiredVersion: item.versionRule === 'Latest' ? null : item.requiredVersion,
    approvedSource: item.approvedSource,
  }
}
