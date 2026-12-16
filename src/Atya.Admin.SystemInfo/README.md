# Atya.Admin.SystemInfo

Module `system`: the System page and `/api/admin/system/info` (platform version, runtime and installed modules). A small example of a module.

Part of [Atya.Admin](https://github.com/AtyaLibraries/Atya.Admin), a modular admin platform for new ASP.NET Core 10 apps. All eight packages ship on one version: use the same version for every `Atya.Admin.*` package in an app.

## Install

```powershell
dotnet add package Atya.Admin.SystemInfo --prerelease
```

## Use

```csharp
using Atya.Admin;
using Atya.Admin.SystemInfo;

builder.Services.AddAtyaAdmin(admin => admin.AddModule<SystemInfoModule>());
```

The quick start (a new app in a few minutes), configuration, production setup and the module guide are in the [repository README](https://github.com/AtyaLibraries/Atya.Admin#readme). Changes are listed in the [changelog](https://github.com/AtyaLibraries/Atya.Admin/blob/main/CHANGELOG.md).

## License

MIT. See the `LICENSE` file in the package.
