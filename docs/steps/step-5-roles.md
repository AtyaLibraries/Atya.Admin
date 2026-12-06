# Step 5 — Roles and permissions: contract

Shared by the backend (5.1–5.3 backend) and the frontend (5.1–5.3 UI). Change this file only through the coordinator.
Decision #32: **permissions come only through roles.** `AspNetUserClaims` is never read for permissions.

## Module

- Project `src/Atya.Admin.Access`, namespace `Atya.Admin.Access`, class `AccessModule : IAdminModule`, id **`access`**, display name `Access`.
- Permissions:
  - `access.roles.read` — "View roles"
  - `access.roles.write` — "Manage roles", `IsDangerous: true`
  - `access.roles.assign` — "Assign roles to users", `IsDangerous: true`
- Navigation: `NavigationItem("access.roles", "Roles", "/roles", Icon: "shield", Group: "Access", Order: 20, Permission: "access.roles.read")`.
- Registered in the demo host after `UsersModule`. Uses `RoleManager<AdminRole>` / `UserManager<AdminUser>` and the existing `atya.permission` role claims — no new schema, no migration.
- Permission changes take effect on the next request (`IAdminPermissionService` reads the database per request); no security stamp change needed.

## Who may do what (anti-escalation rules)

"You hold P" = P is in your granted set (`IAdminPermissionService`). The `super-admin` role counts as holding **every** declared permission.

| # | Rule | Error (400 ProblemDetails `detail`, unless marked field) |
|---|---|---|
| R1 | Adding or removing a permission on a role requires that you hold that permission. | `"You can only grant or remove permissions you hold: {names}."` (names comma-separated, sorted) |
| R2 | Renaming or deleting a role requires that you hold all of its permissions. | `"You can only change roles whose permissions you all hold."` |
| R3 | The built-in `super-admin` role cannot be renamed, deleted or have permissions edited. | `"The built-in super-admin role cannot be changed."` |
| R4 | Assigning or removing a role on a user requires that you hold all of that role's permissions (for `super-admin`: you must be a super-admin). | `"You can only assign or remove roles whose permissions you all hold."` |
| R5 | You cannot change your own roles. | `"You cannot change your own roles."` |
| R6 | The last enabled super-admin cannot lose the `super-admin` role. | `"At least one enabled super-admin must remain."` (same text as Step 4) |
| R7 | A role permission change that would leave **you** without `admin.access` is refused. | `"This change would remove your own admin access."` |
| R8 | Only declared permissions can be granted. | field `permissions`: `"Unknown permission: {name}."` |
| R9 | Role name: required, trimmed, max 64, letters/digits/space/`-`/`_`; unique (case-insensitive); `super-admin` reserved. | field `name`: `"Enter a role name."`, `"Role name must be at most 64 characters."`, `"Use only letters, digits, spaces, - and _."`, `"A role with this name already exists."` |

**R10 (Users module):** every write on another user (edit, disable, enable, reset password, revoke sessions, unlock, account internals, claims, delete) requires that you hold every permission the target holds; a super-admin target needs a super-admin caller. Error (400): `"You can only manage users whose permissions you all hold."` Checked after 404 and before the other rules; acting on yourself passes. Reads and `/api/admin/account/*` are unaffected.

Stale permission claims on a role (a permission no longer declared by any module) are returned in `unknownPermissions`, shown in the UI, and dropped on the next save (removing them needs no R1 check).

## API (`/api/admin/access`, JSON camelCase, writes need `X-Atya-Admin: 1`)

```ts
type Role = {
  id: string; name: string; isBuiltIn: boolean;     // isBuiltIn: super-admin
  permissions: string[];                            // sorted; for super-admin: every declared permission
  unknownPermissions: string[];                     // stale claims, sorted
  userCount: number;
  concurrencyStamp: string;
};
type RoleRef = { id: string; name: string; isBuiltIn: boolean };
```

| Method | Path | Permission | Body | Success |
|---|---|---|---|---|
| GET | `/roles` | `access.roles.read` | — | 200 `Role[]` (built-in first, then by name) |
| GET | `/roles/{id}` | `access.roles.read` | — | 200 `Role` |
| POST | `/roles` | `access.roles.write` | `{ name, permissions }` | 201 `Role`, `Location` |
| PUT | `/roles/{id}` | `access.roles.write` | `{ name, permissions, concurrencyStamp }` — replaces the whole set | 200 `Role` |
| DELETE | `/roles/{id}` | `access.roles.write` | — | 204 (users lose the role) |
| GET | `/users/{userId}/roles` | `access.roles.read` | — | 200 `RoleRef[]` |
| PUT | `/users/{userId}/roles` | `access.roles.assign` | `{ roleIds }` — replaces the user's roles | 200 `RoleRef[]` |

- Unknown role or user → 404 ProblemDetails. Stale `concurrencyStamp` → 409 `"Someone else changed this role. Reload and try again."`.
- Rules apply only to what changes (an unchanged permission or role in the new set is not re-checked).

### Users list role filter (Users module)

- `GET /api/admin/users?role={roleName}` — only users holding that role; unknown role → empty page. Combines with search, sort, paging.

## UI

- `frontend/admin/src/modules/access` registered in the registry; routes `/roles` (list), `/roles/new`, `/roles/:id` — `access.roles.read` (create/edit/delete actions need `access.roles.write`).
- **Role list**: DataTable with Name (+ "Built-in" badge), Permissions count, Users count.
- **Role page**: name field and a **permission matrix**: one Panel per module (group by the permission name's first segment; module display name from the manifest's `modules`, `admin` → "Platform"), a checkbox per permission with its display name and a "Dangerous" badge. Checkboxes for permissions you don't hold are disabled with the hint "You don't hold this permission". Adding any dangerous permission asks for confirmation on save. `super-admin` is read-only with a note. Stale permissions listed with a note. Delete with ConfirmDialog showing the user count. 409 → Alert with Reload.
- **User page** (`/users/:id`): a **Roles** section from the access module (export a component, render it when `useCan("access.roles.read")`): checkbox list of roles; editable with `access.roles.assign`; roles you can't assign disabled with a hint; on your own user the section is read-only ("You cannot change your own roles."). Save → refresh the user.
- **Users list**: a role filter (select, "All roles" default) shown when `useCan("access.roles.read")`, kept in the URL as `role`.
- Permission checks in the UI mirror R1/R4 using the signed-in user's permissions from `useAuth` (super-admin = all); the server is the authority.
