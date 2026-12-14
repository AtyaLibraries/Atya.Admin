# Step 14 — Fixes from the pilot: contract

The help desk pilot (`pilot/`, findings in [`docs/pilot-findings.md`](../pilot-findings.md)) found 21 gaps. The 19 marked **Fix now** are fixed here, before anything is published (Step 15). This means the public API may still change. When you break something, update every caller in `src/`, `samples/` and the tests in the same branch.
Change this file only through the coordinator.

Two sessions work in parallel, each in its own worktree and branch:
- **Session A:** setup, API and docs.
- **Session B:** declared pages, across C# and the UI.

The pilot itself (`pilot/`) is **not** changed by either session. The coordinator moves it to the new APIs afterwards.

## Shared rules

- All existing rules apply: warnings are errors, central package management, xUnit v3 tests, NuGet audit, and plain English in docs and UI text.
- Every new public type and member has XML docs.
- **Files each session owns. Don't edit the other session's files.**
  - **Session B:**
    - `src/Atya.Admin.AspNetCore/Modules/Pages.cs`, `PageBuilders.cs` and the page validation (ADM0020–ADM0022);
    - `frontend/admin/src/declared/**` and the shell's icon set;
    - the declared-pages part of `samples/Atya.Admin.DemoHost`;
    - the README section on declared pages and its icon list.
  - **Session A:** everything else in `src/` and `docs/`, plus the other README sections.
  - If you need a change in the other session's files, stop and tell the coordinator.
- Before you finish:
  - run `dotnet build` and the tests you touched;
  - for B, also run `npm run build`, `npm run lint` and the declared-page e2e tests;
  - write a short report covering what changed, any breaking changes, and what you could not check.

## Session A: setup, API and docs

### P1: production SQL from the packages (blocker)

- **The command.** Add a built-in command to the app that writes one idempotent SQL script per schema, with no database connection needed. It covers:
  - `identity`, `settings`, `audit`, `email` and `profile`;
  - **every schema of the app's own modules** registered through `IAdminModuleDatabase`.
- **Running it.** It must work from a published app, for example `dotnet HelpDesk.dll atya-admin sql --output ./sql`, and with `dotnet run -- atya-admin sql --output ./sql`. It prints the files it wrote and exits with code 0, without starting the web server.
  - A typo or an unknown sub-command prints a short usage text and exits with a non-zero code.
- **Changing Program.cs.** If the command needs Program.cs to change, keep it to a single line. For example, `await app.RunAtyaAdminAsync();` instead of `await app.RunAsync();`. Update the README quick start, the samples and `docs/deployment.md` to match.
- **Generating the scripts.** Use EF's migrator to produce idempotent scripts. Add what the module interface needs for this, for example `string ScriptMigrations()` or similar on `IAdminModuleDatabase`.
  - **Output encoding:** UTF-8 **without a BOM**, so `psql` on Windows needs no `PGCLIENTENCODING`.
- **The repo script.** `scripts/migrations-sql.ps1` and the CI artifact switch to the same command (run against the demo host), so there is one way to do it.
- **Tests.** Writing the scripts gives one file per schema, the app's own module included. Each file applies cleanly to an empty PostgreSQL (Testcontainers), and a second time with no changes.

### P6: `AddAdminModuleDatabase<TContext>(schema)`

- **The helper.** Add a one-call registration for a module's own `DbContext`. It sets up:
  - the shared data source;
  - the schema's own migration history table and default schema;
  - an `IAdminModuleDatabase` that makes its own DI scope (migrate, pending check, and the script for P1).

  A module should need no database class of its own.
- **Where it lives.** Decide whether it hangs off the module builder or `IServiceCollection`, and document it.
- **Use it yourself.** Switch the platform's own modules to the helper wherever that removes code.
- **README "Module databases".** Rewrite it as a complete, self-contained example:
  - the entity;
  - the DbContext;
  - the registration;
  - `Microsoft.EntityFrameworkCore.Design` in the matching version;
  - `dotnet ef migrations add`;
  - how the schema is created in Development and in production (P1).

  Don't point to `src/` files.

### P7: `IAdminUsers`

A public, documented service for modules to look up users:
- by id and by email;
- display names for many ids in one call;
- the current user's id;
- whether a user is disabled;
- whether a user holds a permission (through their roles);
- a search for a user picker: text, at most N results, and optionally only enabled users who hold a permission.

Session B's user input (P2) calls an HTTP endpoint built on this search. **You own the endpoint.** Expose `GET {admin api}/users/lookup?search=&permission=&take=`, returning `[{ id, displayName, email }]`. It is open to any signed-in admin user, and returns only enabled users. Tell the coordinator its exact path as soon as it exists.

### P9: `IAdminLinks`

`IAdminLinks.Page("/tickets/{id}")` returns the absolute URL of an admin UI page. It follows the platform's own rule: `Admin:PublicBaseUrl`, otherwise the current request. The platform's own emails (invitations, password reset) use it too.

### P12: list query and page result types

- **The types.** Public `AdminListQuery` (page number, page size, search, sort, direction; clamped with the platform's limits) and `AdminPagedResult<T>` (`items`, `pageNumber`, `pageSize`, `totalCount`, `totalPages`). The JSON names must match what declared list pages read today.
- **Helpers:**
  - apply a page to an `IQueryable<T>`;
  - escape text for `ILIKE`;
  - a validation result for a bad sort or direction.
- **Use them.** Switch the platform's own list endpoints to them where the shape matches.

### P20: no error logs on a first start

- **The fix.** A first start on an empty database, or a Production start before the scripts are applied, must log no `fail:` lines for the missing migration history tables. Check that the table exists first, or handle it some other clean way. Pending migrations still produce the existing warning or health result.
- **Test.** Capture the logs and assert there are no errors on a first start.

### P5: XML docs in the packages

- **Turn them on.** Set `GenerateDocumentationFile` for every packed project, so the `.xml` ships in each `.nupkg`.
- **Fill the gaps.** Fix every missing-docs warning that appears. Don't suppress CS1591 for public API.
- **Check it.** `pack-local.ps1` output contains the XML for every package.

### Docs only: P8, P14, P18 and P21

- **P8, README "Permissions":** checking a permission inside a handler with `IAdminPermissionService.HasAsync`, with an example. Mention `IAdminUsers` for checking another user.
- **P14, `docs/deployment.md`:**
  - a `.dockerignore` (bin, obj, local packages);
  - a build that uses a local package feed, where the build context must hold `nuget.config` and the CPM files.
- **P18, settings API:** a never-saved setting has `version` 0, and changes must send the version that was read. Document the request in the README settings section.
- **P21, README "Packages":** packing the same version again is served from the NuGet cache. Use a new version, or clear `atya.admin.*` from the cache.

## Session B: declared pages

Every feature below needs all of the following:
- C# builder API with XML docs;
- validation at startup with a clear ADM0020/ADM0021 problem text for misuse;
- the manifest shape;
- UI rendering in `frontend/admin/src/declared/*`;
- the demo `products` module using it;
- C# tests;
- a declared-page e2e test (Playwright + axe).

### P10: labels for choice values

- **Where.** `ValueFormat.Badge`, list `Filter` options and form `Field` options accept value and label pairs, alongside the plain-string form.
- **What the user sees.** The label everywhere a value is shown or picked: list cells, detail fields, filters and form options. The value is what's sent and stored.
- **Suggested shape:** `Badge(params (string Value, string Label, Tone Tone)[])` and `options: Choices.Of(("open", "Open"), ...)`. Pick one clean shape and use it in all three places.

### P2: user input in forms

- **The input.** A form field for a `Guid`/`Guid?` user id shown as a user picker: you type, it searches, and the user's name and email appear.
- **Builder example:** `Field(i => i.AssigneeId, "Assignee", input: FormInput.User(permission: "helpdesk.work"))`, or similar.
- **The search.** It calls the user lookup endpoint that Session A adds: `GET users/lookup?search=&permission=&take=`, returning `[{ id, displayName, email }]`. Until A's endpoint is merged, build against that shape with a mock in the UI tests. The coordinator wires up the e2e test after combining.
- **Editing.** It loads the current user's name when editing, and allows clearing when the property is nullable.

### P3: navigation buttons and section Create

- **Detail pages:** add `Link(label, routeTemplate, permission)`, a button that opens another UI page, for example "Add comment" opening `/tickets/{id}/comments/new`.
- **List sections:** add `ListSection.Create(label, routeTemplate, permission)`, a "New" button on a detail page's section. Route placeholders come from the parent object.

### P4: actions that depend on the object

- **The option.** `Action(..., visibleWhen: o => o.CanReopen)` names a `bool` property of the detail object. Validate at startup that the property is a `bool`.
- **In the UI.** The action is hidden when the property is `false`, and shown when it is `true`. Permissions still apply.
- **Links too.** The same option on `Link` from P3.

### P11: keep line breaks

Detail fields of text keep their line breaks (`white-space: pre-wrap` or the equivalent). There is no change for single-line values.

### P16: text template format

- **The format.** `ValueFormat.Template("HD-{number}")` shows text built from the row's or object's properties.
- **Validation.** Placeholders are checked at startup, the same way as the detail title template.
- **Sorting.** It sorts by the column's own property.

### P17: default value for a form field

- **The option.** `Field(..., defaultValue: "normal")` sets the starting value of a **new** form, one without `Load`.
- **Validation.** At startup, check that the value fits the property type and the field's options.

### P15: icons

- **Add a ticket icon.** Add `ticket` to the shell's icon set.
- **Document the names.** List every icon name in the README.
- **Startup warning.** An unknown icon name gets a clear startup problem instead of silently falling back to the grid icon. Make it an error code if the existing validation has a place for it. Otherwise, coordinate a new code with the coordinator.

## Done when

- Both branches build, all tests pass in CI on the combined branch (`build-test`, `e2e`, `fresh-app-proof` and `pilot`), and each session has reported.
- The coordinator has moved the pilot to the new APIs, and the pilot no longer needs:
  - the copied list code or its own module database class;
  - `UserManager`, the hand-built link or the `addComment` workaround;
  - the `Reference` property.

  Its findings file then marks each fixed item **Fixed**.
