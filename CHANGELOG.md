# Changelog

All eight packages (`Atya.Admin.AspNetCore`, `.Ui`, `.Users`, `.Access`, `.Settings`, `.Audit`, `.Email`, `.SystemInfo`) share one version. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/). While the version is `0.x`, the API can still change between releases.

## [Unreleased]

### Fixed

- Sessions that signed in within the same second are now listed most recent first.

## [0.1.0-preview.1] - 2026-12-25

First release on nuget.org.

### Added

- **Core (`Atya.Admin.AspNetCore`)**: `AddAtyaAdmin()` / `MapAtyaAdmin()`, ASP.NET Core Identity sign-in with two-factor authentication, sessions, password and account emails, roles and permissions, the module system, pages declared in C#, list endpoints, user lookup, security headers, forwarded headers, Data Protection keys in PostgreSQL, health checks and the `atya-admin sql` command that writes idempotent SQL per schema.
- **`Atya.Admin.Ui`**: the React admin UI (Arcline design: violet accent, IBM Plex Sans) as static web assets under `/admin`.
- **Modules**: `Users`, `Access` (roles and the permission matrix), `Settings` (typed settings with history), `Audit` (append-only log with retention), `Email` (SMTP queue, delivery log, templates, retention) and `SystemInfo`. Each module owns its PostgreSQL schema.
- Symbol packages (`.snupkg`) with SourceLink, XML documentation, a README, the MIT licence and the icon in every package; the font and npm licence texts in `Atya.Admin.Ui` (`THIRD-PARTY-NOTICES.md`, `licenses/`).

### Notes

- Requires .NET 10 and PostgreSQL. Entity Framework Core and Npgsql are on the 10.x line.
- Prerelease: install with `--prerelease`. Use the same version for every `Atya.Admin.*` package.

[0.1.0-preview.1]: https://github.com/AtyaLibraries/Atya.Admin/releases/tag/Atya.Admin.AspNetCore%2Fv0.1.0-preview.1
