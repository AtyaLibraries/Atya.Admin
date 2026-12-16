# Atya.Admin.Audit

Module `audit`: the append-only audit log of every admin write, the Audit log API (`/api/admin/audit`) and retention. Owns the PostgreSQL schema `audit`.

Part of [Atya.Admin](https://github.com/AtyaLibraries/Atya.Admin), a modular admin platform for new ASP.NET Core 10 apps. All eight packages ship on one version: use the same version for every `Atya.Admin.*` package in an app.

## Install

```powershell
dotnet add package Atya.Admin.Audit --prerelease
```

## Use

```csharp
using Atya.Admin;
using Atya.Admin.Audit;

builder.Services.AddAtyaAdmin(admin => admin.AddModule<AuditModule>());
```

The quick start (a new app in a few minutes), configuration, production setup and the module guide are in the [repository README](https://github.com/AtyaLibraries/Atya.Admin#readme). Changes are listed in the [changelog](https://github.com/AtyaLibraries/Atya.Admin/blob/main/CHANGELOG.md).

## License

MIT. See the `LICENSE` file in the package.
