# Rewrite to C# (.NET) and Angular

Management decision (Dec 2026): the system moves from Next.js / TypeScript to **ASP.NET Core (C#) + Angular**, on the
same SQL Server database. This file records the decisions and tracks progress page by page.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Branches | New base branch **`dotnet-angular`**, started from `act-sqlserver`. Each phase arrives as a pull request from `claude/sweet-hawking-8wympi-dotnet`. `act-sqlserver` stays untouched and deployable until the switch. | Go-live is never blocked by half-finished work; every step is reviewable. |
| Folders | `server/` (C#) and `client/` (Angular) next to the current app. The Next.js code (`src/`, `prisma/`) stays as the reference until the switch, then is removed. | Side-by-side comparison while porting. |
| .NET | **.NET 8 LTS**, ASP.NET Core Web API with controllers. | Long-term support; what most Windows/IIS servers run. |
| Projects | `SoloScrum.Domain` (business rules, no database), `SoloScrum.Data` (Entity Framework Core + database scripts), `SoloScrum.Api` (endpoints, sign-in, serves the Angular app), `SoloScrum.Tests` (xUnit). | Rules stay testable without a database, like `src/lib` today. |
| Database | **The same SQL Server database, unchanged.** EF Core classes were generated from it. Schema changes are plain numbered SQL scripts in `server/database/`, applied at start-up by `SchemaMigrator`. It recognises the previous version's Prisma migrations, so an existing database is taken over as it is. | No data migration; DBAs can read every script. |
| Ids, dates | New ids are 32-hex-character text (old ids are kept). Calendar dates are `DATE` columns read as UTC midnight; times are UTC; "today" for people is Cairo time. | Same conventions as the previous version. |
| Sign-in | The same cookies (`act_session`, `act_seen`), the same HS256 format with `SESSION_SECRET`, and the same scrypt password hashes (verified with BouncyCastle). Lockout, idle timeout, temporary passwords and the audit log behave as before. | Nobody has to reset a password, and nobody is signed out by the switch. |
| Settings | The **same environment variables** as today (`DATABASE_URL` in the Prisma format, `SESSION_SECRET`, `APP_PASSWORD`, `VIEWER_PASSWORD`, `ADMIN_USERNAME`, `VIEWER_USERNAME`, `APP_URL`, `MS_ENTRA_*`). | DevOps keeps the same settings file. |
| Front end | **Angular 19**, standalone components and signals, **Tailwind CSS 4** with the same ACT theme. Screens keep the same wording. | Same look; the existing browser tests can check the new screens. |
| Hosting | One site: the API serves the built Angular app from `wwwroot`. On Windows: IIS with the ASP.NET Core Hosting Bundle. | One thing to deploy. |
| Excel | ClosedXML (MIT licence). | EPPlus needs a paid licence for commercial use. |
| Rounding | `Num.Round2` etc. round halves up like JavaScript's `Math.round`. | Every figure matches the previous version. |
| SQL generation | EF Core uses `IN (...)` lists (compatibility level 120) instead of `OPENJSON`; no automatic retries. | Works on any SQL Server version ACT runs; transactions stay simple. |

## Progress

| Area | Rules (C#) | API | Angular | Tests |
|---|---|---|---|---|
| Foundation: solution, database scripts, EF Core model | ✅ | ✅ | ✅ | ✅ |
| Sign-in, sign-out, session, idle timeout, lockout, permissions, audit entries | ✅ | ✅ | ✅ | ✅ |
| Menu, layout, brand | — | ✅ | ✅ | ✅ |
| Profile and password change | ✅ | ✅ | ✅ | ✅ |
| Squads, lines of business, members, leave, squad hours | ✅ | ✅ | ✅ | ✅ |
| Settings (working days, holidays, sign-in security, products) | ✅ | ✅ | ✅ | ✅ |
| Backlog, work items, item page, Excel import, backlog export | ✅ | ✅ | ✅ | ✅ (backlog identical to the previous version on 14 filter combinations) |
| Sprints, capacity, pause/resume, close and carry-over, board | ✅ | ✅ | ✅ | ✅ (all 69 sprints identical to the previous version: hours, capacity, scope change, health, burndown) |
| Sprint planning-sheet import (.xlsx and .csv) | ✅ | ✅ | ✅ | ✅ (the same 17 rule tests as the previous version, plus a browser test) |
| Timeline, daily plan (with Excel exports) | ✅ | ✅ | ✅ | ✅ (tasks, overloads and daily plan identical to the previous version on 15 filter combinations) |
| Daily standup (with history export) | ✅ | ✅ | ✅ | ✅ (36 browser checks: notes, off days and the leave they add, other squads following, history, export, viewer, phone) |
| Utilization (record a day, monthly report, department workbook) | ✅ | ✅ | ✅ | ✅ (monthly figures identical to the previous version on 6 month/squad combinations; workbook identical in values, formulas, layout and styling; 28 browser checks) |
| Dashboard, reports, exports, full backup | ✅ | ✅ (all exports, full backup with the same sheets and columns as before) | ✅ | ✅ (105 report views and 7 dashboards identical to the previous version; 43 browser checks) |
| Users, roles, audit log (with Excel export) | ✅ | ✅ | ✅ | ✅ |
| Microsoft sign-in (switched off until IT gives the Entra ID settings) | ✅ | ✅ | ✅ | ✅ (token checks tested against a fake Microsoft: signature, issuer, audience, expiry, nonce, tenant, key change; full browser sign-in through the fake) |
| Parity check against the previous version; IIS deployment guide | ✅ | ✅ | ✅ | ✅ (every screen compared with the previous version on the same data; guide in `DEPLOY_IIS.md`) |

## Small differences from the previous version

- **Utilization workbook:** the formulas are the same. Next to each formula the file also stores the number to show before Excel recalculates. That stored number is now what the formula gives (a sum of the rounded day cells); before, it was the unrounded total, so the two could differ by a fraction of a day.
- **Month names:** September is written "Sep" everywhere (the previous version wrote "Sept" in some places, a quirk of its date library).
- **Order of equal items:** sprints that start on the same day are now always listed in the same order (by name). Before, their order could change from one page load to the next.
- **Charts with many bars:** when labels would overlap, only every few labels are written under the bars. Hovering a bar still shows its name.
- **Daily standup:** pressing Save for someone on leave entered on their member page still stores nothing, as before; it is now explicit in the code instead of a side effect of a locked check box.

## Running it locally

```bash
cd server && dotnet run --project src/SoloScrum.Api --no-launch-profile   # API on ASPNETCORE_URLS, e.g. http://localhost:5100
cd client && npm ci && npx ng serve                                        # Angular dev server, /api proxied to :5100
```

`npx ng build` writes the Angular app into `server/src/SoloScrum.Api/wwwroot`; `dotnet publish` then produces a
single folder to deploy. Installing it on Windows Server with IIS is described in [`DEPLOY_IIS.md`](DEPLOY_IIS.md).
