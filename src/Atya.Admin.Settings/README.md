# Atya.Admin.Settings

Module `settings`: typed settings that modules declare and administrators change, the Settings page and a change history. Owns the PostgreSQL schema `settings`.

Part of [Atya.Admin](https://github.com/AtyaLibraries/Atya.Admin), a modular admin platform for new ASP.NET Core 10 apps. All eight packages ship on one version: use the same version for every `Atya.Admin.*` package in an app.

## Install

```powershell
dotnet add package Atya.Admin.Settings --prerelease
```

## Use

```csharp
using Atya.Admin;
using Atya.Admin.Settings;

builder.Services.AddAtyaAdmin(admin => admin.AddModule<SettingsModule>());
```

The quick start (a new app in a few minutes), configuration, production setup and the module guide are in the [repository README](https://github.com/AtyaLibraries/Atya.Admin#readme). Changes are listed in the [changelog](https://github.com/AtyaLibraries/Atya.Admin/blob/main/CHANGELOG.md).

## License

MIT. See the `LICENSE` file in the package.
