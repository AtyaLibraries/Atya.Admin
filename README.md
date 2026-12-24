# Atya.Admin

A modular admin platform for new ASP.NET Core 10 applications: React admin UI (Arcline design system), ASP.NET Core Identity login, PostgreSQL with one schema per module.

> Status: **MVP complete (Steps 0–7); Steps 8 (email), 9 (active sessions), 10 (custom profile fields), 11 (dashboard and security report), 12 (pages declared in C#), 13 (production setup), 14 (pilot app and its fixes) and 15 (packages and template on nuget.org) done.** Plan: [docs/PLAN.md](docs/PLAN.md) · Board: [Atya.Admin project](https://github.com/orgs/AtyaLibraries/projects/7)

## Repository layout

| Path | Contents |
|---|---|
| `src/Atya.Admin.AspNetCore` | Core runtime: `AddAtyaAdmin()` / `MapAtyaAdmin()`, Identity (schema `identity`), auth API |
| `src/Atya.Admin.SystemInfo` | Example module `system`: System page and `/api/admin/system/info` |
| `src/Atya.Admin.Users` | Module `users`: Users page and `/api/admin/users` (list, create, edit, disable, reset password) |
| `src/Atya.Admin.Access` | Module `access`: roles, the permission matrix and assigning roles to users (`/api/admin/access`) |
| `src/Atya.Admin.Settings` | Module `settings`: typed settings that modules declare, the Settings page, change history (`/api/admin/settings`). Owns the database schema `settings` |
| `src/Atya.Admin.Audit` | Module `audit`: the append-only audit log of every admin write, the Audit log API (`/api/admin/audit`) and retention. Owns the database schema `audit` |
| `src/Atya.Admin.Email` | Module `email`: sends admin emails over SMTP (MailKit) from a retrying background queue, keeps the delivery log, the Email page API (`/api/admin/email`) and retention. Owns the database schema `email` |
| `src/Atya.Admin.Ui` | Ships the built admin UI as static web assets under `/admin` |
| `frontend/admin` | Admin UI source: React + TypeScript + Vite, Arcline tokens |
| `samples/Atya.Admin.DemoHost` | Demo web app that uses the platform |
| `scripts` | `pack-local.ps1`, `migrations-sql.ps1`, `fresh-app-proof.ps1` (PowerShell 7) |
| `tests/Atya.Admin.Tests` | Integration tests (xUnit v3, real PostgreSQL via Testcontainers) |
| `tests/Atya.Admin.E2E` | Browser tests (Playwright, headless chromium) and axe accessibility checks |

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

## Install

For a new app, start from the template:

```powershell
dotnet new install Atya.Templates.Admin::0.1.0-preview.1
dotnet new atya-admin -n MyApp
```

The generated `README.md` says what to do next. The template's source is [Atya.Templates.Admin](https://github.com/AtyaLibraries/Atya.Templates.Admin). To add the packages yourself instead:

The eight packages are on [nuget.org](https://www.nuget.org/packages?q=Atya.Admin) as **prerelease** versions (`0.1.0-preview.1` is the first), so add `--prerelease` or pick the version:

```powershell
dotnet add package Atya.Admin.AspNetCore --prerelease   # the core, required
dotnet add package Atya.Admin.Ui --prerelease           # the admin UI under /admin
dotnet add package Atya.Admin.Users --prerelease        # and the modules you want:
dotnet add package Atya.Admin.Access --prerelease       #   Access, Settings, Audit, Email, SystemInfo
```

Use the **same version for every `Atya.Admin.*` package** in an app. The packages have symbol packages (`.snupkg`) with SourceLink, so you can step into their source in the debugger. Each package page lists its dependencies; the other Atya packages they use (`Atya.Data.Pagination`, `Atya.Errors.Validation`, `Atya.Web.HealthChecks`) come from nuget.org too. Until a version is released, or to try a change, build the packages into a local feed (see [Packages](#packages)). Changes are in the [changelog](CHANGELOG.md).

## Quick start for a new project

Create a new ASP.NET Core 10 web app and add the packages (all on one version; see [Install](#install)):

```powershell
dotnet new web -n MyApp
cd MyApp
dotnet add package Atya.Admin.AspNetCore --prerelease
dotnet add package Atya.Admin.Ui
dotnet add package Atya.Admin.Users
dotnet add package Atya.Admin.Access
dotnet add package Atya.Admin.Settings
dotnet add package Atya.Admin.Audit
dotnet add package Atya.Admin.Email
dotnet add package Atya.Admin.SystemInfo
```

Replace `Program.cs`:

<!-- quick-start -->
```csharp
using Atya.Admin;
using Atya.Admin.Access;
using Atya.Admin.Audit;
using Atya.Admin.Authorization;
using Atya.Admin.Email;
using Atya.Admin.Modules;
using Atya.Admin.Settings;
using Atya.Admin.SystemInfo;
using Atya.Admin.Users;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddAtyaAdmin(admin => admin
    .AddModule<SystemInfoModule>()
    .AddModule<UsersModule>()
    .AddModule<AccessModule>()
    .AddModule<SettingsModule>()
    .AddModule<AuditModule>()
    .AddModule<EmailModule>()
    .AddModule<NotesModule>());

WebApplication app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapAtyaAdmin();

await app.RunAtyaAdminAsync(); // runs the app, or a command such as "atya-admin sql"

// A module of your own, with a page declared in C# (see "Declaring pages"). No Node.js needed.
public sealed class NotesModule : IAdminModule
{
    public AdminModuleDescriptor Descriptor { get; } = new("notes", "Notes");

    public void ConfigureServices(IServiceCollection services) { }

    public void Contribute(IAdminContributions contributions)
    {
        contributions.Permission(new PermissionDefinition("notes.read", "View notes"));
        contributions.Navigation(new NavigationItem("notes.list", "Notes", "/notes", Group: "My app", Permission: "notes.read"));
        contributions.Page(AdminPage.List<Note>("notes.list", "/notes", "Notes", "notes.read")
            .From("/")
            .Column(n => n.Title, "Title", sortable: false)
            .Column(n => n.CreatedOn, "Created", sortable: false));
    }

    // GET /api/admin/notes: a declared list reads this page shape.
    public void MapEndpoints(RouteGroupBuilder group) =>
        group.MapGet("/", (AdminListQuery list) =>
        {
            Note[] notes = [new("Hello from my module", new DateOnly(2026, 1, 1))];
            return AdminPagedResult.Create(notes.AsQueryable().ApplyPage(list).ToList(), list, notes.Length);
        }).RequirePermission("notes.read");
}

public sealed record Note(string Title, DateOnly CreatedOn);
```

Store the secrets (never in `appsettings.json`):

```powershell
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:Admin" "Host=localhost;Port=5432;Database=myapp;Username=...;Password=..."
dotnet user-secrets set "Admin:Bootstrap:Email" "admin@example.com"
dotnet user-secrets set "Admin:Bootstrap:Password" "<at least 12 characters>"
```

First run: `dotnet run`, then open `/admin/` and sign in with the bootstrap admin. In Development the migrations create the `identity`, `settings`, `audit` and `email` schemas; the first administrator is created because the user table is empty. Outside Development the app does not migrate: write the SQL with `dotnet run -- atya-admin sql --output ./sql` and see [Production](#production).

`scripts/fresh-app-proof.ps1` runs exactly this snippet in a brand-new app on every CI build, so it cannot drift.

### Packages

Eight packages (on nuget.org, see [Install](#install)): `Atya.Admin.AspNetCore` (core), `.Ui` (the built admin UI as static web assets under `/admin`), `.Users`, `.Access`, `.Settings`, `.Audit`, `.Email`, `.SystemInfo`. To build them yourself into a local feed:

```powershell
pwsh scripts/pack-local.ps1            # version 0.0.0-local.<timestamp>
pwsh scripts/pack-local.ps1 -Version 3 # version 0.0.0-local.3
```

NuGet keeps every package it has restored in its cache, so packing the **same version again changes nothing** in an app that already restored it. Pack a new version (the default is a new timestamp), or delete the `atya.admin.*` folders from the cache (`dotnet nuget locals global-packages --list` shows where it is).

Packages land in `artifacts/packages`; add that folder as a NuGet source (`dotnet nuget add source <path> -n atya-local`). The UI ships inside `Atya.Admin.Ui`. The packages are MIT-licensed (see [LICENSE](LICENSE)); the bundled fonts are under the SIL Open Font License (see `src/Atya.Admin.Ui/THIRD-PARTY-NOTICES.md`).

### Releasing

Maintainers only. A release is **one run of the central publisher per package** (`AtyaLibraries/publisher`, `publish.yml`): it builds the package from a tag of this repository, checks it and pushes it to nuget.org. **Starting a run publishes**: the `production` environment has no approval step, and a published version cannot be replaced. Pushing a tag publishes nothing. The publisher only accepts packages its policy lists, from a public repository.

1. `main` is green (CI includes `release-pack`, which builds all eight packages like the publisher and checks them). The version is the default in `src/Directory.Build.props` (`Version`): change it only to start a new release, in a pull request, and update `CHANGELOG.md`. All eight packages share it.
2. Rehearse locally, from a clean clone of what is committed (about 30 seconds each; `Atya.Admin.Ui` builds the UI with npm, so Node 24 is needed):

   ```powershell
   pwsh scripts/publisher-dry-run.ps1 -Package Atya.Admin.Ui
   ```

3. Tag the `main` commit, once per package, as `<PackageId>/v<SemVer>` (annotated, never move or delete a release tag), and push the tags:

   ```powershell
   git tag -a Atya.Admin.AspNetCore/v0.1.0-preview.1 -m "Atya.Admin.AspNetCore 0.1.0-preview.1" <commit>
   git push origin Atya.Admin.AspNetCore/v0.1.0-preview.1
   ```

4. Publish **in dependency order**, waiting for each run to succeed and the version to show on nuget.org before starting the next: `AspNetCore`, `Ui`, `Users`, `Access`, `Settings`, `Audit`, `Email`, `SystemInfo`. The solution and project paths are the package project itself; the root `global.json` is used:

   ```powershell
   gh workflow run publish.yml --repo AtyaLibraries/publisher `
     -f repository=AtyaLibraries/Atya.Admin -f ref=Atya.Admin.AspNetCore/v0.1.0-preview.1 `
     -f solution=src/Atya.Admin.AspNetCore/Atya.Admin.AspNetCore.csproj -f package_project=src/Atya.Admin.AspNetCore/Atya.Admin.AspNetCore.csproj
   ```

   For the other packages replace the package id in the `ref` and in both paths (`src/<PackageId>/<PackageId>.csproj`). The `Atya.Admin.Ui` build runs `npm ci` and `npm run build` itself when `wwwroot` is missing; the publisher job has Node.

| Order | Package | `solution` and `package_project` |
|---|---|---|
| 1 | `Atya.Admin.AspNetCore` | `src/Atya.Admin.AspNetCore/Atya.Admin.AspNetCore.csproj` |
| 2 | `Atya.Admin.Ui` | `src/Atya.Admin.Ui/Atya.Admin.Ui.csproj` |
| 3 | `Atya.Admin.Users` | `src/Atya.Admin.Users/Atya.Admin.Users.csproj` |
| 4 | `Atya.Admin.Access` | `src/Atya.Admin.Access/Atya.Admin.Access.csproj` |
| 5 | `Atya.Admin.Settings` | `src/Atya.Admin.Settings/Atya.Admin.Settings.csproj` |
| 6 | `Atya.Admin.Audit` | `src/Atya.Admin.Audit/Atya.Admin.Audit.csproj` |
| 7 | `Atya.Admin.Email` | `src/Atya.Admin.Email/Atya.Admin.Email.csproj` |
| 8 | `Atya.Admin.SystemInfo` | `src/Atya.Admin.SystemInfo/Atya.Admin.SystemInfo.csproj` |

`global_json` stays at its default (`global.json`). Recovery is forward only: never reuse or delete a published version or tag; fix the cause and release the next version.

How the publisher's build is matched: it restores the project in locked mode (so each `src/*` project keeps a committed `packages.lock.json`; commit the updated lock file with any dependency change, CI checks it), builds `Release` with `-p:Version=<tag version>`, packs without rebuilding, and needs a `.snupkg` whose portable PDB has SourceLink to the exact commit (the SDK's built-in SourceLink plus `ContinuousIntegrationBuild` on CI). The publisher also produces the SBOM; the dry run does not.

## Production

The full guide, with a checklist, containers, reverse proxies, several servers, the database and every option, is **[docs/deployment.md](docs/deployment.md)**. The essentials:

- **HTTPS**, and set `Admin:PublicBaseUrl` so links in emails cannot be redirected by a forged `Host` header.
- **Database scripts.** Migrations are off outside Development. The app writes its own scripts: `dotnet MyApp.dll atya-admin sql --output ./sql` (no database needed). Apply `identity.sql` first, then the others. While a schema is behind, `/health/ready` reports Unhealthy and names it.
- **Encryption keys** are kept in PostgreSQL, so sessions and emailed links survive redeploys and work on every server. Encrypt them with a certificate (`Admin:DataProtection`).
- **Behind a proxy**, configure `Admin:ForwardedHeaders`, or the sign-in limit, the audit log and sessions see the proxy's IP address.
- **First administrator.** `Admin:Bootstrap:Email` and `Password` are for the first start only; remove the password afterwards. Require two-factor for super-admins.
- **Secrets** (connection string, passwords) go in environment variables or a secret store, never in `appsettings.json`.

New options:

| Option | Default | Meaning |
|---|---|---|
| `Admin:DataProtection:PersistKeysToDatabase` | `true` | `false`: the host configures Data Protection itself |
| `Admin:DataProtection:ApplicationName` | `Atya.Admin` | The same on every server of one app, different between apps on one database |
| `Admin:DataProtection:CertificatePath`, `CertificatePassword` | none | PFX file whose certificate encrypts the keys |
| `Admin:DataProtection:CertificateThumbprint` | none | The same, from the certificate store |
| `Admin:ForwardedHeaders:Enabled` | `false` | Read `X-Forwarded-For` and `X-Forwarded-Proto` |
| `Admin:ForwardedHeaders:KnownProxies`, `KnownNetworks` | empty | Trusted proxy addresses and CIDR networks |
| `Admin:ForwardedHeaders:ForwardLimit` | `1` | Proxy hops accepted |
| `Admin:ForwardedHeaders:TrustAllProxies` | `false` | Trust any sender (only when the app cannot be reached around the proxy) |

**Configuration warnings** are logged once, make the `admin-configuration` health check Degraded (still HTTP 200) and are listed on the System page:

| Code | Warning |
|---|---|
| ADMW001 | Production: keys in the database without a certificate |
| ADMW002 | Production: Email module installed without `Admin:PublicBaseUrl` |
| ADMW003 | `Admin:Bootstrap:Password` is still configured and users exist |
| ADMW004 | Production: two-factor not required for super-admins |
| ADMW005 | Production: migrations applied at startup |
| ADMW006 | A request carried `X-Forwarded-For` while forwarded headers are off |
| ADMW007 | Production: a request came over plain HTTP |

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

For a module with its own tables see [Module databases](#module-databases); for its lists, users and links see [List endpoints](#list-endpoints), [Users](#users) and [Links to admin pages](#links-to-admin-pages).

UI side: most pages need no frontend code, see [Declaring pages](#declaring-pages). A page that needs its own React component lives in this repository: add `frontend/admin/src/modules/orders/index.ts` with `defineAdminModule({ id: "orders", routes: [{ path: "/orders", component: OrdersPage }] })` and list it in `src/modules/registry.ts`. The page is shown only when the server reports the module.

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
| ADM0011 | A setting key is malformed, does not start with its module id, or looks like a secret |
| ADM0012 | A setting is declared twice |
| ADM0013 | A setting definition is invalid (bad default, Choice without options, Min above Max, undeclared permission) |
| ADM0014 | A state-changing admin endpoint (anything but GET/HEAD/OPTIONS) has no `.Audited(...)` action |
| ADM0015 | An email template is invalid: malformed key or one that does not start with its module id (`admin.` for the platform), key declared twice, a `{{placeholder}}` used but not declared, or declared but never used |
| ADM0016 | A profile field key is malformed, does not start with its module id, or looks like a secret |
| ADM0017 | A profile field is declared twice |
| ADM0018 | A profile field definition is invalid (empty label, Min/Max/MaxLength/Options on the wrong type or out of range, undefined `EditableBy`) |
| ADM0019 | Profile fields are declared but the Users module is not added |
| ADM0020 | A page id is malformed or does not start with its module id, or a page id or route is declared twice |
| ADM0021 | A page definition is invalid (see [Declaring pages](#declaring-pages)) |
| ADM0022 | A page uses an endpoint its module does not map with that HTTP method |
| ADM0023 | The Data Protection certificate cannot be used (path and thumbprint both set, not found, wrong password, no private key) |
| ADM0024 | `Admin:ForwardedHeaders:Enabled` without a trusted proxy, or a malformed proxy address or network |
| ADM0025 | A navigation item uses an unknown icon name (see [Navigation icons](#navigation-icons)) |

## Declaring pages

A module can declare **list**, **detail** and **form** pages in `Contribute`. The admin UI draws them with its own components, so an app that only installs the packages gets pages without Node.js, and no module code runs in the browser. The endpoints are ordinary module endpoints with `RequirePermission` and, for writes, `.Audited(...)`.

```csharp
contributions.Page(AdminPage.List<OrderRow>("orders.list", "/orders", "Orders", "orders.read")
    .From("/")                                          // GET /api/admin/orders, paged
    .Column(o => o.Number, "Order", ValueFormat.Template("ORD-{number}"))
    .Column(o => o.Total, "Total", ValueFormat.Money("EUR"))
    .Column(o => o.Status, "Status",
        ValueFormat.Badge(("open", "Open", Tone.Info), ("paid", "Paid", Tone.Success)), sortable: false)
    .Search("Search orders")
    .Filter(o => o.Status, "Status", [("open", "Open"), ("paid", "Paid"), ("cancelled", "Cancelled")])
    .DefaultSort(o => o.Number)
    .RowLink("/orders/{id}")
    .Create("New order", "/orders/new", "orders.write"));

contributions.Page(AdminPage.Detail<OrderDetails>("orders.detail", "/orders/{id}", "Order {number}", "orders.read")
    .From("/{id}")
    .Field(o => o.Customer, "Customer")
    .Action("Cancel order", HttpMethod.Post, "/{id}/cancel", "orders.write",
        confirm: "Cancel this order?", dangerous: true, visibleWhen: o => o.CanCancel)
    .Link("Add note", "/orders/{id}/notes/new", "orders.write")          // opens another page
    .Edit("/orders/{id}/edit", "orders.write")
    .Section("Lines", ListSection.Of<OrderLine>()
        .From("/{id}/lines")
        .Column(l => l.Product, "Product")
        .Create("New line", "/orders/{id}/lines/new", "orders.write")));

contributions.Page(AdminPage.Form<OrderInput>("orders.edit", "/orders/{id}/edit", "Edit order", "orders.write")
    .Load("/{id}")
    .Submit(HttpMethod.Put, "/{id}")                    // or POST
    .Field(o => o.Customer, "Customer", maxLength: 200)
    .Field(o => o.Total, "Total", min: 0, currency: "EUR")
    .Field(o => o.AssigneeId, "Assignee", input: FormInput.User(permission: "orders.write"))   // Guid or Guid?
    .AfterSave("/orders/{id}"));
```

The demo module `products` in `samples/Atya.Admin.DemoHost` shows all of it.

- **Keys** are chosen with expressions and are the JSON name of the property (camelCase, or `[JsonPropertyName]`). Nested properties are not allowed.
- **Columns** are sortable by default; pass `sortable: false` when the endpoint cannot sort by one.
- **Endpoints** are relative to the module's API group (`"/"`, `"/{id}"`). **Routes** are UI routes. The first segments `account`, `login`, `forgot-password`, `reset-password`, `accept-invite`, `confirm-email`, `users`, `roles`, `settings`, `audit`, `email`, `system`, `security-report` and the route `/` belong to the platform.
- **Placeholders** `{name}` in a page route are route parameters. In endpoints they must be route parameters (a section may also use fields of the parent object). In row links, `Link` formats, the detail title, edit and after-action routes they resolve from route parameters, then from the fields of the row or object; in `AfterSave` also from the JSON response (so at startup only the syntax of an `AfterSave` route is checked). Values are URL-encoded and never treated as HTML.
- **Formats:** `Text`, `Number(decimals)`, `Money("EUR")`, `Date`, `DateTime`, `YesNo`, `Badge((value, Tone)...)` or `Badge((value, label, Tone)...)`, `Link(route)`, `User(labelExpr)` (a user id linked to the user page) and `Template("HD-{number}")`. Without a format the property type decides.
- **Labels:** filter and field `options:` take plain values (`["open", "paid"]`), value and label pairs (`[("open", "Open")]`), or `Choices.Of(...)` for a list you already have. With `Badge` pairs, the label is what users see in cells, detail fields, filters and forms; the value is what is sent and stored.
- **Templates:** placeholders name route parameters or properties of the row or object and are checked at startup. The column still sorts by its own property.
- **Line breaks:** detail fields of text keep them.
- **Visibility:** `visibleWhen:` on `Action` and `Link` names a `bool` property of the object; the button shows only while it is `true` (the permission is still needed). Hiding a button protects nothing: the endpoint must check the rule itself.
- **Links and section create:** `Link` adds a button that opens a UI route. A section's `Create` adds a "new" button whose route placeholders come from route parameters and the parent object.
- **Form inputs** follow the property type: `string` is text (`multiline: true` for a long box), integers and decimals are numbers (money with `currency:`), `DateOnly` is a date, `bool` is yes/no, anything with `options:` is a choice, and a `Guid` with `input: FormInput.User()` is a user picker. A field is required by default when its property is a non-nullable value or reference type (by the nullable annotations, so `string` is and `string?` is not) and is never required by default for `bool`; an explicit `required:` always wins. `currency:` works on numeric properties only and takes three letters (ADM0021 otherwise).
- **User picker:** it searches `GET /api/admin/users/lookup?search=&permission=&take=`, which returns `[{ id, displayName, email }]` of enabled users (`?id={guid}` returns the stored user, also a disabled one); `permission:` offers only users who hold that declared permission. The server must still validate the id it receives.
- **Default values:** `defaultValue:` sets the starting value of a new form (one without `Load`; a form that loads its values ignores it). It must fit the property and, for a choice, be one of its options. User pickers take none.
- **Manifest:** `GET /api/admin/manifest` lists every declared page under `pages`. An action that reloads has `after: { "kind": "reload" }` with no `route`, and a section's list has no `create`.

### Data contract

| Page | Request | Answer |
|---|---|---|
| List | `GET endpoint?page=&pageSize=&search=&sort={key}&dir=asc\|desc&{filterKey}=`; a date range sends `{key}From` and `{key}To` as `yyyy-MM-dd`, yes/no sends `true`/`false` | `{ items, pageNumber, pageSize, totalCount, totalPages }` |
| Detail | `GET endpoint` | one object; `404` shows "Not found" |
| User picker | `GET users/lookup?search=&permission=&take=`; `GET users/lookup?id={guid}` to show the stored user | `[{ id, displayName, email }]` |
| Form | optional `GET` to load; `POST`/`PUT` the fields as JSON (dates `yyyy-MM-dd`, empty optional fields `null`) | `2xx` opens `AfterSave`; `400` with `errors` marks the fields; `409`/`403` show an alert |
| Action | the method, without a body | `2xx` reloads or follows `after`; errors show `detail` |

### Startup checks

Mistakes stop the app at startup: **ADM0020** (page id not `{moduleId}.{name}` in lowercase kebab segments, or a duplicate id or route), **ADM0021** (invalid or reserved route, undeclared permission, empty title or label, a list without columns or a form without fields, a format that does not fit the property type, a choice without options or labels, an unresolvable placeholder, a default value that does not fit, a user input on a property that is not a `Guid`, `Money` without a three-letter currency) and **ADM0022** (a page calls an endpoint its own module does not map with that method; `{id}` matches `{id:guid}`).

### Navigation icons

`NavigationItem.Icon` takes one of these names: `blocks`, `chart-column`, `file-text`, `house`, `key-round`, `layout-dashboard`, `mail`, `package`, `scroll-text`, `server`, `settings`, `shield`, `shield-alert`, `shopping-cart`, `ticket`, `users`. Any other name stops the app at startup (ADM0025); leave `Icon` unset for the default.

## Permissions

- Modules declare permissions (`{moduleId}.{resource}.{action}`); the platform adds `admin.access`, required for everything except signing in and out.
- Grants are Identity role claims (`atya.permission`) — no extra tables. The built-in role `super-admin` holds every permission, including ones added later.
- The bootstrap admin is created as `super-admin`. On an existing install where nobody holds `super-admin`, startup grants it to the earliest-created user.
- `users.advanced` (dangerous) unlocks account internals: every `AspNetUsers` column (never the password hash or security stamp) and user claims; user claims never grant admin permissions.
- Managing users is bounded by permissions: you can only change (edit, disable, reset password, delete, ...) users whose permissions you all hold; only a super-admin can manage a super-admin.
- `users.delete` (dangerous) deletes users permanently; you cannot delete yourself or the last enabled super-admin.
- `users.security.read` (dangerous) opens the **Security report** (`/security-report`, navigation item `users.security`): `GET /api/admin/users/security-report` returns the counts of admins without two-factor, unused accounts, locked accounts and unused roles, and `GET /api/admin/users/security-report/{section}` (`admins-without-two-factor`, `unused-accounts`, `locked-accounts`, `unused-roles`) pages the rows behind each count (`page`, `pageSize` up to 100). An admin is an enabled user who is a super-admin or holds a role granting `admin.access`; "without two-factor" means no authenticator app and no passkey. The setting `users.security.unused-days` (default 90, 7-3650) decides when an account counts as unused. The same numbers feed the Home dashboard. `GET /api/admin/users/summary` (`users.read`) returns `total`, `enabled`, `disabled` and `pendingInvitations`, which add up to `total`.
- Roles are managed by the `access` module (`access.roles.read`, `.write`, `.assign`; the last two are dangerous). Permissions come only through roles, never through user claims.
- Anti-escalation: you can only grant or remove permissions you hold, rename or delete roles whose permissions you all hold, and assign or remove roles whose permissions you all hold (`super-admin` only by a super-admin). Only changed items are checked.
- `super-admin` is read-only (no rename, delete or permission edits). You cannot change your own roles, the last enabled super-admin cannot lose the role, and a role edit that would leave you without `admin.access` is refused. Only declared permissions can be granted; stale claims are shown as unknown and dropped on save.
- The server checks every request; the UI only hides what you can't use (`useCan`, `<Can>`, route `permission`).

### Checking a permission in a handler

`RequirePermission` guards a whole endpoint. When only part of what a handler does needs a permission, ask `IAdminPermissionService.HasAsync` about the signed-in user. To check **another** user, use [`IAdminUsers`](#users):

```csharp
group.MapPost("/{id:int}/assign", async (int id, Guid userId, ClaimsPrincipal principal,
    IAdminPermissionService permissions, IAdminUsers users, CancellationToken cancellationToken) =>
{
    // Anyone who can open the endpoint may take an order; giving it to someone else needs more.
    if (userId != users.CurrentUserId && !await permissions.HasAsync(principal, "orders.manage"))
    {
        return Results.Forbid();
    }

    if (await users.FindByIdAsync(userId, cancellationToken) is not { IsDisabled: false }
        || !await users.HasPermissionAsync(userId, "orders.work", cancellationToken))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["userId"] = ["This user cannot take orders."] });
    }

    // ... assign the order
    return Results.NoContent();
}).RequirePermission("orders.write").Audited("orders.assign");
```

Both `IAdminPermissionService` (`Atya.Admin.Authorization`) and `IAdminUsers` (`Atya.Admin.Identity`) are scoped services; `.Audited` is in `Atya.Admin.Audit`. A super-admin holds every permission, except while `Admin:Security:RequireTwoFactorForSuperAdmins` is on and they have no second factor.

## Settings

Settings are typed values that modules declare and administrators change on the Settings page (module `settings`), with history. Register `SettingsModule` to use them; without it `IAdminSettings` returns the declared defaults.

```csharp
// in Contribute()
contributions.Setting(new SettingDefinition(
    "orders.checkout.max-items", "Maximum items per order", SettingType.Integer, 50L,
    Description: "Orders with more items are refused.", Group: "Checkout", Min: 1, Max: 500));

// anywhere: inject IAdminSettings (singleton, cached)
int max = await settings.GetAsync<int>("orders.checkout.max-items", cancellationToken);
```

- Key: `{moduleId}.{group}.{name}` in lowercase dot/kebab segments. Types: `String`, `Text`, `Integer` (default is a `long`), `Boolean`, `Choice` (needs `Options`). `Permission` adds a permission needed to change the setting on top of `settings.write`.
- The default must pass the setting's own validation; mistakes fail at startup (ADM0011-ADM0013).
- **No secrets.** Values are stored unencrypted and shown to administrators; keys containing `password`, `secret`, `token`, `apikey`, `connectionstring` or `private-key` are refused. Keep secrets in configuration, user secrets or a vault.
- Saves use optimistic concurrency (`version`), and every save or reset writes a history row in the same transaction. Saving the current value changes nothing.
- Values of settings that are no longer declared stay in the table and are ignored.
- Stored values are cached in memory. A write drops that server's cache at once; with several servers, the others read the values again within `Admin:CacheRefreshSeconds` (default 30; `0` turns the cache off). Email template customisations are cached the same way.

### Changing a setting through the API

```http
GET  /api/admin/settings/orders.checkout.max-items          (settings.read)
PUT  /api/admin/settings/orders.checkout.max-items          (settings.write, header X-Atya-Admin: 1)
     { "value": 100, "version": 0 }
POST /api/admin/settings/orders.checkout.max-items/reset    (settings.write, header X-Atya-Admin: 1)
     { "version": 1 }
```

Always send the `version` you read. A setting that was never saved (and one that was reset) has `version` **0**. A missing version is refused with `400`, an old one with `409`: read the setting again. Every answer to a save or reset is the setting with its new `version`.

## Profile fields

An app adds its own user fields (department, time zone, ...) by declaring them in a module. The Users module stores the values (schema `profile`), validates them and shows them on the user page, on My account and in the Users list. Every change is audited (`users.profile.update`, `users.profile.self-update`) with old and new values.

```csharp
public void Contribute(IAdminContributions contributions)
{
    contributions.ProfileField(new ProfileFieldDefinition(
        "orders.department", "Department", ProfileFieldType.Choice,
        Options: ["Engineering", "Sales"], ShowInList: true, EditableBy: ProfileFieldEditors.Admin));
}
```

- Key: `{moduleId}.{name}` in lowercase dot/kebab segments. Types: `Text` (`MaxLength` 1-2000, default 200), `Number` (`Min`/`Max`), `Date`, `Boolean`, `Choice` (1-100 distinct `Options`).
- `EditableBy`: `Admin` (users with `users.write`), `User` (My account) or `AdminAndUser`. `ShowInList` adds a column and a filter to the Users list.
- No secrets: values are stored unencrypted and written to the audit log; keys with secret words are refused.
- Mistakes fail at startup (ADM0016-ADM0019); the Users module must be added.

## Audit

Every state-changing admin endpoint must say what it does, so it ends up in the audit log: `.Audited("orders.cancel")` next to `RequirePermission` (lowercase dotted name, first segment = module id; `auth.` and `account.` are for the platform's own endpoints). A write endpoint without it fails startup with ADM0014.

```csharp
group.MapPost("/{id:guid}/cancel", CancelAsync).RequirePermission("orders.write").Audited("orders.cancel");

// in the handler: inject IAdminAuditContext (scoped) and say what you acted on
audit.Target("order", order.Id.ToString(), order.Number);
audit.Change("status", "open", "cancelled");
audit.Note("Cancelled at the customer's request");
```

- After the endpoint runs, the platform records one entry whatever the result: action, module, `succeeded` (2xx) or `failed`, status code, who (signed-in user id and email), IP (the connection's remote address; forwarded headers only if the host configured them), user agent (max 512 characters), trace id, and the target, changes and note from `IAdminAuditContext`. Requests rejected before the endpoint runs (401, 403, missing `X-Atya-Admin`) are not recorded.
- **Never recorded:** request or response bodies, passwords, tokens, security stamps, password hashes. Only what a handler puts in the context, so never pass secrets to `Change` or `Note` (a password reset records only a note). Keep values small.
- Writing an entry never fails the request; a failure is logged at Error level.
- Without the Audit module `IAdminAuditLog` discards entries. Register `AuditModule` (permission `audit.read`) to keep them in `audit.audit_entries`. The log is append-only: there is no API to change or delete entries.
- **Retention:** the setting `audit.retention.days` (default 365, 7-3650) controls how long entries are kept; a hosted service deletes older entries once a day, the first time shortly after startup.
- **Sign-in numbers:** `GET /api/admin/audit/sign-ins?days=14&timeZone=Europe/Berlin` (`audit.read`) counts sign-ins and failed sign-ins per calendar day in an IANA time zone (`days` 1-30, default 14; default zone `UTC`; days older than the retention setting are left out) and lists the five most failed attempted emails. A sign-in is a succeeded `auth.login`, `auth.login.two-factor`, `auth.login.passkey` or `auth.invitation.accept` entry with an actor id, so the password step of a two-factor sign-in does not count; a failed sign-in is a 401 of the first three. It feeds the Home dashboard and is aggregated in PostgreSQL.

## Email

Register `EmailModule` (after `SettingsModule` and `AuditModule`) to send email. Without it `IAdminEmailSender` is a no-op that logs a warning, so features that send email (invitations, password reset) still work in code but deliver nothing. The module owns the PostgreSQL schema `email` (delivery log, template customisations and their history, previews) and adds the **Email** page (permissions `email.read` and, for test emails, the dangerous `email.write`).

### Configuration

The SMTP connection is configuration, never a setting (settings are stored unencrypted and shown to administrators). Keep it in user secrets, environment variables or a vault:

```powershell
dotnet user-secrets set "Admin:Email:Smtp:Host" "smtp.example.com"
dotnet user-secrets set "Admin:Email:Smtp:Port" "587"
dotnet user-secrets set "Admin:Email:Smtp:UserName" "<user>"
dotnet user-secrets set "Admin:Email:Smtp:Password" "<password>"
```

| Key | Meaning |
|---|---|
| `Admin:Email:Smtp:Host` | SMTP server. **Without a host email is not configured**: nothing is sent and every email is logged as `skipped` |
| `Admin:Email:Smtp:Port` | Default `587` |
| `Admin:Email:Smtp:Security` | `StartTls` (default), `SslOnConnect` or `None` (only for a trusted relay or a test server) |
| `Admin:Email:Smtp:UserName` / `Password` | Optional; without a user name the client does not authenticate |

Transport: [MailKit](https://github.com/jstedfast/MailKit) (MIT). The Email page shows the host, never the credentials.

### Settings

Declared by the module, edited on the Settings page:

| Key | Default | Meaning |
|---|---|---|
| `email.sender.address` | `no-reply@localhost` | From address (required) |
| `email.sender.name` | `Atya Admin` | From name |
| `email.branding.product-name` | `Atya Admin` | `{{productName}}` in every template |
| `email.delivery.enabled` | on | Off: emails are logged as `skipped` and not sent |
| `email.log.retention-days` | 30 (1-3650) | The delivery log is cleaned once a day |
| `email.alerts.new-sign-in`, `email.alerts.passkeys` | on | Switches for the platform's security alert emails (password, two-factor and account-disabled alerts are always on) |

### Templates

A module declares its emails in `Contribute` and sends them by key. Placeholders are `{{name}}`; values are HTML-encoded in the HTML body and used as they are in the subject and the plain text. Every template also gets `{{productName}}` and `{{recipientName}}` without declaring them. A template whose placeholders do not match fails startup (ADM0015).

```csharp
// in Contribute()
contributions.EmailTemplate(new EmailTemplateDefinition(
    "orders.shipped", "Order shipped", "Your order {{number}} has shipped",
    Html: "<p>Hi {{recipientName}}, order {{number}} is on its way. <a href=\"{{link}}\">Track it</a></p>",
    Text: "Hi {{recipientName}}, order {{number}} is on its way: {{link}}",
    Placeholders: ["number", "link"]));

// anywhere: inject IAdminEmailSender (singleton)
await email.SendAsync(new AdminEmail("orders.shipped", customer.Email, customer.Name,
    new Dictionary<string, string> { ["number"] = order.Number, ["link"] = trackingUrl }), cancellationToken);
```

- `SendAsync` checks the template and the values (an unknown template or a missing value throws `ArgumentException` naming the template and placeholder, never a value), writes a delivery row and queues the message. It never waits for SMTP and never throws for delivery problems. A background worker renders and sends: up to 3 attempts (waiting 1 s, then 5 s), then the row is `sent` or `failed`.
- `IAdminEmailSender.IsEnabled` is true when an SMTP host is configured. The `email.delivery.enabled` setting is separate (the Email page's status card shows both).
- **One-time links and codes** live only in `AdminEmail.Values` (in memory) and the delivered message. They are never logged, audited, stored in the delivery log or returned by an API; the error text kept in the log has every value removed.
- The queue is in memory, so a server that stops loses its queued messages. Several servers can share one database: each delivery row names the server that holds the message, that server renews a heartbeat on its `queued` rows every 30 seconds, and every server checks at startup and every minute for `queued` rows of **other** servers whose heartbeat is older than 2 minutes. Those become `failed` with "Interrupted by a restart.". So after a restart the lost rows are marked about 2 to 3 minutes later, and a row marked failed is never sent. Keep the servers' clocks synchronised (NTP): heartbeats are compared across servers.

### Delivery log

`GET /api/admin/email/deliveries` (permission `email.read`; `page`, `pageSize` up to 200, `status`, `template`, `search` on the address) lists newest first: id, template, address, `queued` / `sent` / `failed` / `skipped`, attempts, last error and times. `GET /status` and `GET /templates` feed the Email page. `POST /test` (`email.write`, audited as `email.test`) sends a test email to an address and answers `202` with the delivery id. Message content is never stored.

### Email templates

Administrators with `email.templates.write` (dangerous) can customise any declared template (subject, HTML, plain text) under `/api/admin/email/templates`; the declared template stays the default and **Reset** returns to it. Rendering uses the customisation when there is one. A customisation may use only the template's declared placeholders plus `productName` and `recipientName`, and must still contain every declared placeholder in the HTML or the plain text (so a reset link cannot be removed). HTML is checked, never rewritten: `<script>`, `<iframe>`, `<object>`, `<embed>`, `<form>`, `<input>`, `<button>`, `<base>`, `<meta http-equiv>`, `on*` attributes and `javascript:`, `vbscript:` or `data:` URLs (except `data:image/*` in `src`) are refused. Limits: subject 200 characters on one line, HTML 100,000, text 20,000. Every saved version is kept (`/{key}/versions`), saves use the optimistic `version`, and audit entries (`email.templates.update`, `.reset`, `.test`) name the changed parts and the version, never the HTML. `POST /{key}/preview` renders a draft with sample values and returns a `previewId` (stored in the database, so any server can serve it; valid 5 minutes, for the caller only, the newest 20 per user) for `GET /preview/{previewId}`, an HTML document served with its own restrictive headers (`default-src 'none'`, `sandbox`, same-origin framing) instead of the platform's; `POST /{key}/test` sends a draft to an address.

## Module databases

A module that stores data owns one PostgreSQL schema (the platform's own are `identity`, `settings`, `audit`, `email` and `profile`). One call, `services.AddAdminModuleDatabase<TContext>(schema)`, sets everything up; the module needs no database class. Here is a complete module.

The entity, the DbContext and the registration:

```csharp
using Atya.Admin;
using Atya.Admin.Authorization;
using Atya.Admin.Modules;
using Microsoft.EntityFrameworkCore;

public sealed class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class OrdersModule : IAdminModule
{
    public AdminModuleDescriptor Descriptor { get; } = new("orders", "Orders");

    public void ConfigureServices(IServiceCollection services) =>
        services.AddAdminModuleDatabase<OrdersDbContext>("orders");

    public void Contribute(IAdminContributions contributions) =>
        contributions.Permission(new PermissionDefinition("orders.read", "View orders"));

    public void MapEndpoints(RouteGroupBuilder group) { } // see "List endpoints"
}
```

`AddAdminModuleDatabase` gives the DbContext the platform's PostgreSQL connection, makes `orders` its default schema (no `HasDefaultSchema` needed) and keeps its migrations history in `orders.__ef_migrations_history`. It also has the platform apply the migrations at startup, report pending ones and include them in the SQL scripts. Two optional arguments: `configure` for more EF options, and `afterMigrate` to run code after the migrations (for example to add first rows).

Add EF Core's design package to the app, in the same version as the packages use (10.0.16), and the `dotnet ef` tool:

```powershell
dotnet add package Microsoft.EntityFrameworkCore.Design --version 10.0.16
dotnet new tool-manifest
dotnet tool install dotnet-ef --version 10.0.16
```

Create the first migration (and one after every model change):

```powershell
dotnet ef migrations add Initial --context OrdersDbContext
```

`--context` is needed because the platform's DbContexts are in the app too. No database, connection string or design-time factory is needed.

The schema is then created:

- **In Development**: at startup. `dotnet run` is enough.
- **In production**: from SQL. `dotnet MyApp.dll atya-admin sql --output ./sql` (or `dotnet run -- atya-admin sql --output ./sql`) writes `identity.sql`, `orders.sql` and one file for every other schema of the app, without connecting to a database. Apply them as in the [deployment guide](docs/deployment.md#applying-the-schema).

A module in a class library without its own app gives `dotnet ef` an `IDesignTimeDbContextFactory<OrdersDbContext>` that calls `AdminDatabase.ConfigureDesignTime(options, "orders")`. A module that stores its data some other way implements `IAdminModuleDatabase` itself and registers it as a singleton.

## List endpoints

A declared list page sends `?page=&pageSize=&search=&sort={key}&dir=asc|desc` and reads `{ items, pageNumber, pageSize, totalCount, totalPages }`. `AdminListQuery` and `AdminPagedResult<T>` are these two shapes. For the module above:

```csharp
// using Microsoft.AspNetCore.Http.HttpResults;
public void MapEndpoints(RouteGroupBuilder group) =>
    group.MapGet("/", async Task<Results<ValidationProblem, Ok<AdminPagedResult<Order>>>> (
        AdminListQuery list, OrdersDbContext db, CancellationToken cancellationToken) =>
    {
        if (list.Validate("customer", "createdAt") is { } problem) // 400 for another sort key or direction
        {
            return problem;
        }

        IQueryable<Order> query = db.Orders.AsNoTracking();
        if (list.SearchPattern is { } pattern) // "%text%" with %, _ and \ escaped
        {
            query = query.Where(o => EF.Functions.ILike(o.Customer, pattern, AdminSearch.EscapeCharacter));
        }

        query = list.Sort == "customer"
            ? (list.Descending ? query.OrderByDescending(o => o.Customer) : query.OrderBy(o => o.Customer))
            : (list.Descending ? query.OrderByDescending(o => o.CreatedAt) : query.OrderBy(o => o.CreatedAt));

        return TypedResults.Ok(await query.ToPagedResultAsync(list, cancellationToken));
    }).RequirePermission("orders.read");
```

- `AdminListQuery` never fails on the page: `page` is at least 1 and `pageSize` 1 to 100 (default 20).
- Order the query before `ToPagedResultAsync` (or `ApplyPage`, for your own query).
- `page.Map(row => ...)` turns rows into response records; `AdminPagedResult.Create(items, list, totalCount)` builds a page from rows you read yourself.
- A list's filters are ordinary query parameters of the handler.

## Users

Modules read users through `IAdminUsers` (`Atya.Admin.Identity`, scoped):

| Member | Use |
|---|---|
| `CurrentUserId` | The signed-in user of the request |
| `FindByIdAsync(id)`, `FindByEmailAsync(email)` | One user: `Id`, `DisplayName` (the email when there is no name), `Email`, `IsDisabled` |
| `GetDisplayNamesAsync(ids)` | Names of many ids in one query, for the rows of a list |
| `HasPermissionAsync(id, permission)` | Whether the user holds it through their roles (disabled or not) |
| `SearchAsync(search, take, permission, enabledOnly)` | For a picker: at most 50, by name or email, enabled users unless you say otherwise, optionally only holders of a permission |

The same search is an endpoint for the admin UI: `GET /api/admin/users/lookup?search=&permission=&take=` answers `[{ "id", "displayName", "email" }]` with enabled users only (`take` 20 by default, at most 50). `?id={userId}` answers that one user, or `[]`, also when disabled, so a form can show who is already chosen. It is part of the core, so it works without the Users module, and **every signed-in administrator may call it**: anyone with `admin.access` can see the names and addresses of the other users.

## Links to admin pages

`IAdminLinks` (singleton) builds the absolute URL of an admin UI page, for emails and other messages:

```csharp
string url = links.Page($"/orders/{order.Id}"); // https://admin.example.com/admin/orders/42
```

The address is `Admin:PublicBaseUrl`, otherwise the scheme and host of the current request, the same rule as the platform's own emails. Outside a request `Admin:PublicBaseUrl` must be set.

## Security

`AddAtyaAdmin` also wires the security pipeline (a startup filter puts it first), so a host only calls `MapAtyaAdmin()`.

- **Headers.** Responses under `/admin` and `/api/admin` carry a strict `Content-Security-Policy` (same-origin scripts, styles, fonts and connections; no framing; `data:` images only), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, a `Permissions-Policy` that turns off camera, microphone, geolocation and payment, and `Cross-Origin-Opener-Policy: same-origin`. API responses also send `Cache-Control: no-store`. The built UI has no inline scripts, styles or `data:` fonts, so the policy needs no exceptions.
- **CSRF.** The session cookie (`.AtyaAdmin.Session`) is `HttpOnly` and `SameSite=Strict`, and every state-changing API request must send `X-Atya-Admin: 1`. Browsers cannot add that header to a cross-site form post, so a forged request is refused with 400. A test calls every state-changing endpoint without the header to keep it that way.
- **Sign-in rate limit.** The sign-in endpoints (`POST /api/admin/auth/login`, `/auth/login/two-factor`, `/auth/passkey/request-options` and `/auth/passkey/login`, plus the anonymous email flows under *Account emails*) share one limit of 10 requests per minute per client IP; more get `429` with a `Retry-After` header. It works together with the per-account lockout (5 failures, 15 minutes). Behind a reverse proxy, configure `Admin:ForwardedHeaders` ([deployment guide](docs/deployment.md#reverse-proxy)) so the limit sees the real client IP, not the proxy's. Each server counts on its own.
- **Session timeouts.** A session ends after 30 idle minutes (sliding) and 12 hours after signing in, whatever the activity. "Keep me signed in" does not extend the 12 hours. When the server ends a session, the UI returns to the sign-in page with "Your session has ended. Sign in again."
- **Password rules.** At least 12 characters (no forced character classes). Passwords on the list of the 1,000 most common passwords (case-insensitive) are refused, and so are passwords containing the user's display name or the part of the email before the `@` (4 or more characters). The list is the top 1,000 of SecLists `Passwords/Common-Credentials/10k-most-common.txt` (<https://github.com/danielmiessler/SecLists>, MIT licence, Copyright (c) 2018 Daniel Miessler), embedded as `Identity/common-passwords.txt`.
- **Two-factor sign-in.** Every user can turn on an authenticator app (TOTP, 6 digits) under *My account*: scan the QR code or type the shared key, confirm with a code, and keep the ten one-time recovery codes. After the password, sign-in asks for a code or a recovery code (`POST /api/admin/auth/login/two-factor`); "Remember this browser" skips the second step on that browser until it is forgotten or the security stamp changes. Wrong codes count towards the account lockout. Turning two-factor on or off, or creating new recovery codes, ends every other session; turning it off and new recovery codes ask for the current password. An administrator with `users.advanced` can turn it off for a user who lost their device (`PUT /api/admin/users/{id}/account`, rule R10 applies). Codes and keys are never written to the audit log.
- **Passkeys.** Users can register passkeys (WebAuthn: platform authenticators, phones, security keys) under *My account* and then sign in with one instead of password and code. This uses the ASP.NET Core Identity passkey support (.NET 10): `SignInManager.MakePasskeyCreationOptionsAsync` / `PerformPasskeyAttestationAsync` to register, `MakePasskeyRequestOptionsAsync` / `PerformPasskeyAssertionAsync` to sign in, with user verification required, so a passkey sign-in counts as a full second factor. The relying party is the host the app is served from (browsers only accept passkeys on `https://` or `localhost`); set `Admin:Security:Passkeys:ServerName` to bind passkeys to a parent domain shared by several host names (changing it later invalidates existing passkeys). Users with `users.advanced` can list and remove another user's passkeys (rule R10 applies). Keep a second passkey, or two-factor sign-in, as a fallback.
- **Require two-factor for super-admins.** Set `Admin:Security:RequireTwoFactorForSuperAdmins` to `true` (**recommended in production**; default `false`). A `super-admin` who has neither two-factor sign-in nor a passkey then holds no permissions: every module API and the manifest answer `403`, `GET /api/admin/auth/me` reports `twoFactorSetupRequired: true`, and only `/auth/*` and `/account/*` keep working so they can set it up. Make sure the bootstrap admin sets up two-factor or a passkey right after the first sign-in.
- **HTTPS and HSTS** are the host's job: use `UseHttpsRedirection()` and `UseHsts()` (or terminate TLS at the proxy). The cookie is `Secure` when the request is HTTPS.

```json
{
  "Admin": {
    "Security": {
      "IdleTimeoutMinutes": 30,
      "AbsoluteSessionHours": 12,
      "LoginRateLimit": { "PermitLimit": 10, "WindowSeconds": 60 },
      "RequireTwoFactorForSuperAdmins": true,
      "Passkeys": { "ServerName": null },
      "InvitationLifetimeHours": 72,
      "PasswordResetLifetimeMinutes": 60,
      "EmailConfirmationLifetimeHours": 24,
      "RequireConfirmedEmail": false
    },
    "PublicBaseUrl": "https://admin.example.com"
  }
}
```

## Account emails

Invitations, password reset, email verification and security alerts are sent through `IAdminEmailSender`. Without the Email module the default sender delivers nothing (and logs a warning), so every flow still works for the API but nobody receives the links; add the Email module and configure `Admin:Email:Smtp` to deliver them. Links and codes live only in the email itself: they are never logged, audited, stored or returned by an API.

- **Links.** Absolute, under `/admin/...`: `accept-invite`, `reset-password` and `confirm-email`, each with `?user={id}&token={token}`. The base is `Admin:PublicBaseUrl` (an absolute http(s) URL, validated at startup), or else the scheme and host of the request. **Set `Admin:PublicBaseUrl` in production**, otherwise a forged `Host` header on "forgot password" could point the link at another site.
- **Lifetimes.** `Admin:Security:InvitationLifetimeHours` (72), `PasswordResetLifetimeMinutes` (60) and `EmailConfirmationLifetimeHours` (24). Each kind of link has its own token provider, bound to the user's security stamp and (for verification) the email address, so a link works once and stops working when the password changes or the address is edited.
- **Invitations.** With `users.write`, *Invite user* (`POST /api/admin/users/invite`) creates a user without a password and emails a link (template `admin.invitation`); the user chooses a password on the accept page, which also confirms the email address and signs them in. Roles can be given when inviting only with `access.roles.assign` and rule R4 (only roles whose permissions you all hold); without the Access module `roleIds` must be empty. *Resend* issues a new link and ends the old one; *Revoke* deletes a user who has not accepted yet. Rule R10 applies to both. Invited users appear with `isInvited` and `invitedAt` in the Users API and cannot sign in with a password.
- **Forgot password.** `POST /api/admin/auth/password/forgot` always answers `202` with an empty body, whether the email exists, is disabled or has no password yet, so it cannot be used to find accounts; the email (`admin.password-reset`) goes only to enabled users who have a password. `POST /api/admin/auth/password/reset` sets the new password, ends every session of the user, clears a lockout and sends a "password changed" alert.
- **Email verification.** Users can ask for a link under *My account* (`POST /api/admin/account/email/send-verification`), and users with `users.write` can send one for another user (rule R10); both are limited to 3 per user per 10 minutes (counted in memory per instance). Changing a user's email address as an administrator marks it unconfirmed and emails the new address. Set `Admin:Security:RequireConfirmedEmail` to `true` to refuse sign-in until the address is confirmed: an unconfirmed user who enters the right password gets "Confirm your email address first. We sent you a new link." and a new email. The bootstrap admin and users created with a password are confirmed. `GET /api/admin/auth/me` reports `emailConfirmed`.
- **Security alerts.** A sign-in from a browser not seen before (a long-lived `HttpOnly`, `SameSite=Strict` cookie `.AtyaAdmin.Device` with a random id; the user's ids are stored hashed, at most 20, in `AspNetUserTokens`) emails `admin.alert.new-sign-in` with the time, address and browser; a user's first sign-in never alerts. Also alerted: password changed (My account, reset link, administrator reset), two-factor turned on or off (by the user or an administrator), new recovery codes, passkey added or removed, account disabled. The Email module's settings `email.alerts.new-sign-in` and `email.alerts.passkeys` switch the sign-in and passkey alerts; the others are always on. Without those settings declared, the alerts count as on.
- **Rate limit.** The anonymous flows (`/auth/invitation/check`, `/auth/invitation/accept`, `/auth/password/forgot`, `/auth/password/reset`, `/auth/email/confirm`) share the sign-in rate limit per client IP.

## Design tokens

`frontend/admin/src/styles/tokens.css` is generated from the Arcline design system. Change tokens there, then run `npm run sync-tokens` in `frontend/admin`.

## Build and test

```powershell
dotnet build -c Release
dotnet test -c Release
```

PostgreSQL integration tests are skipped automatically when Docker is not running.

### Browser tests

`tests/Atya.Admin.E2E` drives the real admin UI with Playwright (headless chromium): sign-in, users, roles, settings, the audit log, the session-ended redirect, and an [axe](https://github.com/dequelabs/axe-core) accessibility check of every page (serious or critical violations fail the test; lesser ones are printed in the test output). It starts PostgreSQL with Testcontainers and the demo host on a real port, so it needs Docker.

```powershell
# 1. Build the UI once (the tests serve src/Atya.Admin.Ui/wwwroot and fail with a hint if it is missing)
cd frontend/admin; npm ci; npm run build; cd ../..

# 2. Build the tests and install chromium once (re-run after a Playwright version bump)
dotnet build tests/Atya.Admin.E2E -c Release
pwsh tests/Atya.Admin.E2E/bin/Release/net10.0/playwright.ps1 install chromium

# 3. Run them
dotnet test --project tests/Atya.Admin.E2E -c Release
```

The tests skip when Docker or chromium is not available. When a test fails, its Playwright trace (`npx playwright show-trace <file>.zip`) and a screenshot are written to `artifacts/e2e`. In CI they run in the `e2e` job; the `build-test` job runs only `tests/Atya.Admin.Tests`.

## Database migrations

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/Atya.Admin.AspNetCore --startup-project src/Atya.Admin.AspNetCore --context AdminIdentityDbContext --output-dir Identity/Migrations
```

A module with its own schema has its own migrations. For example, the Settings module:

```powershell
dotnet ef migrations add <Name> --project src/Atya.Admin.Settings --startup-project src/Atya.Admin.Settings --context SettingsDbContext --output-dir Migrations
```

The Users module owns the `profile` schema (`--project src/Atya.Admin.Users --startup-project src/Atya.Admin.Users --context ProfileDbContext --output-dir Migrations`). The Audit module works the same way:

```powershell
dotnet ef migrations add <Name> --project src/Atya.Admin.Audit --startup-project src/Atya.Admin.Audit --context AuditDbContext --output-dir Migrations
```

## License

MIT — see [LICENSE](LICENSE).
