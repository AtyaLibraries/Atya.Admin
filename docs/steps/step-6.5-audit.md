# Step 6.5 — Audit log: contract

One append-only log answering **who did what, to whom, when, from where, and with what result**.
Covers the feature review's role-assignment, claim, status, password-reset, setting and sign-in history.
Shared by the backend and the frontend session. Change this file only through the coordinator.

## 1. Every admin write is audited — enforced at startup (core)

- Endpoint metadata `AdminAuditAction(string Name)` and extension `.Audited("users.disable")` (like `RequirePermission`).
- **ADM0014**: a state-changing endpoint (any method other than GET/HEAD/OPTIONS) under `/api/admin` without `.Audited(...)` → startup error (checked with ADM0006/ADM0009 in `AdminEndpointValidator`). Action names: lowercase dotted, first segment = module id, or `auth.` / `account.` for the platform's own endpoints.
- An endpoint filter on the admin API group records one entry **after** every audited endpoint runs, whatever the result:
  - `action`, `moduleId` (null for platform endpoints), `outcome` = `succeeded` (2xx) / `failed` (anything else), `statusCode`,
  - actor: signed-in user id + email (for `auth.login`: the attempted email, actor id only on success),
  - `ip` (connection remote address; honours forwarded headers only if the host configured them), `userAgent` (max 512 chars), `traceId`,
  - target and changes from `IAdminAuditContext` (below).
- **Never** recorded: request or response bodies, passwords, tokens, security stamps, password hashes. Only what handlers put in the context.
- Requests rejected before the endpoint runs (401/403 by authorization, missing `X-Atya-Admin` header) are not recorded.
- If writing the entry fails, the request still completes; the failure is logged at Error level.
- Core `IAdminAuditLog` (record + no-op default) and scoped `IAdminAuditContext`:
  - `Target(string type, string id, string? label)` — e.g. `("user", id, email)`, `("role", id, name)`, `("setting", key, displayName)`.
  - `Change(string field, object? oldValue, object? newValue)` — small JSON-serialisable values only.
  - `Note(string text)` — short free text, e.g. "Password reset by an administrator".

## 2. Action names to add (existing endpoints)

| Area | Actions |
|---|---|
| Auth / account | `auth.login`, `auth.logout`, `account.profile`, `account.change-password`, `account.sign-out-others` |
| Users | `users.create`, `users.update`, `users.delete`, `users.disable`, `users.enable`, `users.reset-password`, `users.revoke-sessions`, `users.unlock`, `users.account.update`, `users.claims.add`, `users.claims.replace`, `users.claims.remove` |
| Access | `access.roles.create`, `access.roles.update`, `access.roles.delete`, `access.roles.duplicate`, `access.users.roles.update` |
| Settings | `settings.update`, `settings.reset` |

Handlers enrich the context with a target and changes, e.g. `users.update` → email/displayName old→new; `users.disable` → `isDisabled false→true`; `access.roles.update` → name, `permissionsAdded`, `permissionsRemoved`; `access.users.roles.update` → `rolesAdded`, `rolesRemoved`; `settings.update` → old→new value; `users.reset-password` / `account.change-password` → a note only, never values.

## 3. Audit module (`src/Atya.Admin.Audit`, id `audit`)

- Permission `audit.read` ("View the audit log"). Navigation: `NavigationItem("audit.log", "Audit log", "/audit", Icon: "scroll-text", Group: "Platform", Order: 60, Permission: "audit.read")`.
- Replaces the no-op `IAdminAuditLog`. `AuditDbContext`, schema **`audit`**, migration **`InitialAudit`**, registered as an `IAdminModuleDatabase`.
- Table `audit_entries`: `id` bigint identity PK, `occurred_at` timestamptz, `action` text, `module_id` text null, `outcome` text, `status_code` int, `actor_id` uuid null, `actor_email` text null, `target_type` text null, `target_id` text null, `target_label` text null, `changes` jsonb null (`[{ field, old, new }]`), `note` text null, `ip` text null, `user_agent` text null, `trace_id` text null. Indexes: `occurred_at`, `actor_id`, `(target_type, target_id)`, `action`.
- Append-only: no update or delete endpoints. Rows are removed only by retention.
- Setting `audit.retention.days` — "Keep entries for (days)", Integer, default 365, min 7, max 3650, group "Retention". A hosted service deletes older entries once a day (first run shortly after startup), using `TimeProvider` and `IAdminSettings`.

### API (`/api/admin/audit`, `audit.read`)

```ts
type AuditEntry = {
  id: number; occurredAt: string; action: string; moduleId: string | null;
  outcome: "succeeded" | "failed"; statusCode: number;
  actorId: string | null; actorEmail: string | null;
  targetType: string | null; targetId: string | null; targetLabel: string | null;
  changes: { field: string; old: unknown; new: unknown }[] | null; note: string | null;
  ip: string | null; userAgent: string | null; traceId: string | null;
};
```

| Method | Path | Query | Success |
|---|---|---|---|
| GET | `/` | `page`, `pageSize` (default 50, max 200), `search` (actor email, target label, action — case-insensitive contains), `action`, `outcome`, `actorId`, `targetType` + `targetId`, `from`, `to` (ISO) | 200 `{ items: AuditEntry[], pageNumber, pageSize, totalCount, totalPages }`, newest first |
| GET | `/{id}` | — | 200 `AuditEntry`, 404 unknown |
| GET | `/actions` | — | 200 `string[]` — every audited action name known at startup, sorted (for the filter) |

- Invalid query values → 400 field errors (`pageSize`, `outcome`, `from`, `to`, `from` after `to`).

## 4. UI

- `frontend/admin/src/modules/audit`, route `/audit` (`audit.read`): DataTable — time, actor, action, target, outcome badge (Succeeded/Failed), IP; filters: search, action select (from `/actions`), outcome select, from/to date inputs; all in the URL query; pagination. Row click → **details dialog** with every field and a changes table (field, old → new; JSON for complex values).
- User page: **Activity** section (with `audit.read`): the last 10 entries where the user is the target (`targetType=user&targetId=`) + "View all in Audit log".
- Role page: **History** section (with `audit.read`): last 10 entries for `targetType=role&targetId=` + "View all".
- Settings history dialog stays as it is (settings keep their own history).

## 5. Tests (backend)

- Startup: ADM0014 for an unaudited write endpoint; audited endpoints pass.
- **Sweep**: every audited endpoint in the app produces exactly one entry when called by a super-admin (any outcome), listed from the endpoint data source like the 403 sweep.
- Login success and failure entries (failure has no actor id, has the attempted email); no entry ever contains the test password string (scan the table).
- Enrichment for at least: users.update, users.disable, access.roles.update, access.users.roles.update, settings.update.
- API: filters, paging, ordering, 400s, 404, 403 without `audit.read`; retention deletes entries older than the setting (fake `TimeProvider`).
