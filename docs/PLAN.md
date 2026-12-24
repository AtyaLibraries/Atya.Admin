# Atya.Admin — MVP plan

Agreed with the owner on 2026-11-27. Background research: Stage 1 architecture proposal (private artifact).

## Status (2026-12-25) — MVP, phase 2 and phase 3 complete (Steps 0–15)

| Step | Status | Notes |
|---|---|---|
| 0. Repo and skeleton | Done | #1 |
| 1. Shell and login | Done | #2; owner signed in and saw Home |
| 2. Module system | Done | #3 (#9–#14); owner saw the manifest-driven sidebar and System page |
| 3. Permissions | Done | #4 (#15–#20); owner signed in after the super-admin upgrade and saw the System page |
| 4. Users module | Done | #5 (#21–#28, #35–#36: users, extras, My account, account internals, claims); merged, CI 127/127; owner verified |
| 5. Roles & permissions | Done | #6 (#29–#31, extras #37–#41, security rule R10 #43; #32 decided: roles only); merged, CI 155/155; owner verified |
| 6. Settings | Done | #7 (#44–#48: setting declarations, ADM0011–ADM0013, module databases, schema settings, page, history); merged, CI 206/206; owner verified |
| 6.5. Audit | Done | #42 (#49–#52: audit pipeline, ADM0014, schema audit, log page, user activity, role history); merged, CI 241/241; owner verified |
| 7. Hardening | Done | #8 — wave 1 (#53, #54) and wave 2 (#33 two-factor, #55 passkeys, #56 e2e + axe) merged; CI green: build-test 321, fresh-app-proof, e2e 21; owner verified; #34 backlog |
| 8. Email and account emails | Done | #57 (#58 email module, #59 invitations, #60 forgot password, #61 email verification, #62 security alerts, #67 template editor); merged, CI green: build-test 446, e2e 27, fresh-app-proof; owner verified |
| 9. Active sessions | Done | #63 (#64 session registry: #68 backend, #69 UI; contract docs/steps/step-9-sessions.md); merged, CI green: build-test 464, e2e 28, fresh-app-proof; owner verified |
| 10. Custom profile fields | Done | #65 (#66: #70 backend, #71 UI; contract docs/steps/step-10-profile-fields.md); merged, CI green: build-test 505, e2e 30, fresh-app-proof; owner verified |
| 11. Dashboard and security report | Done | #72 (#73 backend, #74 UI; contract docs/steps/step-11-dashboard.md); merged, CI green: build-test 518, e2e 34, fresh-app-proof; owner verified |
| 12. Your own admin pages | Done | #75 (#79 backend, #80 UI; design docs/design/step-12-own-admin-pages.md, contract docs/steps/step-12-declared-pages.md); merged, CI green: build-test 578, e2e 43, fresh-app-proof; owner verified |
| 13. Production setup | Done | #76 (#81 keys, proxies, warnings, guide; #82 several servers; contract docs/steps/step-13-production.md; guide docs/deployment.md); merged, CI green: build-test 622, e2e 44, fresh-app-proof; owner verified |
| 14. Pilot app | Done | #77 (#83 help desk pilot and findings, contract docs/steps/step-14-pilot.md; #84 #85 the 19 fixes, contract docs/steps/step-14-fixes.md; findings docs/pilot-findings.md; later #86 #87 #88); merged, CI green: build-test, e2e, fresh-app-proof, pilot 16/16; owner verified |
| 15. Publish packages and template | Done | #78 (#89–#93; plan and result docs/steps/step-15-publish.md); eight packages and `Atya.Templates.Admin` on nuget.org at `0.1.0-preview.1`; a new app from the template and the pilot (16/16) both build and pass their tests from nuget.org only |

Board: https://github.com/orgs/AtyaLibraries/projects/7

## Decisions

- **New projects only.** No integration into existing applications.
- **`dotnet new` template** only after Atya roadmap items ATYA-075 and ATYA-153 (both done; template published 2026-12-25).
- **Name:** `Atya.Admin`; packages `Atya.Admin.*`.
- **Shape:** each module is its own library project; `samples/Atya.Admin.DemoHost` uses them. NuGet/npm packaging only in Step 7.
- **Auth:** ASP.NET Core Identity owned by the platform, cookie login. First admin comes from configuration; no default password.
- **Database:** PostgreSQL, **one schema per module that owns tables** (`identity`, `settings`, ...). Users and Roles modules change data only through Identity APIs. Migrations auto-apply in Development only; Production gets a reviewed script.
- **UI:** React + TypeScript + Vite, styled only with the **Arcline** design system tokens (`DesignSystem/design-system/tokens/tokens.css` is the source of truth; synced one way). Plain CSS on `var(--token)`, Radix primitives for accessible overlays, `lucide-react` icons, bundled IBM Plex Sans / JetBrains Mono fonts.
- **Target:** `net10.0` (LTS). Package line stays on 10.x (EF Core / Npgsql 11 require net11).
- **Reuse Atya packages:** Web.HealthChecks, Results, ProblemDetails, Validation, Pagination, BackgroundServices.
- **MVP modules:** Users + roles/permissions, Settings. Later: audit log, dashboard, notifications.
- **Implementation:** Claude, in-session, one step at a time, shown running before the next step.

## Steps

| Step | What you see | Done when |
|---|---|---|
| **0. Repo and skeleton** | Private repo, demo app reports `Postgres: connected` | Builds and tests pass in CI; this plan is committed |
| **1. Shell and login** | Arcline layout (sidebar, top bar, dark/light, density), login page, logout, empty home after sign-in; first admin from configuration | Login works at `/admin`; every other admin page and API refuses anonymous users |
| **2. Module system** | Sidebar built from what installed modules declare; small "System" module listing modules and version | A module adds a page and menu item without core changes; startup fails clearly on duplicate module ids or clashing routes |
| **3. Permissions** | Pages and buttons appear only for users allowed to use them | Every admin API checks its permission server-side; tests prove 403 without it |
| **4. Users module** | User list with search, sorting, paging; create, edit, disable/enable, reset password | Reusable table and form components with loading/empty/error states; tested on real Postgres |
| **5. Roles and permissions module** | Manage roles, permission grants per role, role assignment | Cannot grant a permission you don't hold; last super-admin protected; covered by tests |
| **6. Settings module** | Settings page grouped by module, typed and validated values, change history | Modules contribute their own settings; data in the `settings` schema; secrets are never settings |
| **7. Hardening and "new project" proof** | Security headers, login rate limiting and lockout, end-to-end browser tests; packages built to a local feed and used by a brand-new app | A fresh app gets a working admin in a few README steps |

After the MVP: Steps 8–15 in the status table, in that order (owner, 2026-12-10).

## Notes

- Never paste the Postgres connection string into chat or commit it; use `dotnet user-secrets`.
- Arcline was derived from HUD screenshots but excludes HUD's protected assets. Before any public or commercial release, review that the look is clearly its own.
- Private repo on the GitHub Free plan has limited Actions minutes: CI runs build and tests only.
