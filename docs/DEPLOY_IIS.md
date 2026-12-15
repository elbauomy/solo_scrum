# Deploying Solo Scrum (C# and Angular) on Windows Server with IIS

Handover notes for ACT's DevOps engineer. This replaces the Node.js steps in `SQL_SERVER.md` once the switch-over
happens. The database stays the same: the new version reads and writes the same SQL Server database as the
previous one, so no data is moved.

## What the server needs

| Item | Requirement |
|---|---|
| Windows Server | 2016 or newer, with IIS 10 |
| .NET | **ASP.NET Core 8 Hosting Bundle** (latest 8.0.x) from Microsoft. Install it *after* IIS, then run `iisreset` |
| Database | SQL Server 2014 or newer, or Azure SQL. Same database as the previous version, or an empty one, for example `solo_scrum` |
| Database login | Needs to create tables the first time and on new versions (the app applies its own database scripts at start-up), then read and write. Simplest: `db_owner` on this database only |
| HTTPS | Required. The sign-in cookie is only sent over HTTPS. Bind the site to a certificate in IIS |
| Outbound internet | Not needed, except to `login.microsoftonline.com` if "Sign in with Microsoft" is switched on |

Node.js is **not** needed on the server. It is only needed on the machine that builds the release.

## 1. Build the release (on a build machine)

Needs the .NET 8 SDK and Node.js 20 or newer.

```bash
cd client
npm ci
npx ng build
```

```bash
cd server
dotnet publish src/SoloScrum.Api -c Release -o ../publish
```

`npx ng build` puts the Angular app into `server/src/SoloScrum.Api/wwwroot`, and `dotnet publish` copies it into
the `publish` folder together with the server and a ready-made `web.config`. The `publish` folder is the whole
release: zip it and send it to the server.

## 2. Create the site in IIS (first time only)

1. **Application pool:** create a pool, for example `SoloScrum`, with **.NET CLR version = No Managed Code** and
   pipeline mode **Integrated**. Under Advanced Settings set **Start Mode = AlwaysRunning** and
   **Idle Time-out = 0**, so the first visitor of the day does not wait.
2. **Folder:** copy the contents of `publish` to, for example, `D:\Sites\SoloScrum`. Give the pool's identity
   (`IIS AppPool\SoloScrum`) read access to the folder.
3. **Site:** add a website pointing to that folder, using the `SoloScrum` pool, with an **https** binding and the
   company certificate (for example `scrum.act-eg.com`). Optionally add an http binding that redirects to https.

The app must be the **root** of its site (not a virtual directory such as `/scrum`), because the pages and the API
use addresses that start at `/`.

## 3. Settings (environment variables)

Secrets are set as environment variables of the site, **never** in files inside the site folder (a new release
replaces those files, and they can end up in a backup or a zip).

Set them in IIS Manager: select the site → **Configuration Editor** → section `system.webServer/aspNetCore` →
From: **ApplicationHost.config** → `environmentVariables` → add each name and value → **Apply**. Stored this way
they live in IIS's own configuration, outside the site folder, and survive every new release.

| Name | Value |
|---|---|
| `DATABASE_URL` | The database connection. Either an ADO.NET connection string, for example `Server=HOST;Database=solo_scrum;User Id=USER;Password=PASSWORD;Encrypt=True;TrustServerCertificate=False`, or **the same value the previous version used** (`sqlserver://HOST:1433;database=solo_scrum;user=USER;password=PASSWORD;encrypt=true;trustServerCertificate=false`); both are accepted. For Windows authentication with the pool's identity: `Server=HOST;Database=solo_scrum;Integrated Security=True;Encrypt=True` |
| `SESSION_SECRET` | Random text, at least 32 characters. Keep the previous version's value so nobody is signed out at switch-over |
| `APP_PASSWORD` | Used once: on an empty database, the first sign-in creates the owner (`khaled elbauomy`, Administrator) with this password. Ignored once users exist |
| `VIEWER_PASSWORD` | Used once, the same way, for `remoon milad` (Viewer); empty = that user is not created |
| `ADMIN_USERNAME`, `VIEWER_USERNAME` | Optional, to change those two user names |
| `APP_URL` | The public HTTPS address, for example `https://scrum.act-eg.com`. Needed only for Microsoft sign-in |
| `MS_ENTRA_TENANT_ID`, `MS_ENTRA_CLIENT_ID`, `MS_ENTRA_CLIENT_SECRET` | Optional: "Sign in with Microsoft", from ACT's app registration in Microsoft Entra ID. Register `APP_URL/api/auth/microsoft/callback` as the redirect URI (type Web). Leave all three empty to keep the button hidden |
| `ASPNETCORE_ENVIRONMENT` | `Production` |

Restart the application pool after changing a setting.

## 4. Database

Nothing to run by hand. When the app starts it applies any of the numbered scripts in `server/database` that the
database does not have yet, and records each one in the table `SchemaVersions`. On a database created by the
previous version it recognises the steps already applied there and skips them. Every script only adds tables or
columns; none removes data.

If the DBA prefers to run the scripts personally: run the scripts in `server/database` in number order with
`sqlcmd -I` (or SQL Server Management Studio), then set `SKIP_DB_MIGRATE` = `true` in the site's settings so the
app does not try. The scripts are plain SQL and can be read before running.

## 5. Check it works

1. Browse to the site. The sign-in page appears.
2. Sign in as the owner. On an empty database this creates the owner with `APP_PASSWORD`.
3. Open Dashboard, Backlog and Reports, and download one Excel export.

If the site shows "HTTP Error 500.30" or "500.31", the app could not start. The usual causes are a missing
`DATABASE_URL` or `SESSION_SECRET`, a `SESSION_SECRET` shorter than 32 characters, or a database the pool cannot
reach. To see the reason, set `stdoutLogEnabled="true"` in the site's `web.config`, create a `logs` folder the pool
can write to, recycle the pool and read `logs\stdout_*.log`. Switch it off again afterwards. The Windows Event
Viewer (Application log, source "IIS AspNetCore Module V2") also shows start-up errors.

## 6. Installing a new version

1. Put `app_offline.htm` (any short page, for example "Updating, back in a minute") in the site folder. IIS stops
   the app and shows that page.
2. Copy the new `publish` contents over the old ones.
3. Delete `app_offline.htm`. The app starts and applies any new database scripts.

Rollback: copy the previous release back the same way. Database scripts only add things, so the previous release
keeps working on the updated database.

## 7. Switch-over from the Node.js version

1. Take a database backup.
2. Stop the Node.js service.
3. Install this version against the **same** database with the **same** `SESSION_SECRET`, and point the same
   address at it. Users, passwords, sprints, history and settings carry over unchanged.
4. After a few days without issues, remove the Node.js service and its folder.
