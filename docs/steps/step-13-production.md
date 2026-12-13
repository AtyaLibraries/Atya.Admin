# Step 13 — Production setup: contract

Make running an app with Atya.Admin in production safe and documented, **including on more than one server**. Two parallel pieces:
- **A, core production:** encryption keys, reverse proxies, configuration warnings, the System page and the deployment guide.
- **B, several servers:** email delivery ownership, previews stored in the database, and cache refresh.

Change this file only through the coordinator.

## A1. Encryption keys (ASP.NET Core Data Protection)

These keys protect the session cookie, the two-factor cookies and the invitation, password-reset and email-confirmation links. Today they are kept in the default location: a folder on the server (inside a container: lost on every redeploy) and not shared between servers. Then a redeploy signs everyone out and breaks every emailed link.

- **Keys move to PostgreSQL.**
  - Package `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` 10.0.16.
  - `AdminIdentityDbContext` implements `IDataProtectionKeyContext`, giving the table `identity.data_protection_keys` (migration **`AddDataProtectionKeys`**).
  - `AddAtyaAdmin` calls `AddDataProtection().SetApplicationName(...).PersistKeysToDbContext<AdminIdentityDbContext>()`.
- **Options** under `Admin:DataProtection`:

  | Option | Default | Meaning |
  |---|---|---|
  | `PersistKeysToDatabase` | `true` | `false` = the host configures Data Protection itself; the platform does nothing |
  | `ApplicationName` | `"Atya.Admin"` | Shared by every server of one app; different apps on one database must use different names |
  | `CertificatePath` + `CertificatePassword` | none | A PFX file whose certificate encrypts the keys at rest (`ProtectKeysWithCertificate`) |
  | `CertificateThumbprint` | none | The same, from the machine's certificate store (CurrentUser\My, then LocalMachine\My) |

  - Path and thumbprint together, a file that doesn't exist, a wrong password, or a certificate without a private key → **ADM0023** at startup, with the reason (never the password).
  - Set `UnprotectKeysWithAnyCertificate` for the same certificate, so a later rotation can add the old one.
- The migration is in the identity scripts, so `scripts/migrations-sql.ps1` picks it up automatically. Check that it does.

## A2. Reverse proxies

Today the sign-in rate limit, the audit log, the session list and the alert emails all use the **connection's** IP address. Behind a proxy that is the proxy's IP, so one attacker can lock everyone out of signing in, and the audit log shows only the proxy.

- **Options** under `Admin:ForwardedHeaders`:

  | Option | Default | Meaning |
  |---|---|---|
  | `Enabled` | `false` | Turns forwarded-header handling on |
  | `KnownProxies` | `[]` | Proxy IPs to trust |
  | `KnownNetworks` | `[]` | Proxy networks to trust, in CIDR (`10.0.0.0/8`) |
  | `ForwardLimit` | `1` | How many proxy hops to accept |
  | `TrustAllProxies` | `false` | Only for proxies the app can't be reached around (some PaaS); clears the known lists |

- **When enabled**, the platform's startup filter runs `UseForwardedHeaders` **first** (before the security headers and the rate limiter) with `XForwardedFor | XForwardedProto`. **Never `XForwardedHost`**: links use `Admin:PublicBaseUrl` (see A3).
- **ADM0024** if `Enabled` is set with no known proxies or networks and `TrustAllProxies` off, or if a CIDR or IP is malformed.
- **Hosts that call `UseForwardedHeaders` themselves** keep `Enabled` false. Document that it must come before `MapAtyaAdmin`.

## A3. Configuration warnings

A singleton `AdminConfigurationWarnings` (internal; read through `IAdminConfigurationWarnings` in core). Each warning has a stable code, a short message and what to do.

| Code | When | Kind |
|---|---|---|
| `ADMW001` | Production, keys in the database without a certificate | startup |
| `ADMW002` | Production, Email module installed, `Admin:PublicBaseUrl` not set (links would follow the request's Host header) | startup |
| `ADMW003` | `Admin:Bootstrap:Password` is still configured and users exist | startup (after the bootstrap step) |
| `ADMW004` | Production and `RequireTwoFactorForSuperAdmins` is false | startup |
| `ADMW005` | Production and `Admin:Database:ApplyMigrationsOnStartup` is true | startup |
| `ADMW006` | A request reached `/admin` or `/api/admin` with `X-Forwarded-For` while forwarded headers are off | at runtime, the first time |
| `ADMW007` | Production and a request reached `/admin` or `/api/admin` over plain HTTP, so the session cookie is not `Secure` | at runtime, the first time |

- **Logging:** each warning is logged once at Warning level, when it first applies.
- **Health check:** a new check `admin-configuration`, tagged ready, reports **Degraded** with the codes when any warning applies, and Healthy otherwise. Degraded keeps `/health/ready` at HTTP 200, so the instance stays in the load balancer.
- **System page:** `GET /api/admin/system/info` gains `warnings: [{ code, message, action }]`, newest kind first. The System page shows a panel **"Configuration warnings"** with one Alert (warning tone) per item, or "No configuration warnings." when there are none.
- Production means `IHostEnvironment.IsProduction()`. Tests set the environment explicitly.

## A4. Deployment guide (`docs/deployment.md`) and README

- **Checklist first**, one line per item with a link: HTTPS, `PublicBaseUrl`, secrets, migrations, keys plus certificate, proxy, two-factor for super-admins, removing the bootstrap password, health probes, backups, logs.
- **Configuration reference:** a table of every `Admin:*` option (security, email, database, data protection, forwarded headers, cache), with its default and environment variable name.
- **Containers:** a sample `Dockerfile` for an app (multi-stage `dotnet publish`; the UI is already inside the `Atya.Admin.Ui` package, so no Node.js is needed) and environment variables.
- **Reverse proxy:** nginx and YARP examples, plus what to set in `Admin:ForwardedHeaders`.
- **Several servers:** what is shared and what is per server, matching part B exactly:
  - the sign-in rate limit and the email verification throttle are **per server**, so the limits multiply;
  - caches refresh within `Admin:CacheRefreshSeconds`;
  - email ownership.
- **Database:**
  - one schema per module;
  - applying the scripts, identity first;
  - backups with `pg_dump`, noting that `identity.data_protection_keys` must be in every backup and restore;
  - user rights (the app user needs DML only when migrations are off).
- **Upgrading:** read the changelog, apply the scripts, then deploy.
- **README:** shorten "Production" to the essentials and link the guide; add ADM0023 and ADM0024, the ADMW codes and the new options.

## B1. Email delivery on several servers

Today `EmailRecovery` fails every `queued` row older than its own start. On a second server that includes rows the first server is still sending.

- **Ownership:**
  - New columns on `email.deliveries`: `owner` (text, the server's random instance id, created once per process) and `heartbeat_at` (timestamptz). Migration **`AddDeliveryOwner`**.
  - A row is created with this server's `owner` and `heartbeat_at = now`.
  - The worker updates `heartbeat_at` of all its own queued rows **every 30 seconds**.
- **Sweep:**
  - Replaces the startup-only recovery. It runs at startup and every minute.
  - It fails rows that are `queued`, owned by another server (or with no owner) and whose heartbeat is older than **2 minutes**, with the existing "Interrupted by a restart." error.
  - A server never fails its own rows.
- **Claiming:** before sending, the worker checks with one conditional update that the row is still `queued` and owned by it. If a sweep already failed it, it doesn't send.
- **Tests (two hosts on one database):**
  - Host B starting doesn't fail host A's fresh rows.
  - A's rows are failed after A stops and its heartbeat goes stale (use the test clock).
  - A row failed by a sweep is never sent.
  - The existing recovery tests still pass, or are updated to the new rule.

## B2. Template previews in the database

Today a preview id lives in one server's memory, so the preview frame can land on another server and show nothing.

- **Storage:**
  - New table `email.template_previews`: `id` (text PK, random, 128-bit URL-safe), `user_id` (uuid), `html` (text), `expires_at`. Migration **`AddTemplatePreviews`**, which may share a migration with B1 if that is simpler. Say which.
  - Same rules as today: valid for 5 minutes, only for the user who created it, and at most the newest few per user (keep today's limit).
  - Expired rows are deleted by the existing email retention job, or opportunistically when a preview is created.
- **Behaviour:** the API and its headers stay exactly the same.
- **Test:** a preview created on host A opens on host B; another user gets 404.

## B3. Caches on several servers

`DatabaseAdminSettings` and `EmailTemplateStore` cache until a write on the same server.

- New option **`Admin:CacheRefreshSeconds`** (default **30**, min 0; 0 = no cache).
- A cached value older than the refresh time is loaded again on the next read. A write still clears the local cache at once.
- Update the comments that say "single instance".
- **Test:** host B sees a setting changed through host A once the refresh time passes (test clock), and at once with 0.
- Login rate limit and verification throttle stay per server; part A documents that.

## Ownership of files

| Piece | Files |
|---|---|
| **A** | core security, options and pipeline files, `AdminIdentityDbContext` and its migration, `AdminOptions` (`DataProtection`, `ForwardedHeaders`), the SystemInfo module and the System page UI, `docs/deployment.md`, README "Production" and the ADM/ADMW tables, e2e for the System page |
| **B** | `src/Atya.Admin.Email`, `src/Atya.Admin.Settings`, `AdminOptions.CacheRefreshSeconds` (one property; the coordinator resolves the merge) |

Each piece adds its own tests in `tests/Atya.Admin.Tests`, in new files where possible.

## Tests for A

- **Keys:**
  - A session cookie and an invitation link created by host A work on host B with the same database. Restarting the host keeps them valid.
  - A certificate from a generated self-signed PFX encrypts the stored XML (it contains `EncryptedKey`).
  - ADM0023 for each bad certificate case.
- **Forwarded headers:**
  - With a known proxy, the audit IP, the session IP and the rate limit use the client IP from `X-Forwarded-For`.
  - From an unknown proxy, the header is ignored.
  - ADM0024 cases.
- **Warnings:**
  - each ADMW code appears when its condition is met and not otherwise;
  - each is logged once;
  - the health check is Degraded or Healthy accordingly;
  - `system/info` returns the warnings.
- **E2E:** the System page shows the warnings panel; axe on it.
