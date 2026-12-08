# Step 9 — Active sessions: contract

Every sign-in creates a **session record**. Users see where they are signed in and sign out one device. Administrators can do the same for other users. Ending a session takes effect on that session's **next request**.
Two parallel pieces: **backend** (platform + Users module) and **UI** (My account + user page + e2e).
Change this file only through the coordinator.

## Session record (schema `identity`, `AdminIdentityDbContext`, migration **`AddSessions`**)

Table `sessions`:

| Column | Notes |
|---|---|
| `id` | uuid PK, random (`Guid.NewGuid()`), never sequential |
| `user_id` | uuid FK → users, cascade delete, indexed |
| `created_at` | sign-in time (same value as the `atya.signed-in-at` claim) |
| `last_seen_at` | updated at most once per minute per session (throttled; one `ExecuteUpdate`, no load) |
| `expires_at` | `created_at + AbsoluteSessionHours` |
| `security_stamp` | the user's security stamp when the session was created or refreshed |
| `ip` | text ≤ 64, `HttpContext.Connection.RemoteIpAddress` (forwarded headers are the host's job) |
| `user_agent` | text, truncated to 512 |
| `sign_in_method` | `password`, `two-factor`, `recovery-code` or `passkey` |
| `remember_me` | bool (persistent cookie) |
| `revoked_at`, `revoked_reason` | null while active; reason `signed-out` (own logout), `revoked` (one session ended), `revoked-others` (sign out other devices), `revoked-all` (admin "end all sessions") |

**Active** means `revoked_at is null`, `expires_at > now`, `security_stamp == user's current stamp` and `last_seen_at + IdleTimeoutMinutes > now`. Only active sessions are listed. The stamp comparison means password changes, disabling a user and similar actions hide old sessions without touching every call site.

## Cookie and validation

- New claim **`atya.session-id`**. `AdminSignInManager.SignInWithClaimsAsync` creates the record and adds the claim when the claims have none, which is a new sign-in. A refresh (`AdminSession.RefreshAsync`, `KeptClaims`) keeps the claim and **updates the record's `security_stamp`** to the user's current stamp. That way "change password" keeps the current session.
- `ValidateSessionAsync` keeps the security-stamp check and the absolute lifetime. Then it loads the record by id, **on every request** (one primary-key query). A missing claim, a missing record, or a record that is revoked, expired or for another user means reject and sign out, giving 401. Old cookies without the claim are rejected. Then it touches `last_seen_at` when that is ≥ 1 minute old.
- `POST /api/admin/auth/logout` marks the current record `signed-out`.
- Retention: a hosted service runs hourly. It deletes records whose `revoked_at` or `expires_at` is older than `Admin:Security:SessionRetentionDays` (default **30**), using `TimeProvider`. Expose the cleanup as an internal method so tests can call it.
- Put the logic in one internal service (for example `AdminSessionStore`): create, touch, get, list active, revoke, revoke others, revoke all, cleanup. Endpoints and the cookie handler call it.

## API

Session DTO: `{ id, createdAt, lastSeenAt, expiresAt, ip, browser, userAgent, signInMethod, rememberMe, isCurrent }`. `browser` uses the existing `AdminAccountEmails.DescribeBrowser` (move it to a shared internal helper if needed). The current session comes first, then the rest by `lastSeenAt` descending.

| Method | Path | Permission | Success | Audit |
|---|---|---|---|---|
| GET | `/api/admin/account/sessions` | signed in | the caller's active sessions | — |
| DELETE | `/api/admin/account/sessions/{id:guid}` | signed in | 204 | `account.sessions.revoke` (target: user; note: browser + IP) |
| POST | `/api/admin/account/sign-out-others` (exists) | signed in | 204: revokes all other records (`revoked-others`); **no longer changes the security stamp** | `account.sign-out-others` (exists) |
| GET | `/api/admin/users/{id:guid}/sessions` | `users.advanced` | that user's active sessions (`isCurrent` true only for the caller's own current session) | — |
| DELETE | `/api/admin/users/{id:guid}/sessions/{sessionId:guid}` | `users.advanced` + R10 (`CheckManageAsync`) | 204 | `users.sessions.revoke` |
| POST | `/api/admin/users/{id:guid}/revoke-sessions` (exists) | `users.write` | 204: additionally revokes all records (`revoked-all`); keeps the stamp update | exists |

- A session that is unknown, already inactive, or belongs to someone else gives 404 ProblemDetails `"Session not found."`
- Ending your **current** session through DELETE gives 400 ProblemDetails `"Use Sign out to end the session you are using."`
- R10: managing a user whose permissions you don't all hold gives 403. This matches the existing user-page actions.

## UI

- **My account**: a section **"Where you're signed in"** (a table on wide screens, a stacked list on narrow ones).
  - Each row shows the browser (for example "Chrome on Windows"), a **"This device"** badge on the current one, the IP, the sign-in method, "Signed in" (date/time), "Last active" (relative, for example "3 minutes ago"), and "Stays signed in" when `rememberMe`.
  - Every row except the current one has a **Sign out** action with a ConfirmDialog, then refreshes the list and shows a success notice.
  - The existing "Sign out other sessions" button moves into this section, renamed **"Sign out all other devices"**. It is disabled when there are no other sessions.
- **User page** (`users.advanced`): a **Sessions** section with the same list and a **Sign out** per row (hidden when the caller can't manage the user, i.e. 403). The existing "End all sessions" action stays.
- Empty state: "No other active sessions."
- Use Arcline components and the existing patterns (`UserPasskeysSection` is the closest model).

## Tests

- **Backend (integration, Postgres):**
  - Sign in twice as the same user (two cookie jars). Revoke session A from B, then A's next request gets 401 while B keeps working.
  - Logout marks the record `signed-out`.
  - `sign-out-others` ends the others and keeps the current one.
  - Change password keeps the current session (the record stamp is updated) and others disappear from the list.
  - A cookie without `atya.session-id` gives 401.
  - DELETE current gives 400; another user's session gives 404.
  - Admin list and revoke, R10 403, `users.advanced` 403, audit entries.
  - `revoke-sessions` revokes records.
  - `last_seen_at` throttling with a fake `TimeProvider`; idle and expired sessions are not listed.
  - Retention cleanup.
  - Every sign-in method (password, two-factor, recovery code, passkey where existing tests sign in that way) creates a record with the right `sign_in_method`.
- **E2E:** two browser contexts as the same user. Context B sees two sessions on My account and signs out A. A's next navigation lands on the sign-in page. Also axe on My account with the sessions section.
