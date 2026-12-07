# Step 8 — Email module and account emails: contract

Three parallel pieces: **A** Email module (8.1, backend), **B** account email flows (8.2–8.5, backend), **C** all screens (8.1–8.5, UI).
Shared base already on main (`src/Atya.Admin.AspNetCore/Email/AdminEmail.cs`): `IAdminEmailSender` (no-op default), `AdminEmail`, `EmailTemplateDefinition`, `IAdminContributions.EmailTemplate`, `IAdminManifest.EmailTemplates`, `AdminEmailTemplates.Platform` (platform templates, filled by B).
Change this file only through the coordinator.

## Rules for every email

- One-time links and codes live only in `AdminEmail.Values` and the delivered message. They are **never** logged, audited, stored in the delivery log, or returned by any API.
- Template placeholders use `{{name}}`. Values are HTML-encoded in the HTML body; plain text as is. A placeholder used but not declared, or declared but missing at send time → error (startup / send).
- Every template gets `{{productName}}` and `{{recipientName}}` automatically (not declared by templates).
- Links are absolute: base URL = config `Admin:PublicBaseUrl` (e.g. `https://admin.example.com`), or the current request's scheme + host when not set. Paths are under `/admin/...`.

## A — 8.1 Email module (`src/Atya.Admin.Email`, id `email`)

**Configuration (secrets stay here, never in settings)**: `Admin:Email:Smtp:Host`, `Port` (default 587), `Security` (`StartTls` default | `SslOnConnect` | `None`), `UserName`, `Password`. Transport: **MailKit** (MIT) NuGet. Not configured (no host) → `IsEnabled = false`, sends are logged as `skipped`.

**Settings** (declared by the module): `email.sender.address` (String, required, default `no-reply@localhost`), `email.sender.name` (String, default `Atya Admin`), `email.branding.product-name` (String, default `Atya Admin`), `email.delivery.enabled` (Boolean, default true — off = log as `skipped`), `email.log.retention-days` (Integer 30, min 1, max 3650), and the alert switches used by B: `email.alerts.new-sign-in` (Boolean, default true), `email.alerts.passkeys` (Boolean, default true). (Password/two-factor/disable alerts are always on.)

**Sending**: `SendAsync` validates the template + values, writes a delivery row (`queued`), and puts the message on an in-memory `Channel`; a hosted worker renders and sends, with up to 3 attempts (1 s, 5 s, 30 s back-off), then `sent` or `failed` (error text without values). Rows still `queued` at startup become `failed` with error `"Interrupted by a restart."`. Never blocks the request on SMTP.

**Schema `email`**, migration **`InitialEmail`**, table `deliveries`: `id` bigint identity, `template` text, `to_address` text, `status` text (`queued` | `sent` | `failed` | `skipped`), `attempts` int, `last_error` text null, `created_at`, `sent_at` null, `trace_id` text null. Index on `created_at`. Retention cleanup daily (like Audit).

**Startup rule ADM0015**: invalid template — key format/prefix (module id, or `admin.` for platform), duplicate key, placeholder used in subject/html/text but not declared, or declared but unused.

**Templates of its own**: `email.test` — "Test email" (placeholders: none beyond the automatic ones).

**API** (`/api/admin/email`): permissions `email.read` ("View email delivery"), `email.write` ("Send test emails", dangerous). Navigation `NavigationItem("email.deliveries", "Email", "/email", Icon: "mail", Group: "Platform", Order: 55, Permission: "email.read")` (add `mail` to the UI icon map — C).

| Method | Path | Permission | Body / query | Success |
|---|---|---|---|---|
| GET | `/status` | `email.read` | — | `{ enabled, transportConfigured, deliveryEnabled, senderAddress, senderName, host }` (host only, never credentials) |
| GET | `/deliveries` | `email.read` | `page`, `pageSize` (50, max 200), `status`, `template`, `search` (address) | paged `{ items: [{ id, template, toAddress, status, attempts, lastError, createdAt, sentAt }], pageNumber, pageSize, totalCount, totalPages }`, newest first |
| GET | `/templates` | `email.read` | — | `[{ key, moduleId, displayName, subject, placeholders }]` |
| POST | `/test` | `email.write` | `{ to }` | 202 `{ deliveryId }` — field error `to` for an invalid address; audited `email.test` |

**Tests**: ADM0015 unit tests; worker against a real SMTP test server (**Mailpit** container `axllent/mailpit` via Testcontainers, skip without Docker): sent, retries then failed, skipped when disabled/not configured, interrupted rows at startup, retention; API filters/paging/403; a scan proving no delivery row contains a placeholder value.

## B — 8.2–8.5 Account email flows (core `src/Atya.Admin.AspNetCore` + Users module)

Use `IAdminEmailSender` only (works with the no-op sender; tests register a capturing fake via `DemoHostFactory` `configureServices`). Platform templates go into `AdminEmailTemplates.Platform`, keys `admin.*`. Token lifetimes are configuration: `Admin:Security:InvitationLifetimeHours` (72), `PasswordResetLifetimeMinutes` (60), `EmailConfirmationLifetimeHours` (24) — each its own Identity token provider so lifetimes differ.

### 8.2 Invitations (#59)
- `AdminUser.InvitedAt` (`DateTimeOffset?`) + migration **`AddInvitations`** in `identity`. `User` (Users API) gains `isInvited` (InvitedAt set and no password) and `invitedAt`.
- `POST /api/admin/users/invite` — `users.write` — `{ email, displayName, roleIds? }` → 201 `User`. Same email/displayName validation as create. Roles: caller needs `access.roles.assign` and rule R4 (reuse the Access rules; if Access isn't installed, `roleIds` must be empty → field error). Creates the user with no password, `EmailConfirmed=false`, `InvitedAt=now`, sends `admin.invitation` (`{{link}}`, `{{inviterName}}`, `{{expiresAt}}`). Audited `users.invite`.
- `POST /users/{id}/invite/resend` (`users.write`, R10) → 204: invalidates earlier links (security stamp), new link; only while invited → else 400 `"This user has already accepted the invitation."`. Audited `users.invite.resend`.
- `POST /users/{id}/invite/revoke` (`users.write`, R10) → 204: deletes the never-accepted user; else same 400. Audited `users.invite.revoke`.
- Anonymous, rate-limited (same limiter as sign-in): `POST /api/admin/auth/invitation/check` `{ userId, token }` → `{ email, displayName }` or 400 `"This invitation link is invalid or has expired."`; `POST /api/admin/auth/invitation/accept` `{ userId, token, password }` → sets password (password rules → field `password`), `EmailConfirmed=true`, clears `InvitedAt`, updates the stamp (link single-use), signs in → 200 `CurrentUserResponse`. Audited `auth.invitation.accept`.
- Link: `{base}/admin/accept-invite?user={id}&token={token}` (URL-encoded).
- Invited users cannot sign in with a password (they have none) — existing "Invalid email or password." response.

### 8.3 Forgot password (#60)
- `POST /api/admin/auth/password/forgot` `{ email }` → always **202** with the same body; rate-limited. Sends `admin.password-reset` (`{{link}}`, `{{expiresAt}}`) only to an existing, enabled user who has a password. Audited `auth.password.forgot` (target only when the user exists; never reveals it in the response).
- `POST /api/admin/auth/password/reset` `{ userId, token, newPassword }` → 204; invalid/expired/used → 400 `"This link is invalid or has expired."`; password rules → field `newPassword`. Updates the stamp (all sessions end), resets lockout, sends the password-changed alert. Audited `auth.password.reset`.
- Link: `{base}/admin/reset-password?user={id}&token={token}`.

### 8.4 Email verification (#61)
- `POST /api/admin/account/email/send-verification` (signed-in user) → 204; already confirmed → 400 `"Your email is already confirmed."`. Rate-limited per user (max 3 per 10 minutes → 429).
- `POST /api/admin/users/{id}/email/send-verification` (`users.write`, R10) → 204, same rules. Audited `users.email.send-verification`.
- Anonymous `POST /api/admin/auth/email/confirm` `{ userId, token }` → 204 sets `EmailConfirmed`; invalid → 400 `"This link is invalid or has expired."`. Audited `auth.email.confirm`.
- Admin email change (`PUT /users/{id}` with a new email) → `EmailConfirmed=false` and a verification email is sent. Template `admin.email-verification` (`{{link}}`, `{{expiresAt}}`). Link `{base}/admin/confirm-email?user={id}&token={token}`.
- `Admin:Security:RequireConfirmedEmail` (default false): sign-in of an unconfirmed user → 401 `"Confirm your email address first. We sent you a new link."` and a new verification email (respecting the per-user limit).
- `CurrentUserResponse` gains `emailConfirmed`.

### 8.5 Security alerts (#62)
- Templates: `admin.alert.new-sign-in` (`{{time}}`, `{{ip}}`, `{{browser}}`), `admin.alert.password-changed` (`{{time}}`), `admin.alert.two-factor-changed` (`{{state}}`, `{{time}}`), `admin.alert.passkey-changed` (`{{action}}`, `{{name}}`, `{{time}}`), `admin.alert.account-disabled` (`{{time}}`), `admin.alert.recovery-codes` (`{{time}}`).
- New sign-in = a browser not seen before: long-lived HttpOnly, Secure-when-HTTPS, SameSite=Strict cookie `.AtyaAdmin.Device` with a random id; the user's known device ids are kept **hashed** (max 20, newest first) in `AspNetUserTokens` (provider `AtyaAdmin`, name `known-devices`). First-ever sign-in of a user does not alert.
- Triggers: password, two-factor, passkey, and new-sign-in after successful sign-ins of every kind; password changed (My account, reset, admin reset); two-factor enabled/disabled (self or admin); passkey added/removed (self or admin); account disabled (admin); new recovery codes.
- Switches: `email.alerts.new-sign-in` and `email.alerts.passkeys` read through `IAdminSettings`; when the key isn't declared (Email module not installed) treat as on (the no-op sender sends nothing anyway). Other alerts always on.

### Tests (B)
Capturing fake sender: every flow sends exactly the expected template to the right address; links work once; expiry with a fake `TimeProvider`; no enumeration (forgot-password responses identical for known/unknown/disabled users); R10/R4 on invite; rate limits; the audit sweep (ADM0014) and the audit password scan still pass and no audit row contains a token; RequireConfirmedEmail on/off.

## C — Screens (frontend)

- **Email page** `/email` (`email.read`): status card (enabled / not configured with a hint to configure `Admin:Email:Smtp`), "Send test email" (`email.write`), deliveries DataTable (status badge, template, to, attempts, error, time; filters status/template/search in the URL; pagination), templates list (key, name, subject, placeholders).
- **Users list**: "Invite user" (with `users.write`) → dialog/page: email, display name, optional roles (checkbox list from `/access/roles`, only with `access.roles.assign`, roles you can't assign disabled). "Invited" badge in the list; on the user page: invited since, **Resend invitation**, **Revoke invitation** (ConfirmDialog).
- **Public pages** (outside the signed-in layout, Arcline login-style): `/accept-invite` (check → shows email + name → set password + confirm → signed in → Home), `/reset-password` (new password + confirm → success → login), `/confirm-email` (confirms on load → result message + link to sign in), invalid/expired states with the exact messages.
- **Login page**: "Forgot password?" link → `/forgot-password` page (email → always the same confirmation text: "If an account exists for that email, we sent a link to reset the password."). Unconfirmed-email sign-in message shown as returned.
- **My account**: email status (Confirmed / Not confirmed + "Send verification email").
- **User page**: "Send verification email" when unconfirmed (with `users.write`).
- Add `mail` (lucide `Mail`) to `shell/icons.ts`.
