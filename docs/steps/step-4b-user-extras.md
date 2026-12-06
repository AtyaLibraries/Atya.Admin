# Step 4 extras — user account features: contract

Builds on [step-4-users.md](step-4-users.md). Two parallel pieces:
**A** = Users module extras (4.5–4.7), **B** = My account (4.8). Change this file only through the coordinator.

## Which Identity table feeds what

| Table | Used for | Where |
|---|---|---|
| `AspNetUsers` | lockout, security stamp, new `LastSignInAt` | Step 4 extras (A, B) |
| `AspNetUserTokens` | authenticator key and recovery codes for two-factor sign-in | Step 7 (#8) |
| `AspNetUserLogins` | external sign-in (Microsoft, Google…) | Backlog, only once an external provider is added |
| `AspNetUserRoles` | assigning roles to users | Step 5 (#6) |
| `AspNetRoles`, `AspNetRoleClaims` | roles and their permissions | Step 5 (#6) |
| `AspNetUserClaims` | direct per-user permission grants (decision pending) | Step 5 (#6) |

## A — Users module extras (`src/Atya.Admin.Users`, `frontend/admin/src/modules/users`)

### 4.5 Sign out everywhere
- `POST /api/admin/users/{id}/revoke-sessions` — `users.write` — 204. Updates the security stamp; the user's sessions end within a minute.
- Revoking your own sessions is allowed (your current session ends too; the UI then returns to the login page).
- UI: "Sign out everywhere" on the user page, with confirmation.

### 4.6 Unlock
- `POST /api/admin/users/{id}/unlock` — `users.write` — 204. Clears a temporary lockout (`LockoutEnd = null`, failed count 0). On a disabled user → 400 detail `"This account is disabled. Enable it instead."`.
- UI: "Unlock" shown only when `isLockedOut`.

### 4.7 Last sign-in
- `AdminUser.LastSignInAt` (`DateTimeOffset?`) + EF migration `AddLastSignInAt` in schema `identity` (`Identity/Migrations`).
- Set on every successful password sign-in (in `AuthEndpoints` login, via `TimeProvider`).
- `User` gains `lastSignInAt: string | null` (ISO 8601). List sort adds `lastSignInAt` (nulls last in both directions).
- UI: "Last sign-in" column (sortable, "Never" when null) and a line on the user page.

## B — My account (core: `src/Atya.Admin.AspNetCore`, UI shell)

Self-service for the signed-in user. Endpoints live in a new file `Identity/AccountEndpoints.cs`, mapped in `MapAtyaAdmin` on the api group. They require only a signed-in user (like `/auth/me`), **not** `admin.access`.

| Method | Path | Body | Success |
|---|---|---|---|
| PUT | `/api/admin/account/profile` | `{ displayName }` | 200 `CurrentUserResponse` (same shape as `/auth/me`) |
| POST | `/api/admin/account/change-password` | `{ currentPassword, newPassword }` | 204 |
| POST | `/api/admin/account/sign-out-others` | — | 204 |

- `displayName`: required, max 100, trimmed → 400 field error `displayName`.
- Wrong current password → 400 field error `currentPassword`: `"The current password is incorrect."`. Policy errors → `newPassword`.
- Change password and sign-out-others update the security stamp, then re-issue the caller's cookie (`SignInManager.RefreshSignInAsync`) so **the current session stays** and all others end.
- UI: route `/account` (no module, no extra permission) with three panels: Profile, Change password, Sessions ("Sign out other sessions"). Top bar user menu gets a "My account" link. After a profile change the top bar shows the new name.

## Out of scope here
Roles, role assignment, permission grants (Step 5); two-factor sign-in (Step 7); external logins (backlog).
