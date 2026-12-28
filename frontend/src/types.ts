/** Shapes returned by the API. They mirror the records in DeveloperOnboarding.Api/DTOs. */

export type Role = 'Admin' | 'Developer'

/** The sign-in token itself stays in an HttpOnly cookie. */
export interface Session {
  email: string
  role: Role
  userId: number
  developerId: number | null
  mustChangePassword?: boolean
  verificationRequired?: boolean
}

export type CurrentUser = Session & { isActive: boolean }

export interface RegisterPayload {
  fullName?: string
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
  revision: number
  warnings?: string[] | null
  profile?: DeveloperProfile | null
  accountState?: 'Ready' | 'Invited' | 'Unverified' | 'TemporaryPassword'
}

export interface DeveloperProfile {
  phoneNumber: string
  jobTitle: string
  department: string
  team: string
  location: string
  employmentType: string
  startDate: string | null
  managerName: string
  managerEmail: string
}

export interface EmailNotification {
  emailId: number
  kind: string
  recipient: string
  subject: string
  status: string
  attempts: number
  lastError: string | null
  createdAt: string
  sentAt: string | null
  nextAttemptAt: string | null
  content: {
    name: string | null
    heading: string
    paragraphs: string[]
    details: { label: string; value: string }[]
    action: { label: string; url: string } | null
  } | null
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
  workingFolder: string
  isPrivate: boolean
  revision: number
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
  revision: number
  warnings?: string[] | null
}

export type TemplateRequirement = Omit<Requirement, 'requirementId' | 'projectId' | 'revision' | 'warnings'>

export interface SetupTemplate {
  setupTemplateId: number
  name: string
  description: string
  requirements: TemplateRequirement[]
  revision: number
  createdAt: string
}

export interface ApplyTemplateResult {
  added: number
  skipped: string[]
}

export interface DeviceCleanup {
  deviceId: number
  machineName: string
  status: string
  removedVariables: number
  note: string | null
  finishedAt: string | null
}

export interface Offboarding {
  offboardingId: number
  developerId: number
  developerName: string
  developerEmail: string
  startedAt: string
  secretsToRotate: string[]
  secretsRotatedAt: string | null
  secretsRotatedBy: string | null
  cleanups: DeviceCleanup[]
}

export interface Compliance {
  deviceId: number
  machineName: string
  developerId: number
  developerName: string
  developerEmail: string
  checkedAt: string | null
  issues: string[]
}

export interface Overdue {
  developerId: number
  developerName: string
  developerEmail: string
  onboardingStatus: string
  dueAt: string
  reminders: number
  lastReminderAt: string | null
}

export interface Monitoring {
  complianceIntervalHours: number
  overdueAfterDays: number
  compliance: Compliance[]
  overdue: Overdue[]
  offboardings: Offboarding[]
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
  revision: number
  folderName: string
  warnings?: string[] | null
}

export interface EnvironmentVariable {
  environmentVariableId: number
  projectId: number
  name: string
  value: string | null
  revision: number
  unreadable: boolean
}

export interface AuditEntry {
  auditEntryId: number
  occurredAt: string
  actor: string
  action: string
  entityType: string
  entityId: string
  target: string
  changes: { field: string; before: string | null; after: string | null }[]
  ipAddress: string | null
}

export interface AuditPage {
  entries: AuditEntry[]
  total: number
  page: number
  pageSize: number
  entityTypes: string[]
}

export interface CatalogOption {
  key: string
  name: string
}

export interface VersionRange {
  oldest: string
  newest: string
  majors: number[] | null
  description: string
}

export interface RegistrationOptions {
  enabled: boolean
  allowedDomains: string[]
  emailLinks: boolean
  invitationExpiresIn: string
}

export interface Catalog {
  software: (CatalogOption & { approvedSource: string; sideBySide: boolean; available: VersionRange | null })[]
  settings: (CatalogOption & { description: string })[]
  versionRules: string[]
  dependencyTypes: string[]
  dependencyManagers: { type: string; label: string; file: string }[]
}

export interface AgentPackage {
  available: boolean
  sizeBytes: number
  builtAt: string | null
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
  scanExpired: boolean
  scanIsStale: boolean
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
  warnings?: string[] | null
}

export type TaskStatus =
  'Pending' | 'AwaitingApproval' | 'Approved' | 'Rejected' | 'Running' | 'Completed' | 'Failed' | 'Skipped'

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
  statusNote: string | null
  canOverwriteLocalValues: boolean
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
  outdatedReason: string | null
  warnings?: string[] | null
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
  outdatedPlans: number
}
