# Atya.Admin

A modular admin platform for new ASP.NET Core 10 applications: React admin UI (Arcline design system), ASP.NET Core Identity login, PostgreSQL with one schema per module.

> Status: **Step 0 — skeleton.** See [docs/PLAN.md](docs/PLAN.md) for the step-by-step MVP plan.

## Repository layout

| Path | Contents |
|---|---|
| `src/Atya.Admin.AspNetCore` | Core runtime: `AddAtyaAdmin()` / `MapAtyaAdmin()` |
| `samples/Atya.Admin.DemoHost` | Demo web app that uses the platform |
| `tests/Atya.Admin.Tests` | Integration tests (xUnit v3, real PostgreSQL via Testcontainers) |

## Run the demo host

Requirements: .NET 10 SDK, a PostgreSQL database. Docker is needed only for the integration tests.

1. Store the connection string as a user secret (never in `appsettings.json`):

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Admin" "Host=localhost;Port=5432;Database=atya_admin;Username=...;Password=..." --project samples/Atya.Admin.DemoHost
   ```

2. Run:

   ```powershell
   dotnet run --project samples/Atya.Admin.DemoHost
   ```

3. Open <http://localhost:5180/> — it shows `Postgres: connected (PostgreSQL x.y)`.
   Health probes: `/health`, `/health/live`, `/health/ready`.

If the connection string is missing, startup stops with a message that contains the `dotnet user-secrets` command.

## Build and test

```powershell
dotnet build -c Release
dotnet test -c Release
```

The PostgreSQL integration test is skipped automatically when Docker is not running.
