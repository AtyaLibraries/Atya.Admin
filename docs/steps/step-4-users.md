# Step 4 — Users module: contract

Shared by the backend (#5 sub-issues 4.1, 4.2) and the frontend (4.3, 4.4) so both can be built in parallel.
Change this file only through the coordinator.

## Module

- Project `src/Atya.Admin.Users`, namespace `Atya.Admin.Users`, class `UsersModule : IAdminModule`.
- Module id `users`, display name `Users`. Users stay in the existing `identity` schema (Identity tables) — no new schema, no new migration.
- Permissions: `users.read` ("View users"), `users.write` ("Manage users", `IsDangerous: true`).
- Navigation: `NavigationItem("users.list", "Users", "/users", Icon: "users", Group: "Access", Order: 10, Permission: "users.read")`.
- Registered in the demo host: `admin.AddModule<UsersModule>()`.

## API (`/api/admin/users`, JSON camelCase, state-changing calls need header `X-Atya-Admin: 1`)

| Method | Path | Permission | Body | Success |
|---|---|---|---|---|
| GET | `/` | `users.read` | query: `page` (default 1), `pageSize` (default 20, max 100), `search` (matches email or display name, case-insensitive), `sort` = `email` \| `displayName` \| `createdAt` (default `createdAt`), `dir` = `asc` \| `desc` (default `desc` for createdAt, else `asc`) | 200 `UserPage` |
| GET | `/{id}` | `users.read` | — | 200 `User` |
| POST | `/` | `users.write` | `{ email, displayName, password }` | 201 `User`, `Location: /api/admin/users/{id}` |
| PUT | `/{id}` | `users.write` | `{ email, displayName }` | 200 `User` |
| POST | `/{id}/disable` | `users.write` | — | 204 |
| POST | `/{id}/enable` | `users.write` | — | 204 |
| POST | `/{id}/reset-password` | `users.write` | `{ newPassword }` | 204 |

```ts
type User = {
  id: string;            // Guid
  email: string;
  displayName: string;
  createdAt: string;     // ISO 8601
  isDisabled: boolean;   // disabled by an admin
  isLockedOut: boolean;  // temporarily locked after failed sign-ins (not disabled)
  roles: string[];       // role names, sorted
};

type UserPage = {
  items: User[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
};
```

### Errors (all `application/problem+json`)

- **400 validation** — ValidationProblemDetails: `{ title, status: 400, errors: { "<field>": ["message", ...] } }`. Field keys are camelCase request property names (`email`, `displayName`, `password`, `newPassword`, `pageSize`, `sort`, ...). Rules:
  - `email` required, valid address, max 256, unique (case-insensitive) → `"This email is already in use."`
  - `displayName` required, max 100, trimmed.
  - `password` / `newPassword`: the platform password policy (min 12, 4 unique characters); Identity's messages go under that field.
- **400 rule** — plain ProblemDetails with `detail` for business rules:
  - disabling yourself → `"You cannot disable your own account."`
  - disabling the last enabled `super-admin` → `"At least one enabled super-admin must remain."`
- **404** — unknown id.
- **401 / 403** — as everywhere in the platform.

### Behaviour

- **Disable**: `LockoutEnabled = true`, `LockoutEnd = DateTimeOffset.MaxValue`, security stamp updated so existing sessions end. **Enable**: `LockoutEnd = null`, failed-access count reset.
- Sign-in of a disabled user returns 401 with detail `"This account is disabled."` (temporary lockout keeps its current message).
- The cookie's security stamp is validated at least every minute (`SecurityStampValidatorOptions.ValidationInterval`), so disable and password reset end other sessions quickly.
- **Reset password**: admin sets a new password (no email flow); security stamp updated.
- Creating a user sets `EmailConfirmed = true`, `CreatedAt = TimeProvider.GetUtcNow()`, no roles (roles come in Step 5).

## UI

- Routes: `/users` (list), `/users/new` (create), `/users/:id` (details + edit).
- List: search box (debounced), sortable Email / Display name / Created columns, status badge (Active / Disabled / Locked), paging, empty / loading / error states. Paging, sort and search live in the URL query string.
- Write actions (New user, Edit, Disable/Enable, Reset password) only shown with `users.write`; the server still enforces.
- Disable asks for confirmation. Field errors from a 400 `errors` object are shown under the matching field; `detail` of other problems shows in an Alert.
