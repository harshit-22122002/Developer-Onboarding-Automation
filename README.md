# Developer-Onboarding-Automation

AI-powered developer environment setup and management system.

## Initial setup

This branch scaffolds the application from the project specification.

- `src/DeveloperOnboarding.Api` — ASP.NET Core Web API, EF Core, JWT
- `src/DeveloperOnboarding.Agent` — .NET Worker Service Local Agent
- `frontend` — React dashboard
- `diagram` — UML, ER diagram, and UI prototype

## Run locally

1. Start the API:

```bash
dotnet run --project src/DeveloperOnboarding.Api --launch-profile https
```

2. Start the frontend:

```bash
cd frontend
npm install
npm run dev
```

3. Open `http://localhost:5173`.

Seeded accounts:

- Admin: `admin@company.local` / `Admin#2026`
- Developer: `dev2041@company.local` / `Dev#2026`

The API uses SQL Server LocalDB and creates `DeveloperOnboarding` on first start.

## Authentication and authorization

- Sign in with JWT. Protected API routes require `Authorization: Bearer <token>`.
- Roles: `Admin` and `Developer`.
- Public routes: `/api/health`, `/api/auth/login`, `/api/auth/register`.
- Registration creates a Developer account only. Admin accounts are seeded.
- Developers can read only projects assigned to them.
- Admin-only routes include `/api/developers` and `/api/dashboard/admin`.
- Use `GET /api/auth/me` to restore the current session.

## Design artifacts

- [UML diagrams](diagram/uml.md)
- [ER diagram](diagram/er-diagram.md)
- [UI prototype](diagram/ui-prototype.html)
