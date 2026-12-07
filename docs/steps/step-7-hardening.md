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

## Wave 2

Three parallel pieces: **auth backend** (7.3 + 7.4 server), **auth UI** (7.3 + 7.4 screens), **end-to-end** (7.5). The e2e suite covers the flows that exist today; two-factor and passkey e2e tests are added after wave 2 merges.

### 7.3 Two-factor sign-in with an authenticator app (#33)

**Sign-in**
- `POST /auth/login` with a correct password for a user with two-factor on → 200 `{ "twoFactorRequired": true }` and **no** session yet (Identity's two-factor user-id cookie only).
- `POST /api/admin/auth/login/two-factor` — body `{ code?, recoveryCode?, rememberBrowser }` (exactly one of code / recoveryCode) → 200 `CurrentUserResponse` (full session, with the `atya.signed-in-at` claim). Wrong code → 401 `"The code is not valid."`; no pending two-factor sign-in → 401 `"Sign in with your password first."`; lockout counts failures as usual.
- The sign-in rate limiter covers both login endpoints. Audit: `auth.login` (password step; `note` "Two-factor code required" when applicable) and `auth.login.two-factor` (note says authenticator or recovery code — never the code).
- `CurrentUserResponse` gains `twoFactorEnabled: boolean` and `twoFactorSetupRequired: boolean`.

**My account** (signed-in user only, like the other `/account` endpoints; all audited as `account.two-factor.*`, codes never recorded)

| Method | Path | Body | Success |
|---|---|---|---|
| GET | `/account/two-factor` | — | `{ enabled, recoveryCodesLeft, browserRemembered }` |
| POST | `/account/two-factor/setup` | — | `{ sharedKey, authenticatorUri }` — `sharedKey` grouped in blocks of 4, `authenticatorUri` = `otpauth://totp/Atya%20Admin:{email}?secret=…&issuer=Atya%20Admin&digits=6`; resets the key only while two-factor is off |
| POST | `/account/two-factor/enable` | `{ code }` | `{ recoveryCodes: string[] }` (10) — wrong code → 400 field `code`: `"The code is not valid."` |
| POST | `/account/two-factor/disable` | `{ currentPassword }` | 204 — wrong password → 400 field `currentPassword`: `"The current password is incorrect."` |
| POST | `/account/two-factor/recovery-codes` | `{ currentPassword }` | `{ recoveryCodes }` (replaces the old ones) |
| POST | `/account/two-factor/forget-browser` | — | 204 |

- Enable/disable/new codes update the security stamp and refresh the caller's own session (`AdminSession.RefreshAsync`), so other sessions end.

**Requiring it for super-admins**
- Option `Admin:Security:RequireTwoFactorForSuperAdmins` (default **false**; README recommends true in production).
- When true, a `super-admin` member with neither two-factor nor a passkey gets **no permissions** from `IAdminPermissionService` (so every module API and the manifest return 403), `twoFactorSetupRequired: true` in `/auth/me`, and can still use `/auth/*` and `/account/*`.
- Admin side stays: `PUT /users/{id}/account` can turn two-factor off (already exists, R10 applies).

### 7.4 Passkeys (#55) — ASP.NET Core Identity .NET 10 built-in passkey support

- Identity store schema version 3 (passkeys table) + migration **`AddPasskeys`** in schema `identity`. Relying party: server name from the request host; display name "Atya Admin" (option `Admin:Security:Passkeys:ServerName` optional override).
- My account (audited `account.passkeys.*`):
  - `POST /account/passkeys/creation-options` → the WebAuthn creation options JSON (from `SignInManager.MakePasskeyCreationOptionsAsync`).
  - `POST /account/passkeys` `{ credential, name }` (credential = the browser's JSON) → 201 `{ id, name, createdAt }`; name required, max 64 (default "Passkey").
  - `GET /account/passkeys` → `[{ id, name, createdAt }]`; `PUT /account/passkeys/{id}` `{ name }`; `DELETE /account/passkeys/{id}` → 204.
- Sign-in (audited `auth.login.passkey`, rate-limited):
  - `POST /auth/passkey/request-options` `{ email? }` → request options JSON.
  - `POST /auth/passkey/login` `{ credential }` → 200 `CurrentUserResponse` (full session with `atya.signed-in-at`); failure → 401 `"The passkey could not be verified."`; disabled user → the existing disabled message.
  - A passkey sign-in satisfies the super-admin two-factor requirement.
- Admin (`users.advanced`, R10, audited `users.passkeys.remove`): `GET /users/{id}/passkeys`, `DELETE /users/{id}/passkeys/{passkeyId}`.
- Use the exact .NET 10 Identity APIs (verify names against the installed packages); if an API differs from this description, follow the framework and report the difference.

### UI for 7.3 + 7.4
- **Login page**: after the password step, if `twoFactorRequired`, show a code field (6 digits, `autocomplete="one-time-code"`), a "Use a recovery code instead" toggle and "Remember this browser". A **"Sign in with a passkey"** button (hidden when `window.PublicKeyCredential` is missing) using `PublicKeyCredential.parseRequestOptionsFromJSON` / `credential.toJSON()`.
- **My account → Two-factor sign-in** panel: status; Set up → shows QR code (from `authenticatorUri`) + the shared key + a code field to confirm; then shows the 10 recovery codes once with Copy and Download (.txt); Turn off and New recovery codes ask for the current password; Forget this browser.
- **My account → Passkeys** panel: list (name, created), Add passkey (asks for a name, runs `navigator.credentials.create` with `parseCreationOptionsFromJSON`), Rename, Remove (ConfirmDialog).
- **Setup required**: when `twoFactorSetupRequired`, the app shows only a full-page "Set up two-factor sign-in to continue" with the two panels above and Sign out.
- **User page** (with `users.advanced`): **Passkeys** list with Remove.
- QR code: one new npm dependency is allowed — `qrcode` (MIT) — render to a `<canvas>` (no inline styles/scripts; CSP stays as is).

### 7.5 End-to-end and accessibility tests (#56)
- New project `tests/Atya.Admin.E2E` (xUnit v3 like the other tests, `Microsoft.Playwright` + `Deque.AxeCore.Playwright`; use whichever Playwright/xUnit integration works with the repo's xunit.v3 4.x on Microsoft Testing Platform — plain `Microsoft.Playwright` with an own fixture is fine).
- The fixture starts the demo host on a real Kestrel port (.NET 10 `WebApplicationFactory.UseKestrel()`), PostgreSQL via Testcontainers, the built UI from `src/Atya.Admin.Ui/wwwroot`, chromium headless.
- Flows: sign in / sign out; Users — search, create, edit, disable/enable; Roles — create with permissions, assign to a user, effective permissions show it; Settings — change and reset with history; Audit log — the actions above appear; session-ended redirect after a 401.
- Accessibility: run axe on login, home, users list, user page, roles list, role page, settings, audit log, my account — **no serious or critical violations** (report moderate ones in the test output). Fix real violations in the UI as part of this task.
- Skips cleanly when Docker or browsers are unavailable (like the Postgres tests). CI: new job `e2e` (needs `build-test`) installs chromium (`playwright.ps1 install --with-deps chromium`), runs the suite, uploads traces/screenshots on failure.
