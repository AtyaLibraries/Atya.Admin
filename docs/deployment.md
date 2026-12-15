# Deploying an app with Atya.Admin

How to run an app that uses Atya.Admin in production, on one server or several.

## Checklist

- [ ] The app is reachable over [HTTPS only](#https).
- [ ] `Admin:PublicBaseUrl` is set to the [public address](#https).
- [ ] Secrets are in environment variables or a secret store, [not in `appsettings.json`](#secrets).
- [ ] The [database scripts](#database) are applied, and migrations at startup are off.
- [ ] The [encryption keys](#encryption-keys) are protected with a certificate.
- [ ] Behind a proxy, [forwarded headers](#reverse-proxy) are configured.
- [ ] [Two-factor sign-in for super-admins](#first-administrator-and-super-admins) is required.
- [ ] The [bootstrap password](#first-administrator-and-super-admins) is removed after the first start.
- [ ] [Health probes](#health-probes) are wired to the orchestrator or load balancer.
- [ ] [Backups](#backups) run, include `identity.data_protection_keys`, and a restore was tried.
- [ ] [Logs](#logs-and-configuration-warnings) are collected, and no `ADMW` warning is left.

## HTTPS

Serve the app over HTTPS only. The session cookie is marked `Secure` only when the request is HTTPS, so over plain HTTP it can be read on the network. End TLS either in the app (Kestrel) or in a [proxy](#reverse-proxy); in your host, `UseHsts()` and `UseHttpsRedirection()` are still yours to add.

Set `Admin:PublicBaseUrl`, for example `https://admin.example.com`. Links in invitation, password reset and verification emails start with it. Without it they follow the `Host` header of the request, which a sender can forge. Also limit `AllowedHosts` to your host names.

Passkeys are bound to the host name people use (or `Admin:Security:Passkeys:ServerName`), so decide on the address before users register them.

## Secrets

The connection string, the SMTP password, the certificate password and the bootstrap password belong in environment variables or a secret store (user secrets are for development only). An environment variable replaces every `:` of a key with `__`: `Admin:Email:Smtp:Password` is `Admin__Email__Smtp__Password`.

## First administrator and super-admins

For the first start only, set `Admin:Bootstrap:Email` and `Admin:Bootstrap:Password`. The administrator is created only when the user table is empty. Sign in, turn on two-factor sign-in or add a passkey, then **remove the bootstrap password** from the configuration. While it is still there, the app reports `ADMW003`.

Set `Admin:Security:RequireTwoFactorForSuperAdmins` to `true`. A super-admin with neither two-factor sign-in nor a passkey then has no permissions until they set one up.

## Encryption keys

ASP.NET Core Data Protection keys protect the session cookie, the two-factor cookies and the invitation, password reset and email confirmation links. Atya.Admin keeps them in PostgreSQL (`identity.data_protection_keys`), so they survive a redeploy and every server shares them. Whoever can read that table, or a backup of it, can forge sessions and links, so encrypt the keys with a certificate.

Create one (a self-signed certificate is enough; it only encrypts the keys):

```sh
openssl req -x509 -newkey rsa:3072 -sha256 -days 1825 -nodes -subj "/CN=MyApp Data Protection" -keyout dp.key -out dp.crt
openssl pkcs12 -export -inkey dp.key -in dp.crt -out dp.pfx
```

Then point the app at it, with one of:

- `Admin:DataProtection:CertificatePath` and `CertificatePassword`: a PFX file, readable by the app's user. A relative path starts at the content root.
- `Admin:DataProtection:CertificateThumbprint`: a certificate with its private key in `CurrentUser\My` or `LocalMachine\My` (on Linux only `CurrentUser\My`).

A certificate that cannot be used stops the app at startup with `ADM0023`.

- Every server needs the same certificate and the same `Admin:DataProtection:ApplicationName`. Two different apps on one database need different names.
- Keep a copy of the certificate and its password apart from the database backups. Without it the stored keys cannot be read.
- Replacing the certificate is not free: there is no setting for an older one, so keys encrypted with it can no longer be read. Users have to sign in again, and emailed links that are still pending have to be sent again.
- To configure Data Protection yourself (another key store, a key vault), set `Admin:DataProtection:PersistKeysToDatabase` to `false`. The platform then changes nothing about Data Protection, and the other `Admin:DataProtection` options are ignored.

## Reverse proxy

The sign-in rate limit, the audit log, the session list and the alert emails use the client's IP address. Behind a proxy that is the proxy's address unless forwarded headers are on: one attacker could then lock everybody out of signing in.

```json
{
  "Admin": {
    "ForwardedHeaders": {
      "Enabled": true,
      "KnownProxies": [ "10.0.0.10" ],
      "KnownNetworks": [ "10.1.0.0/16" ]
    }
  }
}
```

- The platform reads `X-Forwarded-For` and `X-Forwarded-Proto` before anything else in the pipeline. It never reads `X-Forwarded-Host`; keep the original `Host` header in the proxy.
- Headers are accepted only from `KnownProxies` and `KnownNetworks`. Loopback is not trusted unless you list it (`127.0.0.1`, `::1`).
- `ForwardLimit` is the number of proxies in front of the app. With two (for example a CDN and then nginx), set `2` and list both.
- `TrustAllProxies` accepts the headers from anyone. Use it only when the app cannot be reached around the proxy (some hosting platforms), because otherwise a client chooses its own IP address.
- Enabling it without a trusted proxy, or with a malformed address or network, stops the app with `ADM0024`.

If your host already calls `UseForwardedHeaders` itself, leave `Enabled` off and call it before `MapAtyaAdmin()`. Note that the sign-in rate limit runs before your host's middleware and still counts the proxy's address then, so prefer `Admin:ForwardedHeaders`.

### nginx

```nginx
server {
    listen 443 ssl;
    server_name admin.example.com;
    ssl_certificate     /etc/nginx/tls/admin.crt;
    ssl_certificate_key /etc/nginx/tls/admin.key;

    location / {
        proxy_pass         http://127.0.0.1:8080;
        proxy_set_header   Host              $host;
        proxy_set_header   X-Forwarded-For   $proxy_add_x_forwarded_for;
        proxy_set_header   X-Forwarded-Proto $scheme;
    }
}
```

With this on the same machine, set `KnownProxies` to `[ "127.0.0.1", "::1" ]`.

### YARP

YARP sends `X-Forwarded-For` and `X-Forwarded-Proto` by itself. Keep the original host name:

```json
{
  "ReverseProxy": {
    "Routes": {
      "admin": {
        "ClusterId": "app",
        "Match": { "Path": "{**catch-all}" },
        "Transforms": [ { "RequestHeaderOriginalHost": "true" } ]
      }
    },
    "Clusters": {
      "app": { "Destinations": { "app1": { "Address": "http://10.1.0.5:8080/" } } }
    }
  }
}
```

In the app, list the YARP server's address in `KnownProxies`.

## Containers

The admin UI is already built and inside the `Atya.Admin.Ui` package, so the image needs no Node.js. A `Dockerfile` for an app `MyApp`, built from the folder that holds `MyApp/` (with a `nuget.config` there if the packages come from your own feed):

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish MyApp/MyApp.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "MyApp.dll"]
```

`COPY . .` copies everything under the folder, so put a `.dockerignore` next to the `Dockerfile`'s build context (the folder you run `docker build` in), or `bin`, `obj` and a local packages folder end up in the build:

```text
**/bin/
**/obj/
packages/
```

(`packages/` is for a `globalPackagesFolder` of that name; leave your local feed out of this list.)

### Packages from a local feed

`docker build` sees only the folder you build from, its *build context*. Until the packages come from nuget.org, the context must hold:

- `nuget.config`, naming the feed with a relative path;
- the feed itself, for example `.feed/` with the `.nupkg` files (copy them there before building);
- `Directory.Packages.props` and `Directory.Build.props`, if you use central package management or shared build settings.

```xml
<configuration>
  <packageSources>
    <clear />
    <add key="atya-local" value=".feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
```

```sh
cp ../artifacts/packages/*.nupkg .feed/       # a feed outside the context cannot be read
docker build -f MyApp/Dockerfile -t myapp .
```

The environment of the container, with the secrets coming from your orchestrator's secret store:

```sh
ASPNETCORE_ENVIRONMENT=Production
ConnectionStrings__Admin=Host=db;Database=myapp;Username=myapp_app;Password=...
AllowedHosts=admin.example.com
Admin__PublicBaseUrl=https://admin.example.com
Admin__Security__RequireTwoFactorForSuperAdmins=true
Admin__DataProtection__CertificatePath=/run/secrets/dp.pfx
Admin__DataProtection__CertificatePassword=...
Admin__ForwardedHeaders__Enabled=true
Admin__ForwardedHeaders__KnownNetworks__0=172.18.0.0/16
Admin__Email__Smtp__Host=smtp.example.com
Admin__Email__Smtp__UserName=...
Admin__Email__Smtp__Password=...
```

## Several servers

Run the same version with the same configuration against one database, behind a load balancer. Sticky sessions are not needed.

**Shared** (in PostgreSQL): users, roles, sessions, encryption keys, settings, the audit log, email templates, template previews and the email delivery log.

**Per server:**

- The **sign-in rate limit**: each server counts on its own, so with three servers one IP address can make up to three times `PermitLimit` attempts per window. The per-account lockout is shared.
- The **email verification throttle** (3 emails per user in 10 minutes), for the same reason.
- **Configuration warnings** and the health checks: each server reports what it has seen.
- **Caches** of settings and email templates. A change is visible at once on the server that made it, and on the others within `Admin:CacheRefreshSeconds` (default 30; `0` turns the cache off).

**Emails** are sent by the server that queued them. Each queued email records its owner, and the owner refreshes a heartbeat on its queued emails every 30 seconds. At startup and every minute, each server marks as failed ("Interrupted by a restart.") the queued emails of other servers whose heartbeat is older than 2 minutes. A server never fails its own, and an email marked as failed is not sent. Keep the servers' clocks synchronised (NTP), because the heartbeats are compared by time.

**Template previews** are stored in the database, so the preview opens whichever server answers. A preview is valid for 5 minutes and only for the user who created it, and only the newest few per user are kept.

With several servers, apply the database scripts before deploying instead of migrating at startup.

## Database

Each part has its own PostgreSQL schema: `identity` (the platform), and `settings`, `audit`, `email` and `profile` (the Settings, Audit, Email and Users modules). Your own modules bring their own.

### Writing the SQL scripts

In production, migrations do not run at startup unless `Admin:Database:ApplyMigrationsOnStartup` is `true`. Your app writes the idempotent SQL of the version you deploy itself, one file per schema, your own modules' schemas included:

```sh
dotnet MyApp.dll atya-admin sql --output ./sql       # the published app
dotnet run -- atya-admin sql --output ./sql          # from the project folder
```

The command prints the files it wrote and exits with code 0 without starting the web server. It needs no database and no connection string, so it can run in the build pipeline; the scripts are UTF-8 without a byte order mark. It works when `Program.cs` ends with `await app.RunAtyaAdminAsync();` instead of `await app.RunAsync();`. A wrong command prints the usage and exits with a non-zero code. In a container the arguments go after the image name, and the container's user must be able to write to the mounted folder: `docker run --rm -v "$PWD/sql:/sql" myapp atya-admin sql --output /sql`.

### Applying the schema

Apply `identity.sql` first, then the other files the command wrote. For an app with the Settings, Audit, Email and Users modules:

```sh
psql "$ADMIN_DB" -v ON_ERROR_STOP=1 -f identity.sql
psql "$ADMIN_DB" -v ON_ERROR_STOP=1 -f settings.sql
psql "$ADMIN_DB" -v ON_ERROR_STOP=1 -f audit.sql
psql "$ADMIN_DB" -v ON_ERROR_STOP=1 -f email.sql
psql "$ADMIN_DB" -v ON_ERROR_STOP=1 -f profile.sql
# and one for each schema of your own modules
```

A script can be applied again: what is already there is skipped.

While a schema is behind, the app logs a warning at startup and `/health/ready` reports Unhealthy, naming the schemas. Restart after applying the scripts.

### User rights

Run the scripts as the database owner. With migrations off, the app's own user only reads and writes data. After the scripts (here the owner is `myapp_owner`, the app is `myapp_app`; list the schemas you have, your modules' included):

```sql
GRANT CONNECT ON DATABASE myapp TO myapp_app;
GRANT USAGE ON SCHEMA identity, settings, audit, email, profile TO myapp_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA identity, settings, audit, email, profile TO myapp_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA identity, settings, audit, email, profile TO myapp_app;
ALTER DEFAULT PRIVILEGES FOR ROLE myapp_owner IN SCHEMA identity, settings, audit, email, profile
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO myapp_app;
ALTER DEFAULT PRIVILEGES FOR ROLE myapp_owner IN SCHEMA identity, settings, audit, email, profile
    GRANT USAGE, SELECT ON SEQUENCES TO myapp_app;
```

A new schema in a later version needs the same grants.

### Backups

```sh
pg_dump --format=custom --file=myapp.dump "$ADMIN_DB"
```

Back up the whole database. `identity.data_protection_keys` must be part of every backup and restore: without the keys that were in use, everybody is signed out and pending emailed links stop working. Treat backups as secrets; they hold password hashes and, without a certificate, readable keys. Keep the certificate elsewhere, and try a restore from time to time.

## Upgrading

1. Read what changed in the new version (its release notes, or the commit history until releases are published).
2. Back up the database.
3. [Write the SQL scripts](#writing-the-sql-scripts) with the new build and apply them.
4. Deploy the app.

Coming from a version that did not keep the encryption keys in the database: users have to sign in again once, and pending invitation, password reset and verification links have to be sent again.

## Health probes

| Path | Use it for |
|---|---|
| `/health/live` | Restarting a hung instance. It does not look at the database. |
| `/health/ready` | Sending traffic. HTTP 503 while PostgreSQL is unreachable or migrations are pending. |
| `/health` | All checks. |

The `admin-configuration` check reports **Degraded** while a configuration warning applies. Degraded is still HTTP 200, so the instance stays in the load balancer.

## Logs and configuration warnings

Collect the app's logs. Each configuration warning is logged once at Warning level when it first applies, is part of the `admin-configuration` health check, and is listed on the **System** page.

| Code | When | What to do |
|---|---|---|
| `ADMW001` | Production, keys in the database without a certificate | Configure a [certificate](#encryption-keys) |
| `ADMW002` | Production, Email module installed, `Admin:PublicBaseUrl` not set | Set it |
| `ADMW003` | `Admin:Bootstrap:Password` is still configured and users exist | Remove it |
| `ADMW004` | Production, two-factor not required for super-admins | Set `Admin:Security:RequireTwoFactorForSuperAdmins` to `true` |
| `ADMW005` | Production, migrations applied at startup | Apply the scripts instead |
| `ADMW006` | A request to `/admin` or `/api/admin` carried `X-Forwarded-For` while forwarded headers are off | Configure the [proxy](#reverse-proxy) |
| `ADMW007` | Production, a request to `/admin` or `/api/admin` came over plain HTTP | Use [HTTPS](#https); behind a proxy, enable forwarded headers |

"Production" means the hosting environment is `Production`. `ADMW006` and `ADMW007` appear with the first such request. A warning stays until the app restarts.

## Configuration reference

Module settings (sender address, retention times and so on) are changed on the Settings page and stored in the database. The options below are configuration. The connection string is `ConnectionStrings:Admin` (`ConnectionStrings__Admin`).

| Option | Default | Environment variable |
|---|---|---|
| `Admin:PublicBaseUrl` | none | `Admin__PublicBaseUrl` |
| `Admin:CacheRefreshSeconds` | `30` (`0`: no cache) | `Admin__CacheRefreshSeconds` |
| **Bootstrap** | | |
| `Admin:Bootstrap:Email` | none | `Admin__Bootstrap__Email` |
| `Admin:Bootstrap:Password` | none | `Admin__Bootstrap__Password` |
| `Admin:Bootstrap:DisplayName` | `Administrator` | `Admin__Bootstrap__DisplayName` |
| **Security** | | |
| `Admin:Security:IdleTimeoutMinutes` | `30` | `Admin__Security__IdleTimeoutMinutes` |
| `Admin:Security:AbsoluteSessionHours` | `12` | `Admin__Security__AbsoluteSessionHours` |
| `Admin:Security:SessionRetentionDays` | `30` | `Admin__Security__SessionRetentionDays` |
| `Admin:Security:LoginRateLimit:PermitLimit` | `10` | `Admin__Security__LoginRateLimit__PermitLimit` |
| `Admin:Security:LoginRateLimit:WindowSeconds` | `60` | `Admin__Security__LoginRateLimit__WindowSeconds` |
| `Admin:Security:RequireTwoFactorForSuperAdmins` | `false` | `Admin__Security__RequireTwoFactorForSuperAdmins` |
| `Admin:Security:Passkeys:ServerName` | the request host | `Admin__Security__Passkeys__ServerName` |
| `Admin:Security:InvitationLifetimeHours` | `72` | `Admin__Security__InvitationLifetimeHours` |
| `Admin:Security:PasswordResetLifetimeMinutes` | `60` | `Admin__Security__PasswordResetLifetimeMinutes` |
| `Admin:Security:EmailConfirmationLifetimeHours` | `24` | `Admin__Security__EmailConfirmationLifetimeHours` |
| `Admin:Security:RequireConfirmedEmail` | `false` | `Admin__Security__RequireConfirmedEmail` |
| **Email** | | |
| `Admin:Email:Smtp:Host` | none (nothing is sent) | `Admin__Email__Smtp__Host` |
| `Admin:Email:Smtp:Port` | `587` | `Admin__Email__Smtp__Port` |
| `Admin:Email:Smtp:Security` | `StartTls` (or `SslOnConnect`, `None`) | `Admin__Email__Smtp__Security` |
| `Admin:Email:Smtp:UserName` | none | `Admin__Email__Smtp__UserName` |
| `Admin:Email:Smtp:Password` | none | `Admin__Email__Smtp__Password` |
| **Database** | | |
| `Admin:Database:ApplyMigrationsOnStartup` | on in Development only | `Admin__Database__ApplyMigrationsOnStartup` |
| **Data protection** | | |
| `Admin:DataProtection:PersistKeysToDatabase` | `true` | `Admin__DataProtection__PersistKeysToDatabase` |
| `Admin:DataProtection:ApplicationName` | `Atya.Admin` | `Admin__DataProtection__ApplicationName` |
| `Admin:DataProtection:CertificatePath` | none | `Admin__DataProtection__CertificatePath` |
| `Admin:DataProtection:CertificatePassword` | none | `Admin__DataProtection__CertificatePassword` |
| `Admin:DataProtection:CertificateThumbprint` | none | `Admin__DataProtection__CertificateThumbprint` |
| **Forwarded headers** | | |
| `Admin:ForwardedHeaders:Enabled` | `false` | `Admin__ForwardedHeaders__Enabled` |
| `Admin:ForwardedHeaders:KnownProxies` | empty | `Admin__ForwardedHeaders__KnownProxies__0` |
| `Admin:ForwardedHeaders:KnownNetworks` | empty | `Admin__ForwardedHeaders__KnownNetworks__0` |
| `Admin:ForwardedHeaders:ForwardLimit` | `1` | `Admin__ForwardedHeaders__ForwardLimit` |
| `Admin:ForwardedHeaders:TrustAllProxies` | `false` | `Admin__ForwardedHeaders__TrustAllProxies` |
