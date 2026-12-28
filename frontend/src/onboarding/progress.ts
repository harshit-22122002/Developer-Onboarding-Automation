import { createContext } from 'react'
import type { DeveloperDashboardData, Device } from '../types'

/** Dashboard figures plus whether any computer is paired, including one that is offline right now. */
export type DeveloperProgress = DeveloperDashboardData & { hasComputer: boolean }

export function withComputer(summary: DeveloperDashboardData, devices: Device[] | null): DeveloperProgress {
  const paired = devices?.some((device) => device.status !== 'Revoked') ?? false
  return { ...summary, hasComputer: summary.connectedDevices > 0 || paired }
}

export const DeveloperSummary = createContext<DeveloperProgress | null>(null)

/** Index of the onboarding step a developer should do next, or 4 once onboarding is complete. */
export function journeyStep(summary: DeveloperProgress): number {
  if (summary.assignedProjects === 0) return 0
  if (summary.onboardingStatus === 'Completed') return 4
  if (!summary.hasComputer) return 0
  if (summary.totalTasks === 0 || summary.outdatedPlans > 0) return 1
  if (summary.awaitingApproval > 0) return 2
  return 3
}
