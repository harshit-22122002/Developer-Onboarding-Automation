# ER diagram

SQL Server schema for Developer Onboarding Automation.

## Relationships

- One user has one developer profile.
- Developers and projects are many-to-many through `DeveloperProjects`.
- One project has many repositories and software requirements.
- One developer can register many devices.
- One device has many environment scans and agent connections.
- One environment scan contains many installed software records.
- One AI plan contains many onboarding tasks.
- One task has one approval record and many execution logs.

```mermaid
erDiagram
  ROLES ||--o{ USERS : has
  USERS ||--o| DEVELOPERS : profile
  DEVELOPERS ||--o{ DEVELOPER_PROJECTS : assigned
  PROJECTS ||--o{ DEVELOPER_PROJECTS : includes
  PROJECTS ||--o{ REPOSITORIES : has
  PROJECTS ||--o{ SOFTWARE_REQUIREMENTS : requires
  DEVELOPERS ||--o{ DEVICES : registers
  DEVICES ||--o{ AGENT_CONNECTIONS : heartbeats
  DEVICES ||--o{ ENVIRONMENT_SCANS : scanned_by
  ENVIRONMENT_SCANS ||--o{ INSTALLED_SOFTWARE : contains
  PROJECTS ||--o{ AI_PLANS : planned_for
  DEVELOPERS ||--o{ AI_PLANS : receives
  ENVIRONMENT_SCANS ||--o{ AI_PLANS : based_on
  AI_PLANS ||--o{ ONBOARDING_TASKS : contains
  ONBOARDING_TASKS ||--o| TASK_APPROVALS : approval
  ONBOARDING_TASKS ||--o{ TASK_EXECUTION_LOGS : produces
  DEVICES ||--o{ TASK_EXECUTION_LOGS : recorded_on

  ROLES {
    int RoleId PK
    string RoleName
  }
  USERS {
    int UserId PK
    int RoleId FK
    string Email
    string PasswordHash
    bool IsActive
  }
  DEVELOPERS {
    int DeveloperId PK
    int UserId FK
    string EmployeeCode
    string OnboardingStatus
  }
  PROJECTS {
    int ProjectId PK
    string Name
    string Description
    string Instructions
  }
  DEVELOPER_PROJECTS {
    int DeveloperId PK_FK
    int ProjectId PK_FK
    datetime AssignedOn
  }
  REPOSITORIES {
    int RepositoryId PK
    int ProjectId FK
    string Url
  }
  SOFTWARE_REQUIREMENTS {
    int RequirementId PK
    int ProjectId FK
    string SoftwareName
    string RequiredVersion
    string VersionRule
    string ApprovedSource
  }
  DEVICES {
    int DeviceId PK
    int DeveloperId FK
    string MachineName
    string OperatingSystem
    string Status
  }
  AGENT_CONNECTIONS {
    int ConnectionId PK
    int DeviceId FK
    datetime LastHeartbeat
    string Status
  }
  ENVIRONMENT_SCANS {
    int ScanId PK
    int DeviceId FK
    datetime ScannedAt
    string OsInfo
  }
  INSTALLED_SOFTWARE {
    int InstalledSoftwareId PK
    int ScanId FK
    string Name
    string Version
    string Status
  }
  AI_PLANS {
    int PlanId PK
    int ProjectId FK
    int DeveloperId FK
    int ScanId FK
    string Summary
  }
  ONBOARDING_TASKS {
    int TaskId PK
    int PlanId FK
    string ActionType
    string Description
    string Status
  }
  TASK_APPROVALS {
    int ApprovalId PK
    int TaskId FK
    int DeveloperId FK
    string Decision
    datetime DecidedAt
  }
  TASK_EXECUTION_LOGS {
    int LogId PK
    int TaskId FK
    int DeviceId FK
    string Result
    string ErrorText
    datetime StartedAt
    datetime CompletedAt
  }
```
