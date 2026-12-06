# Step 5 extras — effective permissions, role members, description, duplicate, delete user: contract

Builds on [step-5-roles.md](step-5-roles.md) (rules R1–R9) and [step-4-users.md](step-4-users.md). Change this file only through the coordinator.

## 5.5 Effective permissions with source (Access module)

- `GET /api/admin/access/users/{userId}/effective-permissions` — `access.roles.read` — 200 `EffectivePermission[]`, sorted by name; 404 unknown user.

```ts
type EffectivePermission = {
  name: string; displayName: string; isDangerous: boolean;
  sources: string[];   // role names that grant it, sorted; a super-admin gets "super-admin" on every permission
};
```

- Only declared permissions; stale role claims are ignored. Same result as `IAdminPermissionService` (test it).
- UI: **Effective permissions** section on the user page (after Roles), shown with `access.roles.read`: grouped by module like the matrix, each row shows the display name, a "Dangerous" badge and its source roles as small badges. Empty → "This user has no permissions."

## 5.6 Role members (UI only)

- Role page shows **Members**: the first 10 users from `GET /api/admin/users?role={name}&pageSize=10` with a "View all in Users" link to `/users?role={name}`. Shown only with `users.read` (otherwise just the count).

## 5.7 Role description and duplicate role (Access module + core)

- `AdminRole.Description` (`string?`, max 256) + EF migration **`AddRoleDescription`** in schema `identity` (`src/Atya.Admin.AspNetCore/Identity/Migrations`).
- `Role` gains `description: string | null`; `POST /roles` and `PUT /roles/{id}` accept optional `description` (trimmed, empty → null, max 256 → field error `description`: `"Description must be at most 256 characters."`). The super-admin role's description is fixed: `"Built-in role that holds every permission."` (returned, not stored; R3 still forbids edits).
- `POST /api/admin/access/roles/{id}/duplicate` — `access.roles.write` — body `{ name }` — 201 `Role` with the same permissions and description, `Location` header.
  - R3: duplicating `super-admin` → `"The built-in super-admin role cannot be changed."`
  - R2: you must hold all of the source role's permissions → `"You can only change roles whose permissions you all hold."`
  - R9 on `name`. Stale permissions are not copied. 404 unknown role.
- UI: description field on the role page and a line under the name in the list; **Duplicate** action (asks for the new name, defaults to `"{name} copy"`) → opens the new role.

## 5.8 Unused role badge (UI only)

- Roles list and role page show an "Unused" badge when `userCount === 0` (not for `super-admin`).

## 5.9 Delete user (Users module)

- New permission **`users.delete`** — "Delete users", `IsDangerous: true`, declared by `UsersModule`.
- `DELETE /api/admin/users/{id}` — `users.delete` — 204. Uses `UserManager.DeleteAsync` (removes the user's claims, roles, logins and tokens).
  - Yourself → 400 rule `"You cannot delete your own account."`
  - Last enabled super-admin → 400 rule `"At least one enabled super-admin must remain."`
  - 404 unknown id.
- UI: **Delete user** in a danger zone at the bottom of the user page, only with `users.delete`; ConfirmDialog that requires typing the user's email exactly; after success go to `/users` with a success message.
