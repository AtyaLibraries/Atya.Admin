# Step 10 — Custom profile fields: contract

Each app adds its own user fields (department, time zone, …) by **declaring** them in a module, the same way settings are declared. The platform stores the values and validates them. It shows them on the user page, on My account and in the Users list, and audits every change.
Two parallel pieces: **backend** (core declarations + Users module storage/API + demo) and **UI** (user page, My account, Users list, e2e).
Change this file only through the coordinator.

## Declaration (core, `src/Atya.Admin.AspNetCore/Modules`)

```csharp
public enum ProfileFieldType { Text, Number, Date, Boolean, Choice }

[Flags] public enum ProfileFieldEditors { Admin = 1, User = 2, AdminAndUser = Admin | User }

public sealed record ProfileFieldDefinition(
    string Key,                 // "{moduleId}.{name}", same key rules as settings
    string Label,
    ProfileFieldType Type,
    bool Required = false,
    string? Description = null,
    int? MaxLength = null,      // Text: default 200, allowed 1..2000
    decimal? Min = null,        // Number only
    decimal? Max = null,        // Number only
    IReadOnlyList<string>? Options = null, // Choice only: 1..100 distinct non-empty values, each ≤ 100 chars
    ProfileFieldEditors EditableBy = ProfileFieldEditors.Admin,
    bool ShowInList = false,    // column + filter in the Users list
    int Order = 0);

public sealed record AdminProfileFieldInfo(string ModuleId, ProfileFieldDefinition Definition);
```

- `IAdminContributions.ProfileField(ProfileFieldDefinition definition)`. `IAdminManifest.ProfileFields` lists the fields in declaration order (modules in dependency order, then `Order`).
- An app declares its fields through its own module. The demo adds a small `DemoProfileModule` (id `demo`) in `samples/Atya.Admin.DemoHost`.
- **Startup errors** (in `AdminModuleGraph`, next to the setting checks; add to the error docs/list):
  - **ADM0016** invalid key: the format or module prefix is wrong, or the key contains a secret word. Reuse the settings regex and `SecretWords`.
  - **ADM0017** duplicate key.
  - **ADM0018** invalid definition. This covers:
    - an empty label;
    - Min/Max on a non-Number field, or Min > Max;
    - MaxLength on a non-Text field, or out of range;
    - Options on a non-Choice field, or a Choice field with bad options;
    - an undefined `EditableBy` value.
  - **ADM0019**: profile fields are declared but the Users module is not added.
- Unit tests for every rule (see the existing setting-rule tests).

## Storage (Users module, own schema **`profile`**, `IAdminModuleDatabase`, migration **`InitialProfile`**)

Table `values`, primary key (`user_id`, `key`):

| Column | Type |
|---|---|
| `user_id` | uuid |
| `key` | text |
| `text_value` | text, null (Text and Choice) |
| `number_value` | numeric, null |
| `date_value` | date, null |
| `bool_value` | bool, null |
| `updated_at` | timestamptz |
| `updated_by_id` | uuid |

- There is no cross-schema FK. Deleting a user deletes their values in the Users module delete flow (test it).
- Clearing a value deletes the row. Rows for undeclared keys are ignored (not returned, not deleted).
- A single internal service (for example `ProfileFieldStore`) handles get, set (with validation), filter and delete-for-user.

## Values in JSON

Text and Choice are strings. Number is a JSON number. Date is the string `yyyy-MM-dd`. Boolean is `true`/`false`. A missing key or `null` means no value.

## Validation

These give field errors keyed by the field key, for example `errors["demo.department"]`:
- Required and empty: `"{Label} is required."`
- Text longer than the limit: `"{Label} must be at most {n} characters."` Trim the value; blank means empty.
- Number outside Min/Max: `"{Label} must be between {min} and {max}."` (or the one-sided wording). Not a number: `"{Label} must be a number."`
- Date not ISO `yyyy-MM-dd`: `"{Label} must be a date."`
- Choice not in Options: `"{Label} must be one of the listed options."`
- Unknown key: `"Unknown field."`
- A key the caller may not edit (admin endpoint and the field lacks `Admin`; self endpoint and it lacks `User`): `"This field can't be changed here."`

## API (Users module, `/api/admin/users`)

| Method | Path | Permission | Body / result | Audit |
|---|---|---|---|---|
| GET | `/profile-fields` | `users.read` | `[{ key, label, type, required, description, maxLength, min, max, options, editableBy: ["admin","user"], showInList, order }]` | — |
| GET | `/{id:guid}/profile` | `users.read` | `{ values: { key: value } }` | — |
| PUT | `/{id:guid}/profile` | `users.write` + R10 | `{ values: { key: value } }`. **Partial**: only the keys sent change, `null` clears. Returns the same shape as GET. | `users.profile.update`, with old → new per changed field (same mechanism as the Settings audit), target the user |
| GET | `/me/profile` | signed in | `{ fields: [the fields whose EditableBy includes User, same shape as /profile-fields], values: {…} }` | — |
| PUT | `/me/profile` | signed in | `{ values }`, partial, user-editable fields only. Returns the same shape as GET `/me/profile`. | `users.profile.self-update`, old → new |
| GET | `/` (exists) | `users.read` | new query `field` (a key with `ShowInList`) + `fieldValue`. Matching: exact for Choice/Number/Date/Boolean, case-insensitive contains for Text. Each list item gains `profile: { key: value }` with the ShowInList fields only. A `field` that is unknown or not ShowInList gives a validation error on `field`. | — |

- Unknown user gives 404 (existing `UserNotFound`). Make sure `/me/...` and `/profile-fields` routes don't clash with `/{id:guid}`.
- The audit records values only, which is fine because there are no secrets (keys with secret words are refused at startup).

## Demo (`samples/Atya.Admin.DemoHost`, module `demo`)

- `demo.department`: Choice ["Engineering", "Sales", "Support", "Finance", "Operations"], label "Department", ShowInList, EditableBy Admin.
- `demo.time-zone`: Text, MaxLength 64, label "Time zone", description "For example Europe/Berlin", EditableBy AdminAndUser.
- `demo.start-date`: Date, label "Start date", EditableBy Admin.

## UI

- **User page**: a **Profile** section listing the declared fields by `order`. Inputs by type: text input, number input, date input, checkbox/switch, select (with an empty option when not required). A **Save** button appears with `users.write` when the form has changed. Fields without `Admin` in editableBy are read-only here. Field errors show under the inputs; success shows a notice. Without `users.write` the section is read-only. If no fields are declared, the section is hidden.
- **My account**: a **Profile details** section with the user-editable fields from `/me/profile`, the same inputs and Save. Hidden when there are none.
- **Users list**: one column per ShowInList field (after the existing columns, before actions), and a **filter** next to the role filter: a field picker (ShowInList fields) plus a value control by type (a select for Choice, a yes/no select for Boolean, an input otherwise). The filter is kept in the URL query like the existing filters.
- Arcline components only; follow the patterns of the Settings page (typed inputs) and the existing user page sections.

## Tests

- **Backend unit**: every ADM0016–ADM0019 rule.
- **Backend integration (Postgres)**:
  - declare (via a test module) → GET definitions → PUT valid values → GET returns them;
  - every validation message;
  - partial update and clearing; R10 403; `users.write` 403 for PUT and `users.read` 403 for GET;
  - self endpoint: editable-by rules;
  - audit entries with old → new;
  - list filter for each type and the `profile` list items;
  - values deleted with the user; undeclared stored keys ignored.
- **E2E**:
  - an admin sets Department on a user, saves, then filters the Users list by Department and sees the user;
  - the user sets Time zone on My account and it persists after a reload;
  - axe on the user page with the Profile section.
