# UML diagrams

Developer Onboarding Automation has three actors: Admin, Developer, and Local Agent. Gemini analyses environments and errors. The backend validates plans and only approved allowlisted tasks run on the developer machine.

## Use case diagram

```mermaid
flowchart LR
  Admin((Admin))
  Developer((Developer))
  Agent((Local Agent))
  Gemini((Gemini))

  subgraph Platform["Developer Onboarding Automation"]
    UC1[Manage developers]
    UC2[Manage projects and repositories]
    UC3[Define software requirements]
    UC4[Monitor onboarding and logs]
    UC5[Sign in with JWT]
    UC6[Pair Local Agent]
    UC7[Scan environment]
    UC8[Review AI setup plan]
    UC9[Approve or reject tasks]
    UC10[Execute approved tasks]
    UC11[Analyse environment and errors]
  end

  Admin --> UC1
  Admin --> UC2
  Admin --> UC3
  Admin --> UC4
  Admin --> UC5
  Developer --> UC5
  Developer --> UC6
  Developer --> UC7
  Developer --> UC8
  Developer --> UC9
  Agent --> UC6
  Agent --> UC7
  Agent --> UC10
  Gemini --> UC11
  UC8 -.-> UC11
  UC9 --> UC10
```

## Class diagram

```mermaid
classDiagram
  class User {
    +int UserId
    +string Email
    +string PasswordHash
    +int RoleId
    +bool IsActive
    +Login()
    +Logout()
  }
  class Role {
    +int RoleId
    +string RoleName
  }
  class Developer {
    +int DeveloperId
    +int UserId
    +string EmployeeCode
    +string OnboardingStatus
    +AssignProject()
    +ViewStatus()
  }
  class Project {
    +int ProjectId
    +string Name
    +string Description
    +string Instructions
    +AddRequirement()
    +AddRepository()
  }
  class DeveloperProject {
    +int DeveloperId
    +int ProjectId
    +DateTime AssignedOn
  }
  class Repository {
    +int RepositoryId
    +int ProjectId
    +string Url
  }
  class SoftwareRequirement {
    +int RequirementId
    +int ProjectId
    +string SoftwareName
    +string RequiredVersion
    +string VersionRule
    +string ApprovedSource
  }
  class Device {
    +int DeviceId
    +int DeveloperId
    +string MachineName
    +string OperatingSystem
    +string Status
    +Pair()
    +Heartbeat()
    +Revoke()
  }
  class AgentConnection {
    +int ConnectionId
    +int DeviceId
    +DateTime LastHeartbeat
    +string Status
  }
  class EnvironmentScan {
    +int ScanId
    +int DeviceId
    +DateTime ScannedAt
    +string OsInfo
  }
  class InstalledSoftware {
    +int InstalledSoftwareId
    +int ScanId
    +string Name
    +string Version
    +string Status
  }
  class AIPlan {
    +int PlanId
    +int ProjectId
    +int DeveloperId
    +int ScanId
    +string Summary
    +Validate()
  }
  class OnboardingTask {
    +int TaskId
    +int PlanId
    +string ActionType
    +string Description
    +string Status
    +Approve()
    +Reject()
  }
  class TaskApproval {
    +int ApprovalId
    +int TaskId
    +int DeveloperId
    +string Decision
    +DateTime DecidedAt
  }
  class TaskExecutionLog {
    +int LogId
    +int TaskId
    +int DeviceId
    +string Result
    +string ErrorText
    +DateTime StartedAt
    +DateTime CompletedAt
  }
  class AIService {
    +AnalyseEnvironment()
    +GeneratePlan()
    +AnalyseError()
  }
  class AutomationService {
    +ValidateApprovedTask()
    +DispatchNextTask()
    +RecordResult()
  }

  User "1" --> "1" Role
  User "1" --> "0..1" Developer
  Developer "1" --> "*" DeveloperProject
  Project "1" --> "*" DeveloperProject
  Project "1" --> "*" Repository
  Project "1" --> "*" SoftwareRequirement
  Developer "1" --> "*" Device
  Device "1" --> "*" AgentConnection
  Device "1" --> "*" EnvironmentScan
  EnvironmentScan "1" --> "*" InstalledSoftware
  Project "1" --> "*" AIPlan
  Developer "1" --> "*" AIPlan
  EnvironmentScan "1" --> "*" AIPlan
  AIPlan "1" --> "*" OnboardingTask
  OnboardingTask "1" --> "0..1" TaskApproval
  OnboardingTask "1" --> "*" TaskExecutionLog
  AIService --> AIPlan
  AutomationService --> OnboardingTask
```

## Onboarding sequence diagram

```mermaid
sequenceDiagram
  actor Admin
  actor Developer
  participant UI as React Dashboard
  participant API as ASP.NET Core API
  participant DB as SQL Server
  participant Gemini
  participant Agent as Local Agent

  Admin->>UI: Create developer, project, requirements
  UI->>API: POST /api/projects and requirements
  API->>DB: Save project data
  Developer->>UI: Sign in and open assigned project
  Developer->>UI: Generate pairing code
  UI->>API: POST /api/agent/pairing-code
  Developer->>Agent: Enter pairing code
  Agent->>API: POST /api/agent/register
  API->>DB: Register device
  Developer->>UI: Start environment scan
  Agent->>API: POST /api/agent/environment/scan
  API->>Gemini: Analyse scan vs requirements
  Gemini-->>API: Structured setup plan
  API->>DB: Validate and store AIPlan and tasks
  Developer->>UI: Approve or reject tasks
  UI->>API: POST /api/tasks/{id}/approve
  Agent->>API: GET /api/agent/tasks/next
  API-->>Agent: Next approved allowlisted task
  Agent->>Agent: Run PowerShell or C# action
  Agent->>API: POST /api/agent/tasks/{id}/result
  API->>DB: Update status and logs
```

## Task status diagram

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> AwaitingApproval: Plan validated
  AwaitingApproval --> Approved: Developer approves
  AwaitingApproval --> Rejected: Developer rejects
  Approved --> Running: Agent starts task
  Running --> Completed: Execution succeeds
  Running --> Failed: Execution fails
  Failed --> AwaitingApproval: Plan parameters change
  Approved --> Skipped: Task skipped
  Completed --> [*]
  Rejected --> [*]
  Skipped --> [*]
```
