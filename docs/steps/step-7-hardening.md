# Step 7 — Hardening and new-project proof: contract

Two waves. **Wave 1** (this file, detailed): 7.1 security baseline, 7.2 production readiness. **Wave 2** (detailed when it starts): 7.3 two-factor (#33), 7.4 passkeys, 7.5 end-to-end and accessibility tests. External logins (#34) stay in the backlog.
Change this file only through the coordinator.

## 7.1 Security baseline (core + small UI touches)

### Security headers
- Middleware applied by `MapAtyaAdmin` / `UseAtyaAdmin` to responses under `/admin` and `/api/admin`:
  - `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'`
  - `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=()`, `Cross-Origin-Opener-Policy: same-origin`.
  - API responses (`/api/admin`) also get `Cache-Control: no-store`.
- The built UI must work under this CSP: no inline `<script>`/`<style>` in `index.html` or the build output (check Vite output; React `style` props are fine). The Vite dev server (5190) is not affected.
- HSTS and HTTPS redirection stay the host's job (README note).

### CSRF
- Keep the current defence (SameSite=Strict cookie + required `X-Atya-Admin: 1` header on state-changing requests). Document it in README "Security"; add a test that a cross-site-style request without the header is refused for every state-changing endpoint (sweep, like the 403 sweep).

### Sign-in rate limiting
- ASP.NET Core rate limiter on `POST /api/admin/auth/login`: fixed window per client IP, default **10 attempts per minute**, configurable `Admin:Security:LoginRateLimit:PermitLimit` / `WindowSeconds`.
- Over the limit → **429** ProblemDetails, detail `"Too many sign-in attempts. Try again in a minute."`, `Retry-After` header. The login page already shows `detail`.
- Works together with the per-account lockout (5 failures / 15 minutes).

### Session timeouts (configuration, not settings)
- `Admin:Security:IdleTimeoutMinutes` (default **30**) → cookie `ExpireTimeSpan` with sliding expiration.
- `Admin:Security:AbsoluteSessionHours` (default **12**) → the sign-in time is stored in the cookie (claim `atya.signed-in-at`, set at login and kept by `RefreshSignInAsync`); `OnValidatePrincipal` rejects older sessions (after the security-stamp check), regardless of activity.
- "Remember me" keeps working but is capped by the absolute lifetime.
- UI: when any API call returns 401 while the app thinks it is signed in, go to the login page with the message "Your session has ended. Sign in again." (once, not a loop).

### Password rules
- New `IPasswordValidator<AdminUser>` (registered in core, applies everywhere passwords are set):
  - reject the 1,000 most common passwords (embedded resource, case-insensitive) → error code `CommonPassword`, description `"This password is too common. Choose a less predictable one."`;
  - reject passwords that contain the user's email local part (≥ 4 chars) or display name (≥ 4 chars), case-insensitive → code `PasswordContainsPersonalInfo`, `"The password must not contain your name or email."`.
- Errors surface through the existing field mapping (`password`, `newPassword`).

### Tests
- Headers present on `/admin/` (index.html), a static asset and an API response; `Cache-Control: no-store` on API only.
- Header sweep for CSRF; 429 after the limit with `Retry-After`; idle and absolute expiry with a fake `TimeProvider` (cookie options use it); common password and personal-info rejections on create user, reset password and change password.

## 7.2 Production readiness (core, packaging, CI, docs)

### Migrations in production
- Outside Development migrations stay off unless `Admin:Database:ApplyMigrationsOnStartup=true`.
- Startup checks for pending migrations in `identity` and every `IAdminModuleDatabase`; if any are pending and migrations are off: log a Warning naming the schemas, and the **ready** health check reports Unhealthy `"Pending migrations: identity, audit"` (live stays healthy).
- `scripts/migrations-sql.ps1` writes one **idempotent** SQL script per context (`dotnet ef migrations script --idempotent`) to `artifacts/sql/{schema}.sql`. CI uploads them as a build artifact.
- README "Production" section: apply the scripts (or enable the flag for a one-off), bootstrap admin, remove the bootstrap password afterwards, run behind HTTPS.

### Packages
- `src/*` projects become packable (`IsPackable=true` there; tests/samples stay false) with package metadata (description, license `MIT` placeholder only if the repo has a license — otherwise none, readme, repository URL).
- `scripts/pack-local.ps1`: builds the UI (`npm ci --ignore-scripts && npm run build`), then `dotnet pack -c Release` all `src` projects with version **`0.0.0-local.{N}`** (`N` = argument or timestamp) to `artifacts/packages`.
- `Atya.Admin.Ui` package must contain the built UI as static web assets (verify the `.nupkg` has `staticwebassets/` entries).
- npm package for third-party UI modules: **out of scope** for now (the UI ships inside `Atya.Admin.Ui`); note in README.

### Fresh-app proof (CI)
- `scripts/fresh-app-proof.ps1` (pwsh, runs on ubuntu in CI and on Windows locally):
  1. pack to a temp local feed;
  2. `dotnet new web` a brand-new app in a temp folder (not the demo host), add a `nuget.config` with the local feed + nuget.org;
  3. add `Atya.Admin.AspNetCore`, `.Ui`, `.Users`, `.Access`, `.Settings`, `.Audit`, `.SystemInfo` packages;
  4. replace `Program.cs` with the README "Quick start" snippet **verbatim** (the script extracts the fenced block marked `<!-- quick-start -->` from README, so the docs can't drift);
  5. run the app with a connection string to the CI PostgreSQL service and bootstrap admin env vars;
  6. smoke checks: `/health/ready` 200, `/admin/` serves index.html with the CSP header, login with the bootstrap admin works, `/api/admin/manifest` lists all six modules, `/api/admin/audit` has the login entry.
- New CI job `fresh-app-proof` (needs `build-test`) with a `postgres:17` service; uploads `artifacts/packages` and `artifacts/sql`.
- README gets a **Quick start for a new project** section (packages, `Program.cs` snippet, user-secrets, first run) — the proof uses it.

## Wave 2 (outline only)
- 7.3 Two-factor with an authenticator app (#33): enrol on My account (QR + recovery codes), second step at sign-in, admin reset, setting/option to require it for `super-admin`.
- 7.4 Passkeys (Identity .NET 10): register/list/remove on My account, sign in with a passkey, admin can remove a user's passkeys.
- 7.5 Playwright end-to-end tests (login, users, roles, settings, audit) + axe accessibility checks, in CI.
