# Atya.Admin.AspNetCore

The core runtime of the Atya Admin platform: `AddAtyaAdmin()` / `MapAtyaAdmin()`, ASP.NET Core Identity sign-in and the auth API, the module system, permissions, pages declared in C#, list endpoints, security headers, health checks and the `atya-admin sql` command. Owns the PostgreSQL schema `identity`.

Part of [Atya.Admin](https://github.com/AtyaLibraries/Atya.Admin), a modular admin platform for new ASP.NET Core 10 apps. All eight packages ship on one version: use the same version for every `Atya.Admin.*` package in an app.

## Install

```powershell
dotnet add package Atya.Admin.AspNetCore --prerelease
```

## Use

```csharp
using Atya.Admin;

builder.Services.AddAtyaAdmin(admin => admin.AddModule<MyModule>());
```

The quick start (a new app in a few minutes), configuration, production setup and the module guide are in the [repository README](https://github.com/AtyaLibraries/Atya.Admin#readme). Changes are listed in the [changelog](https://github.com/AtyaLibraries/Atya.Admin/blob/main/CHANGELOG.md).

## License

MIT. See the `LICENSE` file in the package.
