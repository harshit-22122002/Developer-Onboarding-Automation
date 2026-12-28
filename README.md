# Developer-Onboarding-Automation

AI-powered developer environment setup and management system.

Administrators define projects, repositories and software requirements. A Local Agent on the developer's Windows computer scans it, the backend (with Google Gemini for explanations) builds a setup plan, the developer approves each task, and the agent executes only the approved, allowlisted operations.

## Projects

| Path | Contents |
| --- | --- |
| `src/DeveloperOnboarding.Api` | ASP.NET Core 8 Web API, EF Core (SQL Server), JWT and device authentication, Gemini `AIService` |
| `src/DeveloperOnboarding.Agent` | .NET Worker Service Local Agent with predefined PowerShell scripts |
| `src/DeveloperOnboarding.Shared` | Agent contracts, approved software catalog, validation rules |
| `frontend` | React dashboard for administrators and developers |
| `mailer` | Nodemailer service that delivers notification emails |
| `tests/DeveloperOnboarding.Tests` | Unit and integration tests |
| `postman` | Postman collection for the REST API |
| `diagram` | UML, ER diagram and UI prototype |

## Prerequisites

Windows 10/11, .NET 8 SDK, Node.js 20 or newer, SQL Server LocalDB, Git, and winget (for software installation).

## Run locally

1. Create a local signing key once. It is stored in .NET user secrets, outside the repository.

```powershell
$bytes = New-Object byte[] 64
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($bytes)) --project src/DeveloperOnboarding.Api
```

2. Start the API. The database `DeveloperOnboardingPlatform` is created and migrated on first start.

```powershell
dotnet run --project src/DeveloperOnboarding.Api --launch-profile http
```

3. Start the frontend and open `http://localhost:5173`.

```powershell
cd frontend
npm install
npm run dev
```

4. Sign in. In Development these accounts and a sample project are seeded:

- Admin: `admin@company.local` / `Admin#2026`
- Developer: `dev2041@company.local` / `Dev#2026`

Swagger UI is available at `http://localhost:5003/swagger`.

## Gemini API key (optional)

```powershell
dotnet user-secrets set "Gemini:ApiKey" "<your key>" --project src/DeveloperOnboarding.Api
```

The model is set by `Gemini:Model` (default `gemini-3.5-flash-lite`). A busy or rate-limited model is tried three times within `Gemini:TimeoutSeconds` (30). After three failed requests Gemini is paused for two minutes. Without a key, or when a response fails validation, rule-based summaries and error advice are used and the screen shows `Source: Rules`.

## Email notifications

Install the mailer once with `npm install` in the `mailer` folder. In Development the API starts it automatically. Without SMTP settings, emails are saved as `.eml` and `.html` files in `mailer/outbox`. To deliver real email, copy `mailer/.env.example` to `mailer/.env`, fill in the SMTP settings, check them with `npm run verify` and restart the API.

| Event | Recipient |
| --- | --- |
| Developer account created | Developer (welcome or invitation), and their manager if one is set |
| Self-registration | Developer (email verification) and administrators |
| Forgot password | Account owner |
| Project assigned or removed | Developer |
| Password changed or reset, email changed, account locked, deactivated or reactivated | Account owner (both addresses for an email change) |
| Computer connected or disconnected | Developer |
| Setup plan outdated or task failed | Developer |
| Onboarding completed | Developer, manager and administrators |

Emails are queued in the database with the change that caused them and retried after temporary failures. They never contain passwords or keys. One-time account links are encrypted while queued, hidden from the Emails page and removed after delivery. Administrators can inspect them and retry failed ones on the **Emails** page.

## Connect the Local Agent

### Installer

Build the installer once and restart the API. Developers then download it from the **Computer** page.

```powershell
.\installer\Build-AgentInstaller.ps1 -ServerUrl https://onboarding.example.com
```

Add `-CertificateThumbprint` to sign it with a code-signing certificate from your certificate store. The installer sets the agent up for the current Windows user, starts it in the background at sign-in and writes its log to `%LOCALAPPDATA%\DevOnboardingAgent\agent.log`. Open **Developer Onboarding Agent** from the Start menu to pair again, and remove it from Windows Settings > Apps.

When an installation needs a restart, setup pauses. After Windows restarts and the agent starts again, that task continues automatically once.

### From source

1. Sign in as a developer, open **Computer** and generate a pairing code (single use, 10 minutes).
2. Run the agent on the developer's computer:

```powershell
dotnet run --project src/DeveloperOnboarding.Agent -- --pair <CODE>
```

`dotnet run` uses the Development environment, where **`Agent:DryRun` is `true`**: the computer is scanned but approved tasks are only reported as `Skipped`. To let it really install, clone and configure, turn dry run off:

```powershell
dotnet run --project src/DeveloperOnboarding.Agent -- --Agent:DryRun=false
```

| Setting | Meaning |
| --- | --- |
| `Agent:ServerUrl` | Backend address. HTTPS is required except for localhost. |
| `Agent:DryRun` | Report tasks as skipped without changing anything. |
| `Agent:WorkspaceRoot` | Clone destination. Default `%USERPROFILE%\DevOnboarding`. |
| `Agent:DataDirectory` | Device credential (DPAPI encrypted) and unsent results. Default `%LOCALAPPDATA%\DevOnboardingAgent`. |
| `Agent:MinimumFreeDiskMb` | Free disk space required before installs and clones. Default 1024. |

`--unpair` removes the stored credential. Pairing a computer that is already paired asks whether to replace it; `--replace` answers yes.

## Software, dependencies and private repositories

The approved catalog covers Node.js, .NET SDK, Git, Python, Java (JDK), Go, MySQL, PostgreSQL, SQL Server Express, Redis (Memurai Developer), Docker Desktop, Visual Studio Code, Visual Studio Community, IntelliJ IDEA, PyCharm, JetBrains Rider, WebStorm, Postman, Yarn and pnpm.

Repositories can install dependencies with npm, Yarn, pnpm, .NET, Python (pip in a `.venv`), Maven or Gradle. Maven and Gradle use the repository's wrapper script or an installed copy of the tool.

Mark a repository as **Private** to add Git setup to the plan. The agent fills in the developer's Git name and email when they are empty, prepares an SSH key for `git@` URLs and shows its public key, and checks access before cloning.

## Setup templates

Administrators create reusable sets of requirements on the **Templates** page or with **Save as template** on a project. A template can be chosen when creating a project or applied to an existing one. Requirements a project already has for the same software are kept, and later template edits do not change projects.

## Monitoring and offboarding

The **Monitoring** page shows compliance, overdue onboarding and offboarding. These checks are configured under `Monitoring`.

- Online computers are rescanned every `ComplianceIntervalHours` (24). A computer that no longer meets the requirements of a finished project is flagged, and the developer and administrators are emailed.
- Onboarding is overdue `OverdueAfterDays` (7) after the start date. The developer gets up to `MaxReminders` (3) reminders, `ReminderEveryDays` (3) apart.
- Deactivating a developer who received environment variables queues cleanup on their computers. The Local Agent removes the `.env` values it wrote when it next connects, and administrators are reminded to rotate those shared secrets.

## Safety model

- Executable tasks come only from the backend's comparison of a scan with project requirements. Gemini writes explanations; it cannot add tasks or change parameters.
- The agent accepts data, not commands. Package identifiers come from its own catalog, repository URLs and branches are validated, and files stay inside the workspace folder.
- A task runs only after the developer approves its current parameters, and is handed out once.
- Installers that need administrator rights show their own Windows (UAC) prompt. Approval in the dashboard does not grant administrator access.
- `InstallDependencies` runs the build and install scripts of the assigned repository, so only add repositories you trust.
- An SSH key created by the agent has no passphrase and stays in the developer's `.ssh` folder. Only the public key appears in the task log.
- The **Audit log** records who created, changed or deleted accounts, developers, projects, repositories, requirements, assignments, devices and environment variables, and who viewed a variable's value. Secret values are never written to it.
- Project environment variables are encrypted in the database and shown only to administrators who choose to reveal them. After approval the agent writes them to `.env` in each cloned repository, or in the project folder when there is no repository. Their values are kept out of task logs and AI prompts. The agent refuses a `.env` tracked by Git and stops when local values differ, until the developer chooses to use the project's values.

## Known limitations

- Replacing a newer Node.js with an older one (for example 22 to 20) is not automated: its installer refuses. The plan says so and the task fails with that reason; uninstall the newer version first.
- Python versions are installed side by side and found through the `py` launcher.
- The installed agent is updated by running a newer installer.
- Offboarding cleanup needs the computer to come online again, and it cannot reach a computer that was disconnected before the developer was deactivated. Cloned source code stays on the computer.
- The supported version range of each tool is listed in `SoftwareCatalog` and needs updating as new major versions are released.

## Tests

```powershell
dotnet test
cd frontend; npm test; npm run lint; npm run format:check; npm run build
cd ../mailer; npm test
```

Integration tests create a temporary LocalDB database and drop it afterwards. Import `postman/DeveloperOnboarding.postman_collection.json` to test the API by hand.

## Production

```powershell
dotnet publish src/DeveloperOnboarding.Api -c Release -o publish/api
dotnet publish src/DeveloperOnboarding.Agent -c Release -o publish/agent
```

The API package includes the React app, so one site serves both. Development settings are left out of both packages.

| Setting (environment variable) | Purpose |
| --- | --- |
| `ConnectionStrings__DefaultConnection` | SQL Server. Migrations run at startup, so the account needs schema rights. |
| `Jwt__Key` | Token signing key, 32 bytes or more. The API will not start without it. |
| `Seed__AdminEmail`, `Seed__AdminPassword` | First start only. The password must satisfy the password rule. |
| `Registration__AllowedEmailDomains__0` | Company domain allowed to self-register, for example `yourcompany.com`. Empty disables self-registration. |
| `Accounts__RequireEmailVerification` | Self-registered developers verify their email before signing in. Default `true`; skipped when email links are unavailable. |
| `Accounts__RequirePasswordChange` | Passwords set by an administrator must be replaced at the next sign-in. Default `true`. |
| `Gemini__ApiKey` | Optional. |
| `DataProtection__KeysPath` | Persistent, private folder for the keys that encrypt project environment variables. The keys are protected with Windows DPAPI for the account that runs the API. Without this setting the keys live in that account's profile. If they are lost, the values must be entered again. |
| `ForwardedHeaders__KnownProxies__0` | IP address of a reverse proxy that is not on the same machine. |
| `Cors__Origins__0` | Only if the website is hosted on a different origin. |
| `Onboarding__MaxFailedLogins`, `Onboarding__LockoutMinutes` | Account lockout. Default 5 attempts and 15 minutes. |
| `Onboarding__ScanMaxAgeHours`, `Onboarding__ApprovalLifetimeHours` | How long a scan and an unused approval stay valid. Default 24 hours each. |
| `Onboarding__ScanRequestTimeoutMinutes` | When an unanswered scan request expires. Default 5. |
| `RateLimiting__AnalysisPermitsPerMinute` | AI requests per user per minute. Default 30. |
| `Email__AppUrl` | Public dashboard address used for links in emails. |
| `Email__MailerUrl`, `Email__MailerToken` | Address of the mailer and its shared token (32 characters or more). Use HTTPS unless the mailer is on this computer. Run `npm start` in `mailer` with SMTP settings and the same value as `MAILER_TOKEN`. Emails stay queued until these are set. |
| `AgentInstaller__Path` | Location of the agent installer. Default `AgentPackage\DevOnboardingAgentSetup.exe` beside the API. |
| `Email__Enabled` | Set to `false` to turn notifications off. |

Demo accounts and projects are seeded only in Development. Serve everything over HTTPS, either at the reverse proxy or with a Kestrel certificate. `GET /api/health` returns 503 when the database is unreachable. Set `Agent:ServerUrl` in the agent's `appsettings.json` to the HTTPS address.

Passwords need at least 8 characters with an upper-case letter, a lower-case letter, a number and a symbol. Signed-in users change theirs on the **Account** page, opened from their name at the bottom of the sidebar. With `Email__AppUrl` set, users can reset a forgotten password by email and administrators can invite developers to choose their own password.

The dashboard keeps its session in an HttpOnly cookie. API clients can still use the bearer token from `POST /api/auth/login`. Signing out revokes that session.

### Not yet covered

HTTPS certificate and hosting setup, CI/CD, backups, file or central logging, and list pagination.

## Design artifacts

- [UML diagrams](diagram/uml.md)
- [ER diagram](diagram/er-diagram.md)
- [UI prototype](diagram/ui-prototype.html)
