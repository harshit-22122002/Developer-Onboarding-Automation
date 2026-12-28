/** Shapes returned by the API. They mirror the records in DeveloperOnboarding.Api/DTOs. */

export type Role = 'Admin' | 'Developer'

export interface Session {
  token: string
  email: string
  role: Role
  userId: number
  developerId: number | null
}

export type CurrentUser = Omit<Session, 'token'> & { isActive: boolean }

export interface RegisterPayload {
  email: string
  password: string
}

export interface ProjectRef {
  projectId: number
  name: string
}

export interface Developer {
  developerId: number
  email: string
  fullName: string
  employeeCode: string
  onboardingStatus: string
  isActive: boolean
  connectedDevices: number
  deviceCount: number
  completedTasks: number
  totalTasks: number
  projects: ProjectRef[]
}

export interface Project {
  projectId: number
  name: string
  description: string
  instructions: string
  developerCount: number
  requirementCount: number
  repositoryCount: number
}

export interface Repository {
  repositoryId: number
  projectId: number
  name: string
  url: string
  branch: string
  dependencyType: string
}

export interface Requirement {
  requirementId: number
  projectId: number
  category: string
  softwareKey: string
  softwareName: string
  requiredVersion: string
  versionRule: string
  approvedSource: string
}

export interface AssignedDeveloper {
  developerId: number
  fullName: string
  email: string
  onboardingStatus: string
  assignedOn: string
}

export interface ProjectDetail {
  projectId: number
  name: string
  description: string
  instructions: string
  repositories: Repository[]
  requirements: Requirement[]
  developers: AssignedDeveloper[]
  environmentVariables: EnvironmentVariable[]
}

export interface EnvironmentVariable {
  environmentVariableId: number
  projectId: number
  name: string
  value: string | null
}

export interface CatalogOption {
  key: string
  name: string
}

export interface Catalog {
  software: (CatalogOption & { approvedSource: string })[]
  settings: (CatalogOption & { description: string })[]
  versionRules: string[]
  dependencyTypes: string[]
}

export interface PairingCode {
  code: string
  expiresAt: string
}

export interface Device {
  deviceId: number
  developerId: number
  developerEmail: string
  machineName: string
  operatingSystem: string
  status: string
  registeredAt: string
  lastHeartbeat: string | null
  agentVersion: string | null
  scanRequested: boolean
  lastScanAt: string | null
}

export interface InstalledSoftware {
  key: string
  name: string
  version: string
  status: string
}

export interface Scan {
  scanId: number
  deviceId: number
  scannedAt: string
  machineName: string
  osInfo: string
  software: InstalledSoftware[]
}

export interface ScanSummary {
  scanId: number
  scannedAt: string
  osInfo: string
  softwareCount: number
}

export interface AnalysisItem {
  softwareKey: string
  software: string
  requiredVersion: string
  versionRule: string
  installedVersion: string | null
  status: string
  recommendation: string
}

export interface EnvironmentAnalysis {
  deviceId: number
  projectId: number
  scanId: number
  summary: string
  actionsRequired: number
  source: string
  items: AnalysisItem[]
}

export type TaskStatus =
  | 'Pending'
  | 'AwaitingApproval'
  | 'Approved'
  | 'Rejected'
  | 'Running'
  | 'Completed'
  | 'Failed'
  | 'Skipped'

export interface Task {
  taskId: number
  planId: number
  sequence: number
  actionType: string
  title: string
  description: string
  reason: string
  softwareKey: string | null
  currentVersion: string | null
  targetVersion: string | null
  status: TaskStatus
  blockedReason: string | null
  startedAt: string | null
  completedAt: string | null
  projectId: number
  projectName: string
  developerId: number
  developerEmail: string
  deviceId: number
  machineName: string
}

export interface Approval {
  approvalId: number
  decision: string
  decidedAt: string
  comment: string | null
  matchesCurrentParameters: boolean
}

export interface ExecutionLog {
  logId: number
  taskId: number
  deviceId: number
  result: string
  output: string
  error: string | null
  exitCode: number | null
  startedAt: string
  completedAt: string | null
  possibleCause: string | null
  suggestedSteps: string[]
  analysisSource: string | null
}

export interface TaskDetail {
  task: Task
  repositoryUrl: string | null
  approvals: Approval[]
  logs: ExecutionLog[]
}

export interface BulkDecisionResult {
  updated: number
  skipped: string[]
}

export interface Plan {
  planId: number
  projectId: number
  projectName: string
  developerId: number
  developerEmail: string
  deviceId: number
  machineName: string
  summary: string
  source: string
  status: string
  createdAt: string
  tasks: Task[]
}

export interface ActivityItem {
  at: string
  type: string
  message: string
  developerEmail: string | null
  taskId: number | null
  result: string | null
}

export interface ProjectProgress {
  projectId: number
  name: string
  developers: number
  completedTasks: number
  totalTasks: number
}

export interface AdminDashboardData {
  totalDevelopers: number
  totalProjects: number
  connectedDevices: number
  pendingOnboarding: number
  completedTasks: number
  failedTasks: number
  onboarding: Developer[]
  recentActivity: ActivityItem[]
  projectProgress: ProjectProgress[]
}

export interface DeveloperDashboardData {
  employeeCode: string
  onboardingStatus: string
  assignedProjects: number
  connectedDevices: number
  awaitingApproval: number
  completedTasks: number
  failedTasks: number
  totalTasks: number
  recentActivity: ActivityItem[]
}
