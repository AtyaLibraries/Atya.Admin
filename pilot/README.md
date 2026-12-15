# Help desk pilot

A small help desk built only from the packed Atya.Admin NuGet packages, the repository `README.md` and `docs/deployment.md` (Step 14). What was missing or awkward is in [`docs/pilot-findings.md`](../docs/pilot-findings.md).

| Folder | Contents |
|---|---|
| `HelpDesk` | The web app: the six platform modules and `HelpDeskModule` (schema `helpdesk`) |
| `HelpDesk.Tests` | xUnit v3 tests against PostgreSQL |

The pilot has its own `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `nuget.config` (packages folder `pilot/packages`) and tool manifest, and is not part of `Atya.Admin.slnx`.

## Build and test

Needs .NET 10, Node 24 and PowerShell 7.

```powershell
pwsh pilot/build.ps1
```

It packs the platform as `0.0.0-local.pilot`, drops the cached `atya.admin.*` packages, restores, builds and tests. The tests start PostgreSQL in Docker and are skipped when Docker is not running (in CI they fail instead). To use a server you already have, give its connection string without a database; the user needs `CREATEDB`, and the tests leave their `helpdesk_test_*` databases behind:

```powershell
$env:HELPDESK_TEST_POSTGRES = 'Host=localhost;Port=5432;Username=...;Password=...'
```

## Run locally

Run `pwsh pilot/build.ps1` once so that the packages exist. Then, from `pilot/`, store the secrets (never in `appsettings.json`):

```powershell
dotnet user-secrets set "ConnectionStrings:Admin" "Host=localhost;Port=5432;Database=helpdesk_pilot;Username=...;Password=..." --project HelpDesk
dotnet user-secrets set "Admin:Bootstrap:Email" "admin@example.com" --project HelpDesk
dotnet user-secrets set "Admin:Bootstrap:Password" "<at least 12 characters>" --project HelpDesk
```

```powershell
dotnet run --project HelpDesk
```

Open <http://localhost:5280/admin/>. In Development the app creates the database and every schema. Without `Admin:Email:Smtp:Host` emails are not sent; the Email page shows them as `skipped`.

To get the permissions in a role: **Roles**, then *View tickets*, *Work on tickets* and *Manage tickets* under Help desk. *Work on tickets* does not include *View tickets*, so give both.

After changing the model:

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project HelpDesk --context HelpDeskDbContext --output-dir Data/Migrations
```

## Production

Follow [`docs/deployment.md`](../docs/deployment.md). Two things are specific here.

### Database scripts

The app writes its own scripts, one per schema (`identity`, `profile`, `settings`, `audit`, `email` and `helpdesk`), without a database:

```powershell
dotnet publish HelpDesk -c Release -o publish
dotnet publish/HelpDesk.dll atya-admin sql --output ./sql
```

Apply `identity.sql` first, as the database owner. Add `helpdesk` to every schema list in the guide's *User rights* grants.

### Image

The build context is `pilot/`. `build.ps1` copies the packages to `pilot/.feed/`, which the image restores from.

```powershell
pwsh pilot/build.ps1
```

```powershell
docker build -f pilot/HelpDesk/Dockerfile -t helpdesk pilot
```

Run it with the environment variables of the guide's *Containers* section.
