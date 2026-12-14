# Step 14 — Pilot app (help desk): contract

A small help desk built **only from the packed Atya.Admin NuGet packages**, as a real app would be, to find what is missing before publishing (Step 15). The pilot's main output is `docs/pilot-findings.md`, alongside working code.
Change this file only through the coordinator.

## Rules of the pilot

- **No project references to `src/`, and no changes to `src/`, `frontend/` or the platform tests.** Everything goes through the public package API and the README and `docs/deployment.md`. Not being able to do something that way is a **finding**, not a reason to change the platform. Platform fixes come afterwards, chosen by the coordinator.
- **Folder `pilot/`, isolated from the repo's build:**
  - its own `Directory.Build.props` and `Directory.Packages.props` (stopping the root ones from applying);
  - its own `nuget.config`: the local feed `../artifacts/packages` plus nuget.org, with a pilot-local `globalPackagesFolder` (gitignored) so a re-packed `0.0.0-local.pilot` is never served from a stale cache;
  - not in `Atya.Admin.slnx`.
- **`pilot/build.ps1`** packs with `scripts/pack-local.ps1 -Version pilot`, clears the cached `atya.admin.*` packages, restores, builds and tests. It is the single command for local use and CI.
- **Hide nothing:** whenever something takes a workaround, copied boilerplate, guessing or reading platform source, write it down.

## The app: `pilot/HelpDesk` (web app) + `pilot/HelpDesk.Tests`

Registers the six platform modules (as in the README quick start) plus its own `HelpDeskModule`.

**Module `helpdesk`:**
- Display name "Help desk".
- Its own PostgreSQL schema **`helpdesk`** with EF Core migrations, through the public `IAdminModuleDatabase` and `AdminDatabase` API.
- **Tables:**
  - `tickets`: `id` uuid; `number` int (unique, increasing, shown as `HD-{number}`); `title` ≤ 200; `description` ≤ 5000; `status` (open, in-progress, resolved or closed); `priority` (low, normal, high or urgent); `reporter_id` uuid; `assignee_id` uuid?; `created_at`; `updated_at`; `due_at`; `resolved_at`?
  - `comments`: `id`, `ticket_id`, `author_id`, `body` ≤ 5000, `created_at`.
- **Permissions:**
  - `helpdesk.read` "View tickets"
  - `helpdesk.work` "Work on tickets" (create, edit, comment, assign to me, resolve, reopen)
  - `helpdesk.manage` "Manage tickets" (dangerous: close, and assign to someone else)
- **Navigation:** "Tickets", `/tickets`, icon of your choice from the shell's set (say if the one you want is missing), group "Help desk".
- **Setting** `helpdesk.sla.hours`, "Answer within (hours)", Integer, default 24, range 1–720. A new ticket's `due_at` = created + that many hours.
- **Profile field** `helpdesk.team`, "Support team", Choice (Applications, Infrastructure, Service desk), `ShowInList`, `EditableBy` Admin.
- **Email template** `helpdesk.ticket-assigned`, "Ticket assigned to you", with placeholders `ticketNumber`, `title` and `link` (the ticket's admin URL from `Admin:PublicBaseUrl`). It is sent to the new assignee when someone **else** assigns them; "Assign to me" sends nothing.

**Pages (declared in C#):**
- **List `/tickets`:**
  - Columns: Number, Title, Status (badge), Priority (badge), Assignee (user format), Due, Updated.
  - Search on title and number.
  - Filters: Status, Priority, and "Assigned to me" (yes/no).
  - Default sort: updated, newest first. Create "New ticket".
- **Detail `/tickets/{id}`:**
  - Title "HD-{number} {title}". Fields include Reporter and Assignee (user format), Due and Resolved.
  - Actions: "Assign to me", "Resolve", "Reopen" (all `helpdesk.work`) and "Close" (`helpdesk.manage`, dangerous, with confirm). Each action that isn't allowed in the current status answers 409 with a clear message.
  - Edit link. Section "Comments" (author in user format, date, text).
- **Forms:**
  - `/tickets/new`: title, description, priority.
  - `/tickets/{id}/edit`: title, description, priority, and **assignee email** (text; the server finds the user; assigning someone else needs `helpdesk.manage`). There is no user picker, so that is the expected first finding.
  - `/tickets/{id}/comments/new`: body; after save, back to the ticket.
- **Audit:** every write, with a target (`ticket`, id, `HD-n`): `helpdesk.tickets.create`, `.update`, `.assign`, `.resolve`, `.reopen`, `.close` and `helpdesk.comments.add`.

**Production setup, following `docs/deployment.md` as written:**
- `pilot/HelpDesk/Dockerfile`.
- `appsettings.json` without secrets.
- A README in `pilot/` with how to run it locally (user secrets, its own database such as `helpdesk_pilot`, its URL and port) and how to build the image.

## Tests (`pilot/HelpDesk.Tests`, xUnit v3 + Testcontainers PostgreSQL, through the packages only)

- **Startup:** the app starts, the `helpdesk` schema is created in Development, and the manifest lists the five pages.
- **Tickets:**
  - create → number and due date follow the setting;
  - the list search and every filter, including "Assigned to me";
  - every status action and its 409;
  - 403s per permission;
  - assigning by email sends the template to that user (replace `IAdminEmailSender` through DI or use the module's capture; record how hard that was);
  - assigning yourself sends nothing;
  - comments are listed newest first;
  - audit entries are written.
- **Image:** `docker build` of the Dockerfile succeeds, run in CI only.

## CI

A new job **`pilot`** in `.github/workflows/ci.yml` (needs `build-test`): Node.js and .NET setup, `pwsh pilot/build.ps1`, then `docker build pilot/HelpDesk`.

## `docs/pilot-findings.md`

A table, numbered P1, P2, …, with:
- **Area:** module setup, database, pages, forms, users, email, settings, profile fields, audit, testing, packaging, docs, deployment or other;
- **What happened:** facts, with the exact code or doc place;
- **Workaround used**, if any;
- **Impact:** blocker, friction or polish;
- **Suggested fix**, one line.

Also: a short "What worked well" list, and the line count of `HelpDeskModule` and its files, as a size reference. The coordinator adds a **Decision** column (fix now, task for later, or won't fix).
