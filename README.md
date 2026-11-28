# Atya.Admin

A modular admin platform for new ASP.NET Core 10 applications: React admin UI (Arcline design system), ASP.NET Core Identity login, PostgreSQL with one schema per module.

> Status: **Step 1 — shell and login.** Plan: [docs/PLAN.md](docs/PLAN.md) · Board: [Atya.Admin project](https://github.com/orgs/AtyaLibraries/projects/7)

## Repository layout

| Path | Contents |
|---|---|
| `src/Atya.Admin.AspNetCore` | Core runtime: `AddAtyaAdmin()` / `MapAtyaAdmin()`, Identity (schema `identity`), auth API |
| `src/Atya.Admin.Ui` | Ships the built admin UI as static web assets under `/admin` |
| `frontend/admin` | Admin UI source: React + TypeScript + Vite, Arcline tokens |
| `samples/Atya.Admin.DemoHost` | Demo web app that uses the platform |
| `tests/Atya.Admin.Tests` | Integration tests (xUnit v3, real PostgreSQL via Testcontainers) |

## Run locally

Requirements: .NET 10 SDK, Node 24, a PostgreSQL database. Docker is needed only for the integration tests.

1. Store secrets for the demo host (never in `appsettings.json`):

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Admin" "Host=localhost;Port=5432;Database=atya_admin;Username=...;Password=..." --project samples/Atya.Admin.DemoHost
   dotnet user-secrets set "Admin:Bootstrap:Email" "admin@example.com" --project samples/Atya.Admin.DemoHost
   dotnet user-secrets set "Admin:Bootstrap:Password" "<at least 12 characters>" --project samples/Atya.Admin.DemoHost
   ```

   The bootstrap admin is created only when the user table is empty. In Development, migrations create the `identity` schema automatically.

2. Start the backend:

   ```powershell
   dotnet run --project samples/Atya.Admin.DemoHost
   ```

3. Either work on the UI with hot reload at <http://localhost:5190/admin/>:

   ```powershell
   cd frontend/admin; npm install; npm run dev
   ```

   or build it once and use the backend directly at <http://localhost:5180/admin/>:

   ```powershell
   cd frontend/admin; npm install; npm run build
   ```

Health probes: `/health`, `/health/live`, `/health/ready`. In Development, <http://localhost:5180/> shows the database status.

## Design tokens

`frontend/admin/src/styles/tokens.css` is generated from the Arcline design system. Change tokens there, then run `npm run sync-tokens` in `frontend/admin`.

## Build and test

```powershell
dotnet build -c Release
dotnet test -c Release
```

PostgreSQL integration tests are skipped automatically when Docker is not running.

## Database migrations

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/Atya.Admin.AspNetCore --startup-project src/Atya.Admin.AspNetCore --context AdminIdentityDbContext --output-dir Identity/Migrations
```
