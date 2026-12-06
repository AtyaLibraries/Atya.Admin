# Step 4 extras (2) — account internals and user claims: contract

Builds on [step-4-users.md](step-4-users.md) and [step-4b-user-extras.md](step-4b-user-extras.md).
Owner request: see and change every column of `AspNetUsers` and the rows of `AspNetUserClaims` from the admin.
Change this file only through the coordinator.

## Access: a permission, not a hard-coded role

- New permission **`users.advanced`** — "View and edit account internals", `IsDangerous: true`, declared by `UsersModule`.
- `super-admin` holds it automatically (it holds every permission). In Step 5 any role can be given it.
- Everything below requires `users.advanced`; plain `users.read` / `users.write` users don't see these sections.

## Every `AspNetUsers` column

| Column | In admin | How |
|---|---|---|
| Id, CreatedAt, LastSignInAt | view | |
| DisplayName, Email | edit | existing `PUT /users/{id}` |
| UserName, NormalizedUserName, NormalizedEmail | view | derived from Email by Identity — editing them by hand would break sign-in |
| EmailConfirmed, PhoneNumberConfirmed | edit | checkbox |
| PhoneNumber | edit | optional |
| TwoFactorEnabled | view; can be **turned off** | turning it on needs the user's authenticator app (Step 7, #33) |
| LockoutEnabled, AccessFailedCount | edit | |
| LockoutEnd | edit (date/time or empty) | "disabled" (`9999-12-31`) stays with Disable/Enable |
| ConcurrencyStamp | view | sent back on save so two admins can't overwrite each other |
| PasswordHash | **never shown** | only "Has password: yes/no"; change it with Reset password |
| SecurityStamp | **never shown** | change it with "Sign out everywhere" |

## API (`/api/admin/users/{id}/...`, all `users.advanced`, header `X-Atya-Admin: 1` on writes)

### `GET /account` → 200 `UserAccount`

```ts
type UserAccount = {
  id: string; displayName: string; createdAt: string; lastSignInAt: string | null;
  userName: string; normalizedUserName: string; email: string; normalizedEmail: string;
  emailConfirmed: boolean; phoneNumber: string | null; phoneNumberConfirmed: boolean;
  twoFactorEnabled: boolean; lockoutEnabled: boolean; lockoutEnd: string | null; accessFailedCount: number;
  hasPassword: boolean; isDisabled: boolean; concurrencyStamp: string;
};
```

### `PUT /account` → 200 `UserAccount`

Body: `{ concurrencyStamp, emailConfirmed, phoneNumber, phoneNumberConfirmed, twoFactorEnabled, lockoutEnabled, lockoutEnd, accessFailedCount }`

- `concurrencyStamp` differs from the stored one → **409** ProblemDetails, detail `"Someone else changed this user. Reload and try again."`
- `phoneNumber`: optional (empty → null), max 32, only digits, spaces, `+ - ( )` → field error `phoneNumber`.
- `twoFactorEnabled: true` while it is off → field error `twoFactorEnabled`: `"Two-factor sign-in can only be turned on by the user."`. Turning it off also resets the authenticator key.
- `accessFailedCount`: 0 … platform max failed attempts (5) → field error `accessFailedCount`.
- `lockoutEnd`: null or a date before year 9999 → else field error `lockoutEnd`: `"Use Disable to lock an account permanently."`. On a disabled user, `lockoutEnd` must stay as it is (→ same field error otherwise).
- Setting a future `lockoutEnd` on **yourself** → 400 rule `"You cannot lock your own account."`; on the **last enabled super-admin** → 400 rule `"At least one enabled super-admin must remain."`.
- When a future `lockoutEnd` is set, or two-factor is turned off, update the security stamp (ends sessions).

### Claims

```ts
type UserClaim = { type: string; value: string; isReserved: boolean };
```

| Method | Path | Body | Success |
|---|---|---|---|
| GET | `/claims` | — | 200 `UserClaim[]` sorted by type, value |
| POST | `/claims` | `{ type, value }` | 201 `UserClaim` |
| PUT | `/claims` | `{ currentType, currentValue, type, value }` | 200 `UserClaim` |
| POST | `/claims/remove` | `{ type, value }` | 204 |

- `type`: required, max 256, no whitespace. `value`: required, max 1024.
- Duplicate `(type, value)` → field error `value`: `"This claim already exists."`. Unknown current/removed claim → 404.
- **Reserved types** (shown with `isReserved: true`, cannot be added, changed or removed → field error `type`: `"This claim type is managed by the platform."`): anything starting with `atya.` (incl. `atya.permission`, see decision #32), `ClaimTypes.Role`, `ClaimTypes.NameIdentifier`, `ClaimTypes.Name`, `ClaimTypes.Email`, `AspNet.Identity.SecurityStamp`, `amr`.
- User claims never grant admin permissions — those come only from roles (`IAdminPermissionService`). Say so in the UI.
- Implement with `UserManager` (`GetClaimsAsync`, `AddClaimAsync`, `ReplaceClaimAsync`, `RemoveClaimAsync`); no new DbContext, no migration.

## UI (user page `/users/:id`)

- Two new sections after the existing ones, shown only with `useCan("users.advanced")`:
  - **Account** — read-only list of the view-only columns (ids, normalized names, has password, concurrency stamp in small mono text) and a form for the editable ones (checkboxes, phone, lockout end as local date/time with "Clear", failed count). 409 → Alert with a "Reload" button. Field and rule errors as elsewhere.
  - **Claims** — DataTable of type / value / "Platform" badge for reserved rows; add form; edit and remove (with ConfirmDialog) only on non-reserved rows; a note that claims don't grant admin permissions.
- `users.advanced` is mapped in the frontend like the other permissions (no new route).
