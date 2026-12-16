# Atya.Admin.Ui

The prebuilt admin UI (React + TypeScript, Arcline design) of the Atya Admin platform, shipped as static web assets served under `/admin`. It has no API to call: add the package and `app.MapStaticAssets()` serves it.

Part of [Atya.Admin](https://github.com/AtyaLibraries/Atya.Admin), a modular admin platform for new ASP.NET Core 10 apps. All eight packages ship on one version: use the same version for every `Atya.Admin.*` package in an app.

## Install

```powershell
dotnet add package Atya.Admin.Ui --prerelease
```

## Use

```csharp
app.MapStaticAssets();   // serves the admin UI under /admin/
```

The quick start (a new app in a few minutes), configuration, production setup and the module guide are in the [repository README](https://github.com/AtyaLibraries/Atya.Admin#readme). Changes are listed in the [changelog](https://github.com/AtyaLibraries/Atya.Admin/blob/main/CHANGELOG.md).

## License

MIT. The bundled fonts (IBM Plex Sans, JetBrains Mono) are under the SIL Open Font License 1.1; see `THIRD-PARTY-NOTICES.md` and the `licenses` folder in the package.
