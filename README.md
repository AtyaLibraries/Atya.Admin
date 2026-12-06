# Atya.Admin

A modular admin platform for new ASP.NET Core 10 applications: React admin UI (Arcline design system), ASP.NET Core Identity login, PostgreSQL with one schema per module.

> Status: **Step 5 — roles and permissions.** Plan: [docs/PLAN.md](docs/PLAN.md) · Board: [Atya.Admin project](https://github.com/orgs/AtyaLibraries/projects/7)

## Repository layout

| Path | Contents |
|---|---|
| `src/Atya.Admin.AspNetCore` | Core runtime: `AddAtyaAdmin()` / `MapAtyaAdmin()`, Identity (schema `identity`), auth API |
| `src/Atya.Admin.SystemInfo` | Example module `system`: System page and `/api/admin/system/info` |
| `src/Atya.Admin.Users` | Module `users`: Users page and `/api/admin/users` (list, create, edit, disable, reset password) |
| `src/Atya.Admin.Access` | Module `access`: roles, the permission matrix and assigning roles to users (`/api/admin/access`) |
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

**Visual Studio:** pick the launch profile **"Demo host + Admin UI (hot reload)"** in the toolbar's startup dropdown and press F5. It starts the demo host and `npm run dev`, and opens <http://localhost:5190/admin/>. Run `npm install` in `frontend/admin` once first.

Health probes: `/health`, `/health/live`, `/health/ready`. In Development, <http://localhost:5180/> shows the database status.

## Writing a module

A module is one class. Register it explicitly; nothing is discovered by scanning.

```csharp
public sealed class OrdersModule : IAdminModule
{
    public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");   // id: kebab-case, unique

    public void ConfigureServices(IServiceCollection services) =>
        services.AddScoped<OrderService>();

    public void Contribute(IAdminContributions contributions)
    {
        contributions.Permission(new PermissionDefinition("orders.read", "View orders"));
        contributions.Navigation(new NavigationItem("orders.list", "Orders", "/orders",
            Icon: "shopping-cart", Group: "Sales", Permission: "orders.read"));
    }

    // group = /api/admin/orders, already requires admin.access; each endpoint adds its own permission
    public void MapEndpoints(RouteGroupBuilder group) =>
        group.MapGet("/", (OrderService orders) => orders.ListAsync()).RequirePermission("orders.read");
}

builder.Services.AddAtyaAdmin(admin => admin.AddModule<OrdersModule>());
```

UI side: add `frontend/admin/src/modules/orders/index.ts` with `defineAdminModule({ id: "orders", routes: [{ path: "/orders", component: OrdersPage }] })` and list it in `src/modules/registry.ts`. The page is shown only when the server reports the module.

Startup fails with a coded error when the module set is wrong:

| Id | Meaning |
|---|---|
| ADM0001 | Module id is not kebab-case |
| ADM0002 | Two modules share an id |
| ADM0003 | A required module is not registered |
| ADM0004 | Modules depend on each other in a cycle |
| ADM0005 | Two navigation items share an id |
| ADM0006 | Two admin endpoints clash, or a host endpoint is under `/api/admin` |
| ADM0007 | A permission is declared twice |
| ADM0008 | A permission name is malformed or does not start with its module id |
| ADM0009 | A module endpoint has no permission of its own, or requires an undeclared one |
| ADM0010 | A navigation item requires an undeclared permission |

## Permissions

- Modules declare permissions (`{moduleId}.{resource}.{action}`); the platform adds `admin.access`, required for everything except signing in and out.
- Grants are Identity role claims (`atya.permission`) — no extra tables. The built-in role `super-admin` holds every permission, including ones added later.
- The bootstrap admin is created as `super-admin`. On an existing install where nobody holds `super-admin`, startup grants it to the earliest-created user.
- `users.advanced` (dangerous) unlocks account internals: every `AspNetUsers` column (never the password hash or security stamp) and user claims; user claims never grant admin permissions.
- Managing users is bounded by permissions: you can only change (edit, disable, reset password, delete, ...) users whose permissions you all hold; only a super-admin can manage a super-admin.
- `users.delete` (dangerous) deletes users permanently; you cannot delete yourself or the last enabled super-admin.
- Roles are managed by the `access` module (`access.roles.read`, `.write`, `.assign`; the last two are dangerous). Permissions come only through roles, never through user claims.
- Anti-escalation: you can only grant or remove permissions you hold, rename or delete roles whose permissions you all hold, and assign or remove roles whose permissions you all hold (`super-admin` only by a super-admin). Only changed items are checked.
- `super-admin` is read-only (no rename, delete or permission edits). You cannot change your own roles, the last enabled super-admin cannot lose the role, and a role edit that would leave you without `admin.access` is refused. Only declared permissions can be granted; stale claims are shown as unknown and dropped on save.
- The server checks every request; the UI only hides what you can't use (`useCan`, `<Can>`, route `permission`).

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
