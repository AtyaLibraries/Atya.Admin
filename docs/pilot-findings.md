# Step 14 pilot findings (help desk)

The pilot in [`pilot/`](../pilot/README.md) was built from the packed packages, `README.md` and `docs/deployment.md` only. No platform source, tests or samples were read. Where the docs stopped, the public API was read by reflection over the package assemblies (what an IDE shows), and behaviour was checked in the running app.

## Findings

| # | Area | What happened | Workaround used | Impact | Suggested fix | Decision |
|---|---|---|---|---|---|---|
| P1 | deployment | `docs/deployment.md` ("Applying the schema") gets the production SQL from `scripts/migrations-sql.ps1` "in the Atya.Admin repository" or from its CI artifact. The packages ship neither, so an app that only installs packages has no documented way to create `identity`, `settings`, `audit`, `email` and `profile`. | `dotnet ef migrations script --idempotent --context <X>DbContext` from the app. The context names are internal types (taken from the README's repository commands, `EmailDbContext` guessed); `dotnet ef dbcontext list` does not show them. Needs any connection string, and on Windows `psql` needs `PGCLIENTENCODING=UTF8` because of the BOM. | blocker | Ship the SQL scripts inside each package (or a public "write the scripts" command) and document it. || **Fix now (A)**: a built-in command that writes every schema's idempotent SQL, the app's own modules included **Fixed** |
| P2 | pages | A form has no user picker: "assignee" on `/tickets/{id}/edit` is a text field for an email address, resolved and validated by the module. | `AssigneeEmail` string, 400 on `assigneeEmail` when nobody has it. | friction | Add a user (lookup) input type to declared forms. || **Fix now (B)**: user input type in forms **Fixed** |
| P3 | pages | A detail page can only call an endpoint (`Action`), open its one `Edit` route, or list a section without `Create`. Nothing opens another page of the module, such as "Add comment". | A constant property `addComment` shown with `ValueFormat.Link("/tickets/{id}/comments/new")`: it works, but renders as a field named "Comment", not a button. | friction | `Create(label, route, permission)` on sections, and a navigating button on detail pages. || **Fix now (B)**: section Create and navigating buttons **Fixed** |
| P4 | pages | Actions cannot depend on the object: "Assign to me", "Resolve", "Reopen" and "Close" show on every ticket, whatever its status, and fail with 409. | Clear `detail` texts, which the UI shows well ("Could not reopen"). | friction | Let an action name a boolean property that shows or hides it. || **Fix now (B)**: actions shown only when a boolean property is true **Fixed** |
| P5 | packaging | The packages contain no XML documentation, so IntelliSense explains nothing. Signatures (`AdminPage` builders, `ValueFormat.User<T>`, `AdminDatabase`, `IAdminModuleDatabase`) had to be found by browsing the assemblies. | Reflection dump of the public types. | friction | Set `GenerateDocumentationFile` and pack the XML. || **Fix now (A)**: XML docs in every package **Fixed** |
| P6 | database | README "Module databases" is not enough to write one: it omits `HasPendingMigrationsAsync`, does not say whether the model needs `HasDefaultSchema`, that the singleton must make its own DI scope, or that `Microsoft.EntityFrameworkCore.Design` must be added in the version the packages use. Its "complete example" is `src/Atya.Admin.Settings`, which a package user does not have. | Guessed from the interface; `HasDefaultSchema("helpdesk")`, own scope, Design 10.0.16. | friction | A complete, self-contained module database example, or an `AddAdminModuleDatabase<TContext>(schema)` helper that needs no class. || **Fix now (A)**: `AddAdminModuleDatabase<TContext>(schema)` helper + full docs **Fixed** |
| P7 | users | Nothing says how a module reads users: find by email, names for a list of ids, the current user's id. There is also no way to tell a disabled user from others or to list who holds a permission, so the pilot can assign a ticket to a disabled user or to one without `helpdesk.work`. | `UserManager<AdminUser>` from ASP.NET Core Identity (undocumented, worked); no disabled check. | friction | A public, documented user lookup (`IAdminUsers`) with `IsDisabled` and "holds permission". || **Fix now (A)**: public `IAdminUsers` **Fixed** |
| P8 | module setup | "Assigning someone else needs `helpdesk.manage`" is a check inside a handler. README only shows `RequirePermission`; `IAdminPermissionService.HasAsync` is not mentioned. | Found by browsing the API. | friction | Document it under "Permissions". || **Fix now (A)**: docs **Fixed** |
| P9 | email | A link to an admin page is composed by hand: `Admin:PublicBaseUrl` (through `IOptions<AdminOptions>`, undocumented) or the request host, plus `/admin`, plus the page route. The platform's fallback rule is copied into the module. | `AssignmentNotifier`. | friction | A public `IAdminLinks.Page("/tickets/{id}")` with the platform's own rule. || **Fix now (A)**: public `IAdminLinks` **Fixed** |
| P10 | pages | Choice and badge values have no labels: the UI shows `open`, `in-progress`, `high` as they are, in cells, filters and form options. | None; the stored keys are what users see. | friction | Accept value and label pairs in `Badge`, `Filter` and `Field(options:)`. || **Fix now (B)**: value/label pairs **Fixed** |
| P11 | pages | A multiline `description` is edited with its line breaks but shown on the detail page as one paragraph. | None. | friction | Keep line breaks for text fields on detail pages (`white-space: pre-wrap`). || **Fix now (B)**: keep line breaks **Fixed** |
| P12 | forms | Every list endpoint repeats the same code: the `{ items, pageNumber, pageSize, totalCount, totalPages }` record, clamping, the `sort`/`dir` switch, `ILIKE` escaping and the validation dictionary for 400. No public type describes the shape. | Copied into `Tickets/Http.cs` and `TicketEndpoints.cs`. | friction | Public `AdminPage<T>` result and `AdminListQuery` (page, size, search, sort) types. || **Fix now (A)**: public list query and page result types **Fixed** |
| P13 | testing | There is no test support. Signing in, the `X-Atya-Admin` header, creating a user with given permissions (role claims of type `AdminPermissions.ClaimType` through `RoleManager`) and relaxing the sign-in rate limit are all written by hand. Replacing `IAdminEmailSender` through DI was one line, but the fake skips the template check, so a wrong placeholder name would pass; a second host with the real sender and the delivery log was needed to cover it. | `HelpDesk.Tests/HelpDeskApp.cs` (169 lines). | friction | A test package: sign in as a user with permissions, and a capturing sender that still validates and renders. || Task for later: a test-support package |
| P14 | deployment | The guide's `Dockerfile` assumes the feed is reachable from the build context. A local feed (`../artifacts/packages`) is outside it, and no `.dockerignore` is mentioned although `COPY . .` takes `bin`, `obj` and a local packages folder. The step contract's `docker build pilot/HelpDesk` cannot work: the context must hold `nuget.config` and the CPM files. | `build.ps1` copies the packages to `pilot/.feed/`; `docker build -f pilot/HelpDesk/Dockerfile pilot`; `pilot/.dockerignore`. | friction | Add the `.dockerignore` and the local-feed case to the guide (the second goes away once on nuget.org). || **Fix now (A)**: docs (`.dockerignore`, local feed) **Fixed** |
| P15 | pages | The navigation icon names are not listed. `ticket` is silently replaced by a generic grid icon. | Kept `ticket`. | polish | List the icon names, and add a ticket icon. || **Fix now (B)**: list icons in docs, add `ticket` **Fixed** |
| P16 | pages | No format adds a prefix to a number, so "HD-{number}" in the list needs a second string property and the sort key `reference` mapped back to `number`. (The detail title template can do it.) | `TicketRow.Reference`. | polish | A text template format, e.g. `ValueFormat.Template("HD-{number}")`. || **Fix now (B)**: text template format **Fixed** |
| P17 | forms | A form field has no default value: "Priority" of a new ticket starts at "Select…" although `normal` is the obvious choice. | None; the user picks. | polish | `Field(..., defaultValue:)`. || **Fix now (B)**: field default value **Fixed** |
| P18 | settings | Changing a setting through the API needs `version` even when it was never saved (400 "Enter the version you saw."); it is `0`, which the docs do not say. Hit in a test. | Send `SettingResponse.Version`. | polish | Accept a missing version for a default, or document the settings request. || **Fix now (A)**: docs only **Fixed** |
| P19 | audit | An endpoint has one audit action. An edit that changes the assignee is recorded as `helpdesk.tickets.update`, not `.assign`. | `audit.Change("assignee", …)` on the update entry. | polish | Let a handler override or add the action. || Task for later: let a handler name the audit action |
| P20 | database | The first start on an empty database logs `fail: Microsoft.EntityFrameworkCore.Database.Command` once per schema (the missing `__ef_migrations_history`), and so does a start in Production before the scripts. It reads like a broken install. | Ignore them. | polish | Check for the history table first, or lower the category's level for that query. || **Fix now (A)**: no error logs on a first start **Fixed** |
| P21 | packaging | Re-packing the same version is served from the NuGet cache. | A pilot-local `globalPackagesFolder`, cleared of `atya.admin.*` by `build.ps1`. | polish | Say so next to `pack-local.ps1 -Version` in README "Packages". || **Fix now (A)**: docs **Fixed** |
| P22 | users | `AdminUserInfo.Email` is nullable, so a handler that mails a user needs a guard for a user without an address, although an admin user always has one. | `if (assignee.Email is not { Length: > 0 } address) return;` in `AssignmentNotifier`. | polish | Make `Email` non-null on `AdminUserInfo`, or document when it is null. | Task for later (#88) |
| P23 | pages | The default sort of a list lives in the page (`DefaultSort(updatedAt, descending)`), but the endpoint runs when no `sort` is sent: `AdminListQuery.Descending` is false then, so the endpoint repeats the default (`list.Sort is null \|\| list.Descending`). | Repeated in `TicketEndpoints.ListAsync`. | polish | Let `AdminListQuery` take a default sort and direction: `list.Validate(...)` or a `WithDefault("updatedAt", descending: true)`. | Task for later (#88) |
| P24 | pages | `visibleWhen` flags (`CanResolve`, `CanReopen`, ...) repeat the status rules that the endpoints enforce with 409. Both places must change together; nothing ties them. | The rules sit side by side in `TicketEndpoints`. | polish | Document the pattern (the README already warns that hiding protects nothing), or let an action name its own check. | Task for later (#88) |
| P25 | testing | A test that needs a disabled user has to call `POST /api/admin/users/{id}/disable`, which the README names only in prose ("disable"), with no request shape. `IAdminUsers` has no way to disable a user either. | Guessed the route; it worked. | polish | Part of the test support of P13: a helper that creates a user, gives permissions and disables. | Task for later (#88) |

## Choices the contract left open

- Assigning a ticket moves `open` to `in-progress` (and clearing the assignee moves it back): no action sets `in-progress` otherwise.
- Assigning, or changing the assignee of, a resolved or closed ticket answers 409.
- A reopened ticket is `in-progress` when it has an assignee, else `open`.

## What worked well

- The module is one class plus `AddModule<HelpDeskModule>()`; permissions, navigation, setting, profile field and email template appeared in Roles, Settings, Users (column and filter) and Email with no UI code.
- The five declared pages rendered without Node.js, and the whole app compiled and passed startup validation at the first attempt once the signatures were known.
- `AdminDatabase` and `IAdminModuleDatabase`: own schema, own history table, created at startup in Development, and `/health/ready` names a schema that is behind.
- Audit is one call per endpoint plus `Target`, `Change` and `Note`, and the sign-in, CSRF and permission checks needed no code.
- Server answers show well in the UI: 400 marks the fields, 409 shows the `detail`, success shows "Saved." or "Assign to me: done.".
- `WebApplicationFactory` and Testcontainers work against an app of packages with only configuration and one DI replacement.
- Following `docs/deployment.md` in a local rehearsal (scripts, a user with data rights only, certificate, `Production`) gave a working app, with the expected `ADMW003`, `ADMW004` and `ADMW007`. The only addition was `helpdesk` in the grants, which the guide asks for.

## Size

Lines, without migrations (they are generated):

| Part | Before the fixes | After |
|---|---|---|
| `HelpDeskModule.cs` | 62 | 59 |
| `HelpDeskPages.cs` (the five pages) | 83 | 92 |
| `Tickets/` (endpoints, contracts, email) | 580 | 518 |
| `Data/` (entities, DbContext) | 149 | 111 |
| `Program.cs` | 35 | 35 |
| **App** | **909** | **815** |
| Tests | 541 | 585 |

After the fixes the app no longer has `HelpDeskDatabase`, `UserDirectory`, the copied list code, the `Reference` and `addComment` properties or the design-time factory, and `HasDefaultSchema` is gone. The pages grew a little because of the labels and `visibleWhen`.

## After the fixes (migration to the new packages)

- `Program.cs` ends with `await app.RunAtyaAdminAsync();`; `dotnet HelpDesk.dll atya-admin sql --output ./sql` writes `identity`, `profile`, `settings`, `audit`, `email` and `helpdesk` `.sql` files (no BOM, no database). Applied twice to an empty PostgreSQL, all six apply cleanly.
- `AddAdminModuleDatabase<HelpDeskDbContext>("helpdesk")` replaced the database class; a check migration came out empty without `HasDefaultSchema` and without a design-time factory, so neither is needed. `dotnet ef` needs `--context HelpDeskDbContext` because the platform's contexts are in the app too.
- First starts and Production starts before the scripts no longer log `fail:` lines (P20).
- Checked in the running app: labels, `HD-1`, line breaks, the ticket icon, "Normal" preselected, buttons that depend on the status, and the user picker on the edit form.
- Tests: 16 (two new: an assignee who is disabled or cannot work is refused; the picker's lookup offers only users who hold the permission; one more for the button flags).

## Not checked

- `docker build` runs in CI only (no Docker on the development machine).
- Emails were never sent over real SMTP.
