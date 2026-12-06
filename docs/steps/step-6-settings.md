# Step 6 — Settings: contract

Typed application settings that modules declare and administrators change, with history. First module with its **own schema** (`settings`).
Shared by the backend and the frontend session. Change this file only through the coordinator.

## 1. Declaring settings (core, `src/Atya.Admin.AspNetCore`)

- `IAdminContributions.Setting(SettingDefinition definition)`.

```csharp
public enum SettingType { String, Text, Integer, Boolean, Choice }

public sealed record SettingDefinition(
    string Key,                 // {moduleId}.{group}.{name}, lowercase dot/kebab segments, e.g. "users.list.default-page-size"
    string DisplayName,
    SettingType Type,
    object? DefaultValue,       // string for String/Text/Choice, long for Integer, bool for Boolean; null allowed only when !Required
    string? Description = null,
    string Group = "General",   // heading inside the module's section on the page
    bool Required = true,
    int? MaxLength = null,      // String/Text (default 200 for String, 2000 for Text)
    long? Min = null, long? Max = null,      // Integer
    IReadOnlyList<string>? Options = null,   // Choice: allowed values
    string? Permission = null); // extra permission needed to change this setting (on top of settings.write); must be declared
```

- Manifest gains `Settings` (definitions + declaring module id) for the server; the UI gets definitions from the settings API, not the manifest.
- New startup errors (`AdminErrorIds`, README table):
  - **ADM0011** invalid setting key: wrong format, doesn't start with its module id, or looks like a secret — any segment containing `password`, `secret`, `token`, `apikey`, `api-key`, `connectionstring`, `connection-string`, `private-key` (secrets belong in configuration / user secrets / a vault, never in settings).
  - **ADM0012** duplicate setting key.
  - **ADM0013** invalid setting definition: default fails the setting's own validation, Choice without options, `Min > Max`, wrong default type, or `Permission` not declared.
- Reading values from any module: `IAdminSettings` (core, public):
  - `ValueTask<T> GetAsync<T>(string key, CancellationToken ct = default)` — the stored value, or the default. Unknown key → `KeyNotFoundException`.
  - Core registers a default implementation that returns defaults; the Settings module replaces it with the database-backed one (in-memory cache, invalidated on every write; single-instance — note in README).

## 2. Module databases (core)

- `IAdminModuleDatabase { string Schema { get; } Task MigrateAsync(CancellationToken ct); }` — modules register implementations; `AdminStartupService` runs them after the identity migration whenever migrations run (Development by default, `Admin:Database:ApplyMigrationsOnStartup`).
- Module DbContexts reuse the platform's `NpgsqlDataSource` (expose a small public helper, e.g. `AdminDatabase.Configure(DbContextOptionsBuilder, IServiceProvider, string schema)`, that sets the data source and the history table `{schema}.__ef_migrations_history`).

## 3. Settings module (`src/Atya.Admin.Settings`, id `settings`)

- Permissions: `settings.read` ("View settings"), `settings.write` ("Change settings", `IsDangerous: true`).
- Navigation: `NavigationItem("settings.list", "Settings", "/settings", Icon: "settings", Group: "Platform", Order: 50, Permission: "settings.read")`.
- `SettingsDbContext`, schema **`settings`**, migration **`InitialSettings`**:
  - `setting_values`: `key` (PK, text), `value` (jsonb), `version` (int), `updated_at` (timestamptz), `updated_by_id` (uuid), `updated_by_email` (text).
  - `setting_changes`: `id` (bigint identity PK), `key` (text, indexed), `old_value` (jsonb, null), `new_value` (jsonb, null = reset to default), `changed_at`, `changed_by_id`, `changed_by_email`.
  - Values for keys no longer declared stay in the table and are ignored.

### API (`/api/admin/settings`, writes need `X-Atya-Admin: 1`)

```ts
type Setting = {
  key: string; moduleId: string; moduleName: string; group: string;
  displayName: string; description: string | null;
  type: "string" | "text" | "integer" | "boolean" | "choice";
  required: boolean; maxLength: number | null; min: number | null; max: number | null; options: string[] | null;
  defaultValue: string | number | boolean | null;
  value: string | number | boolean | null;   // effective value
  isDefault: boolean;                         // no stored value
  version: number;                            // 0 when default
  updatedAt: string | null; updatedBy: string | null;   // email
  canEdit: boolean;                           // caller holds settings.write (+ the setting's Permission)
};
type SettingChange = { changedAt: string; changedBy: string; oldValue: Setting["value"]; newValue: Setting["value"]; };
```

| Method | Path | Permission | Body | Success |
|---|---|---|---|---|
| GET | `/` | `settings.read` | — | 200 `Setting[]` ordered by module (manifest order), group, display name |
| GET | `/{key}` | `settings.read` | — | 200 `Setting` |
| PUT | `/{key}` | `settings.write` (+ setting's `Permission`) | `{ value, version }` | 200 `Setting` |
| POST | `/{key}/reset` | `settings.write` (+ setting's `Permission`) | `{ version }` | 200 `Setting` (back to default) |
| GET | `/{key}/history` | `settings.read` | query `page`, `pageSize` (default 20, max 100) | 200 `{ items: SettingChange[], pageNumber, pageSize, totalCount, totalPages }`, newest first |

- Unknown key → 404 ProblemDetails. Missing the setting's extra `Permission` → 403.
- `version` ≠ stored → 409 `"Someone else changed this setting. Reload and try again."`
- Validation → 400 field `value`: `"Enter a value."` (required, empty), `"Must be at most {n} characters."`, `"Must be a whole number."`, `"Must be at least {min}."`, `"Must be at most {max}."`, `"Must be true or false."`, `"Choose one of: {options}."`. Strings are trimmed; for a non-required String/Text an empty value stores null.
- Saving a value equal to the current effective value → 200, no new version, no history row.
- Every successful PUT/reset writes one `setting_changes` row (same transaction).

## 4. Demo settings (prove modules can use them)

- Users module: `users.list.default-page-size` — "Default page size", Integer, default 20, min 5, max 100, group "List". `GET /api/admin/users` uses it when `pageSize` is not given.
- SystemInfo module: `system.info.show-environment` — "Show environment name", Boolean, default true, group "System page". When false, `/api/admin/system/info` returns `environment: null` and the System page shows "Hidden".

## 5. UI (`frontend/admin/src/modules/settings`)

- Route `/settings` (`settings.read`). One Panel per module (module name as heading), settings grouped under group sub-headings.
- Each setting row: label + description, the control by type (text input / textarea / number input with min-max / switch / select), a "Default" badge when `isDefault`, "Changed by {email} · {date}" otherwise, and **Save** + **Reset to default** buttons (only when `canEdit`; otherwise read-only control). Save is enabled only when the value changed.
- Field errors under the control (`toFormErrors`), 409 → Alert with Reload, success → brief inline confirmation.
- **History** button per setting → dialog with a DataTable (when, who, old → new; "Default" for null) and pagination.
- A search box filtering settings by name/key on the page (client-side).
- System page: show "Hidden" when `environment` is null.
