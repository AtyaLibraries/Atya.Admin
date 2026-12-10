# Step 11 — Dashboard and security report: contract

Home becomes a dashboard: users, sign-ins, failed sign-ins and what needs attention. A new **Security report** page lists the accounts and roles behind the numbers.
Two parallel pieces: **backend** (Audit and Users modules) and **UI** (Home, report page, e2e).
Change this file only through the coordinator.

## Shape

- **No new package and no new table.** The Audit module serves sign-in numbers from `audit.audit_entries`. The Users module serves user numbers and the report from Identity data.
- Home calls each module's endpoint separately. A panel appears only when its module is installed and the user holds its permission, and one failing panel never hides the others.
- Everything is read-only. The server never returns secrets, tokens, security stamps or password hashes.

## Definitions (used by both parts)

| Term | Meaning |
|---|---|
| **Sign-in** | Audit entry with outcome `succeeded` **and an actor id**, from an action that signs someone in: `auth.login`, `auth.login.two-factor`, `auth.login.passkey`, and accepting an invitation if that signs the user in. A correct password that still needs a two-factor code has no actor id, so it is not a sign-in. Never count `auth.login.passkey.options`. |
| **Failed sign-in** | Audit entry of `auth.login`, `auth.login.two-factor` or `auth.login.passkey` with status code **401**. Empty-form answers (400) don't count. |
| **Disabled** | The platform's existing definition (`IsDisabled`, locked out forever). Reuse it; don't write a second one. |
| **Pending invitation** | `InvitedAt` is set and the user has no password. |
| **Admin** | An enabled user, not a pending invitation, who is in `super-admin` or in a role that grants `admin.access`. Compute it from roles, **not** from `IAdminPermissionService`, which returns nothing for a super-admin held back by `RequireTwoFactorForSuperAdmins`. |
| **Without two-factor** | `TwoFactorEnabled` is false and the user has no passkey. |
| **Unused account** | Enabled, not a pending invitation, and `LastSignInAt ?? CreatedAt` is older than the setting `users.security.unused-days`. |
| **Locked account** | Temporarily locked out right now; disabled accounts are not listed. |
| **Unused role** | A role with no members, except `super-admin`. |

## Audit module

`GET /api/admin/audit/sign-ins?days=14&timeZone=Europe/Berlin` — permission `audit.read`

```json
{
  "timeZone": "Europe/Berlin",
  "days": [{ "date": "2026-12-10", "signIns": 12, "failed": 3 }],
  "topFailed": [{ "email": "x@example.com", "count": 9, "lastAt": "2026-12-10T08:00:00Z" }]
}
```

- `days`: 1–30, default 14. One row per calendar day in `timeZone`, oldest first, ending today, **including days with zero**. Days older than the audit retention setting are left out rather than shown as zero.
- `timeZone`: an IANA id, default `UTC`. Invalid values give field errors: `days` → `"Days must be between 1 and 30."`, `timeZone` → `"Unknown time zone."`
- `topFailed`: at most 5 attempted emails over the same period, most failures first, grouped case-insensitively; entries without an email are left out.
- Aggregate in the database; never load the entries into memory. Use `TimeProvider`. Handle daylight-saving days correctly.

## Users module

New permission **`users.security.read`**, "View the security report" (`IsDangerous: true`, because it shows which accounts are weakly protected). New setting **`users.security.unused-days`**, "Unused after (days)", Integer, default 90, min 7, max 3650, group "Security report". New navigation item `users.security`, "Security report", `/security-report`, icon `shield-alert`, group `Access`, after Roles.

| Method | Path | Permission | Result |
|---|---|---|---|
| GET | `/api/admin/users/summary` | `users.read` | `{ total, enabled, disabled, pendingInvitations }`, where enabled + disabled + pendingInvitations = total (disabled wins over pending) |
| GET | `/api/admin/users/security-report` | `users.security.read` | `{ adminsWithoutTwoFactor, unusedAccounts, lockedAccounts, unusedRoles, unusedDays }` (counts) |
| GET | `/api/admin/users/security-report/{section}` | `users.security.read` | A page of rows. `section` is `admins-without-two-factor`, `unused-accounts`, `locked-accounts` or `unused-roles`; anything else is 404 `"Unknown report section."` |

- Query `page` and `pageSize` (default 20, max 100), with the same paging shape and errors as the Users list.
- User rows: `{ id, email, displayName, roles, createdAt, lastSignInAt, lockoutEnd }` (`lockoutEnd` only for locked accounts, otherwise null).
- Role rows: `{ id, name, description }`.
- Order: admins by email; unused by longest unused first; locked by lockout end, soonest last; roles by name. Always add a tie-breaker on id.
- The count and the list of a section must use the **same query**. Filter and page in the database, and avoid one query per row.

## UI

**Home** (heading stays `Home`, welcome line stays)
1. **Number cards**:
   - Users (total, with disabled and pending below) → `/users`
   - Sign-ins today and Failed sign-ins today → `/audit` with matching filters where the Audit page supports them
   - Admins without two-factor and Unused accounts → the report section
2. **Sign-ins per day**: the last 14 days, sign-ins and failed sign-ins, in the browser's time zone.
   - Plain SVG or HTML with Arcline tokens; **no new npm dependency**.
   - The CSP forbids inline `style` attributes in markup, so use SVG attributes and CSS classes. Check the console for CSP errors.
   - A legend, values on hover and keyboard focus, and a visually hidden or toggled data table with the same numbers. Don't rely on colour alone. Must work in light, dark and compact.
3. **Most failed sign-ins**: the `topFailed` list, or "No failed sign-ins in this period."
4. **Recent activity**: the 5 newest entries from the existing `GET /audit?pageSize=5`, linking to the audit log.
5. **Installed modules**: the existing panel, moved to the bottom.

Someone without any of these permissions sees the welcome line and Installed modules, as today. Each panel has its own loading, error (with Retry) and empty state.

**Security report** (`/security-report`, permission `users.security.read`)
- One panel per section with its count, a one-line explanation of what to do, the table and paging. Each section has an anchor id equal to its `section` name, used by the Home cards.
- User rows link to the user page when the caller has `users.read`; role rows link to the role page when the caller has `access.roles.read`.
- Good empty states, for example "Every admin uses two-factor or a passkey."

## Tests

- **Backend (integration, Postgres)**
  - Sign-ins: each sign-in method counted once; a two-factor sign-in counts once, not twice; wrong password, wrong code and failed passkey counted as failed; 400 not counted.
  - Day boundaries in a non-UTC zone and on a daylight-saving change; zero days present; retention shorter than `days`.
  - `topFailed` grouping, order and limit; both validation errors; 403 without `audit.read`.
  - Summary numbers add up, with each kind of user.
  - Every report section: who is in and who is out, including a passkey-only admin, a super-admin while `RequireTwoFactorForSuperAdmins` is on, a role granting `admin.access`, a disabled user, a pending invitation, a never-signed-in user, an expired lockout, and the unused-days setting changed.
  - Counts equal list totals; paging; unknown section 404; 403 with only `users.read`.
- **E2E**
  - After a failed and a successful sign-in, Home shows the cards and the chart with non-zero numbers.
  - A card opens the matching report section, and an admin without two-factor is listed there.
  - axe on Home and on the Security report.

## Docs

README: add both endpoints' purpose, the new permission and setting to the module sections.
