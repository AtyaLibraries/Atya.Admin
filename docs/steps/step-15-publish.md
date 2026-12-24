# Step 15 — Publish packages and `dotnet new` template: plan

Status: **Done (2026-12-25).** The owner approved the plan as recommended. The text below is the original plan; this is what turned out differently:

- **No approval step.** The publisher's `production` environment has no required reviewers, so starting a run publishes. The owner chose to publish without adding one.
- **The publisher ignored `global.json`** and built with the newest SDK on the runner. `Atya.Admin.Audit` failed on a .NET 11 analyzer rule (CA2026). Fixed in AtyaLibraries/publisher#26. `AspNetCore`, `Ui`, `Users`, `Access` and `Settings` were published before the fix, so newer build tools built them, for `net10.0` as intended.
- **The pilot keeps building from local packages in CI**, because it tests the current source. It was also built and tested once from nuget.org only: 16 of 16 tests passed.
- **D4:** violet accent, IBM Plex Sans and thinner brackets.

**Goal:** the eight Atya.Admin packages are on nuget.org. A new app can be created with `dotnet new atya-admin` and runs.

## What the fleet requires

Facts checked on 2026-12-16.

- **Releases.** Every production release goes through the central publisher (`AtyaLibraries/publisher`, `publish.yml`):
  - a maintainer starts it with `workflow_dispatch`;
  - it builds one package per run;
  - the `publish` job waits for the owner's approval in the `production` environment;
  - a package can be published only if the platform policy lists it (`policy/publisher-allowlist.json`, generated in the private `platform` repo). Anything else fails closed.
- **Repository model.** Constitution 3.1.1, ADR-14: libraries live in the `AtyaLibraries/Atya` monorepo with `<PackageId>/v<SemVer>` tags. The two templates are the only repositories of their own. **Atya.Admin is not admitted yet:** neither its packages nor its repository are in the policy.
- **Symbols.** Every package with code needs a SourceLink `.snupkg` (`symbols: required`). Templates use `symbols: none`.
- **The publisher reads public code only.** It checks out the source repository without cross-repository credentials, and SourceLink must point at readable source. **Atya.Admin is private today.**
- **The template gate is lifted.** ATYA-075 (Atya.Roadmap#32) and ATYA-153 (Atya#11) are both closed as completed, ATYA-153 on 2026-12-08.
- **It already uses the fleet.** Atya.Admin depends on Atya.Data.Pagination, Atya.Errors.Validation and Atya.Web.HealthChecks, so it belongs to the fleet.

## Decisions for the owner

| # | Decision | Recommendation |
|---|---|---|
| D1 | Where Atya.Admin lives | **Keep its own repository.** Admit it in the constitution as a third exception to ADR-14, next to the templates. It keeps the `<PackageId>/v<SemVer>` tags. Moving it into the `Atya` monorepo would bring Node.js and the React build into the library monorepo. |
| D2 | Make `AtyaLibraries/Atya.Admin` public | **Yes**, after a secret scan of the full git history and a docs check (below). The publisher needs it public. It also gives free Actions minutes on the Free plan. |
| D3 | First version | **`0.1.0-preview.1` for all eight packages, released together** with one shared version. The API is young (the pilot changed it this week), and nuget.org can only unlist a version, not delete it. |
| D4 | Arcline against HUD | **You decide, from a comparison I prepare:** screenshots of the admin next to the list of what Arcline changed and left out (`DesignSystem/design-system/REFERENCE_ANALYSIS.md`). It needs your eyes, since only you have the original screenshots in mind. |
| D5 | Template | **A new repository, `AtyaLibraries/Atya.Templates.Admin`**, with package `Atya.Templates.Admin` and short name `atya-admin`. It is admitted like the other two templates. |

## Work, after approval

1. **Admission (platform and publisher, reviewed by the owner):**
   - a constitution amendment for D1 and D5;
   - policy entries for the eight packages (`symbols: required`) and the template (`symbols: none`);
   - the regenerated allowlist copied to the publisher.
2. **Release readiness in Atya.Admin.** A Sonnet session; the coordinator reviews and runs CI:
   - SourceLink with `.snupkg`, deterministic CI builds and one shared version property;
   - package metadata (description, tags, README per package, icon), and the fonts' OFL licence notice inside `Atya.Admin.Ui`;
   - a secret scan of the whole history (gitleaks or similar), removing anything private from docs, and checking `.gitignore`;
   - `CHANGELOG.md`, and a release section in the README with the order and the commands;
   - CI that runs as a public repository (Free plan limits no longer apply).
3. **Template.** A Sonnet session in the new repository, in parallel with 2:
   - `dotnet new atya-admin -n MyApp` creates what the pilot proved:
     - `Program.cs` with the six modules and `RunAtyaAdminAsync`;
     - one sample module with its own database and a declared list, detail and form page;
     - `appsettings.json` without secrets and a README (user secrets, SQL command, Docker);
     - optionally (`--tests`) a test project.
   - A smoke test in CI: install, create, build, test, then `atya-admin sql`.
   - At first it is built against the local packages. It is switched to `0.1.0-preview.1` once those are published.
4. **Owner:**
   - the D4 decision;
   - make the repository public;
   - approve each production run: eight packages, then the template.
5. **Publish, in dependency order:**
   1. `Atya.Admin.AspNetCore`;
   2. `Ui`, then `Users`, `Access`, `Settings`, `Audit`, `Email` and `SystemInfo`;
   3. the template.

   After each run, check the version on nuget.org.
6. **Proof:**
   - on a clean folder: `dotnet new install Atya.Templates.Admin`, then `dotnet new atya-admin`, then run against PostgreSQL, sign in and open the sample page;
   - the pilot switches from the local feed to nuget.org.

## Done when

- The template and all eight packages are listed on nuget.org at `0.1.0-preview.1`.
- A new app created from the template builds, starts and shows its sample page.
- The pilot builds from nuget.org.
- PLAN.md and the README say how to install.
