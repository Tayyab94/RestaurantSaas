# CLAUDE.md

Instructions for Claude (and any other AI assistant) working in this repository. **Read this file first in every session.**

## 1. What this project is

**RestoPOS**: one licensed system for restaurants, cafes, bakeries and retail shops. Built by two people: the lead developer (owner) and Claude.

Three ways of use from one code base:

| Way of use | What runs | Database |
|---|---|---|
| **Desktop, standalone** | The MAUI app runs the whole application itself on one PC | SQL Server or PostgreSQL on the same PC |
| **Web, cloud** | `RestaurantSaaS.Web` hosted by us (many businesses = tenants) | SQL Server or PostgreSQL |
| **Web, on-premise server** | The same Web project as a Windows Service in the restaurant (LAN) | SQL Server or PostgreSQL |

The desktop app can also run **Connected** (screens only, calls the Web API). The REST API (`/api/v1`) also serves the **mobile app that will be built later**.

**Fixed decisions (do not change silently):** only **SQL Server and PostgreSQL** (no SQLite anywhere); no MediatR (small built-in dispatcher); offline sync is not in Release 1.0; the API lives inside the Web project; all 236 tables exist as entity classes; EF Core code first.

## 2. Working agreements with the owner

- The owner writes **Roman Urdu mixed with English**. Reply in simple Roman Urdu (technical words stay English). Be short and clear. Code, comments, commit messages and documents are in **English with simple words**.
- Build **one module at a time**, in the order of the Development Flow. Start from the module's "done when" check.
- When the owner already has the project, give **only the changed and new files** (a patch zip with the same folder paths, plus a list). Do not resend the whole project unless asked.
- **Unit tests are on hold.** Do not write new tests unless the owner asks. Keep the existing tests compiling when you change a signature.
- **Never say code was compiled, run or tested if it was not.** The environment may have no .NET SDK. Say so, and ask for build errors.
- If a decision must change, say it clearly and update the documents (SRS, Database Schema, Architecture, FRS, Module Status, README).
- When a module is finished: update the FRS statuses, the Module Status Report and the README.
- Before writing code, **verify names against the real code** (entity properties, enum members, method signatures). Most build errors so far came from guessed names or overloads.

## 3. Commands

```powershell
dotnet build RestaurantSaaS.slnx
dotnet test
dotnet run --project src/RestaurantSaaS.Web          # web, https://localhost:7080
# Desktop: open in Visual Studio, set RestaurantSaaS.Desktop as startup, run on "Windows Machine"
```

Migrations (code first, one project per database). In Package Manager Console:

```powershell
$env:Database__Provider = "SqlServer"                 # or "PostgreSql"
Add-Migration <Name> -Project RestaurantSaaS.Migrations.SqlServer -StartupProject RestaurantSaaS.Web -OutputDir Migrations
Remove-Migration  -Project RestaurantSaaS.Migrations.SqlServer -StartupProject RestaurantSaaS.Web -Force
```

Or `scripts/add-migration.ps1 -Provider <SqlServer|PostgreSql> -Name <Name>`. A schema change needs **one migration per supported database**. **Until the first client goes live**, delete the migration, drop the databases (`RestaurantSaaS` for web, `RestoPOS_Desktop` for desktop) and create `Initial` again.

Development sign-ins (Development and Debug builds only): SuperAdmin `superadmin` / `ChangeMe!123` (empty business code); demo Owner business code `DEMO`, `owner` / `Demo@12345`. Reset codes are written to the log (`Verification:LogCodes`).

## 4. Solution structure and the dependency rule

```
src/RestaurantSaaS.Contracts        DTOs, paging, UI service interfaces, ServiceException   (no dependencies)
src/RestaurantSaaS.Domain           236 entities, enums, Permissions catalog, SystemRoles   (no dependencies)
src/RestaurantSaaS.Application      requests + handlers, validators, authorization, Local services
src/RestaurantSaaS.Infrastructure   AppDbContext, configurations, interceptors, hasher, seeding, license key/file/fingerprint services
src/RestaurantSaaS.Migrations.SqlServer / .PostgreSql   migrations of one provider each
src/RestaurantSaaS.Shared.UI        Razor class library: ALL screens, components, CSS, AuthSession (web and desktop)
src/RestaurantSaaS.Web              server: Blazor host + REST API + SignalR + hourly license job
src/RestaurantSaaS.Desktop          MAUI Blazor Hybrid: Standalone or Connected
tests/ UnitTests, IntegrationTests
```

Dependencies point inward only. `Shared.UI` references Contracts (and Domain for permission keys only), **never EF Core or Application**.

The UI calls **service interfaces** from `Contracts` (for example `IUserService`). Two implementations: **Local** (in-process, in `Application/Services`, used by the Web pages and the standalone desktop app) and **Remote** (HTTP, in `Shared.UI/Services/Remote`, used by the connected desktop app and later the mobile app).

## 5. Patterns you must follow

**Use case = one request + one handler (+ validator), no business logic anywhere else.**

```csharp
[RequirePermission(Permissions.UserView)]
public sealed record GetUsersPageQuery(PageRequest Page) : IRequest<PagedResult<UserListItemDto>>;
```

- **Default deny.** A request needs a signed-in user unless it has `[AllowAnonymousRequest]`. `[RequirePermission]` adds a permission. The SuperAdmin passes all permission checks. Pages use `[Authorize(Policy = Permissions.X)]` (one policy per permission).
- Expected failures throw `AppException` types (`RequestRejectedException`, `UnauthorizedException`, `ForbiddenException`, `LicenseException` = HTTP 402) with a stable code. The UI only sees `ServiceException`.
- **Audit** sensitive actions with `AuditTrail.Add(...)` before `SaveChangesAsync` (never put a password, PIN, token or license key in it).
- Any table is reached with `db.Set<TEntity>()` (or add a typed `DbSet` to `IApplicationDbContext`).
- Paging: offset (`PageRequest`/`PagedResult`, default 25, max 100, whitelisted sort columns, `Id` last) for back-office lists; cursor (date column + `Id`, never `Id` alone because SQL Server does not order Guid v7 by time) for large growing lists; none for live boards.
- Time from `IClock`. Money is `decimal`. List queries use `AsNoTracking`, projection and paging.
- **Selling requests** (order, payment, bill: M09, M11) must carry `[RequireActiveLicense]`.

**Data layer (applied automatically by `AppDbContext` and `AuditingInterceptor`):** Guid v7 ids created by the app; audit columns; Delete becomes soft delete; other tenants' rows are hidden (no tenant = no tenant rows); a row of another tenant cannot be saved; unique indexes ignore deleted rows and null key parts; concurrency token (SQL Server `rowversion`, PostgreSQL `xmin`); all foreign keys are Restrict. Sign-in, token refresh and platform work read with `IgnoreQueryFilters()` and an explicit condition.

## 6. Checklist: add a feature (one module step)

1. Entity already exists? (all 236 do). Check its columns against the module's needs; change it only if needed, then migrate.
2. `Contracts`: DTOs and the service interface (add a method, or a new `I...Service`).
3. `Application/Features/<Area>`: request, handler, validator; permission attribute; audit call.
4. `Application/Services`: Local service method; register in `AddLocalClientServices`.
5. `Web/Endpoints/Modules`: thin endpoint; map it in `ApiEndpoints`.
6. `Shared.UI/Services/Remote`: Remote service method; register in `AddRemoteClientServices`.
7. `Shared.UI/Pages`: the screen (`[Authorize(Policy = ...)]`, catch `ServiceException`, show field errors); add a `NavMenu` item with its permission.
8. New permission: add it to `Permissions.cs` (catalog) and to `SystemRoles` if a system role gets it. The Owner role gets every new permission automatically at start-up.
9. Schema change: migration for **both** databases. Update the Database Schema document.
10. Update the FRS statuses, the Module Status Report and the README.

## 7. UI rules

Bootstrap 5.3 and Bootstrap Icons only (no CDN at run time). Light and dark theme through CSS variables. Screens work on tablets (touch size) and on desktop. Every list: search, sort, `Pager`. Every action button shows a busy state. Never store tokens in `localStorage` (use `ISecureStore`). After sign-in always go through `ReturnUrlHelper.Resolve`. No raw HTML from users.

## 8. Security rules

Passwords and PINs only as PBKDF2 hashes (`IPasswordHasher`). Every sign-in failure gives the same message. 5 wrong attempts lock for 15 minutes. Never log secrets, tokens, passwords, PINs, license keys or card data. Secrets (`Jwt:SigningKey`, `License:KeyPepper`, `License:SigningPrivateKeyPem`, passwords) come from environment variables in production, never from the repository. The server checks every permission itself; the UI only hides things.

## 9. Environment gotchas already met

- The **standalone desktop** must register what the web registers itself: `ITokenService` (`OpaqueTokenService`), `ICurrentUser` and `ITenantProvider` (`AccessorRequestContext`), `IDeploymentInfo`. A missing service shows as "Unable to resolve service ...".
- A navigation property must not have the same name as a column (for example `TaxRate` and `TaxRateId`).
- `LocalExecutor` resolves `ISessionAccessor` late, to avoid a circular dependency with `AuthSession`.
- The web renders with `prerender: false`, so JS interop works when the first screen starts.
- `@attribute [Authorize]` is in `Shared.UI/_Imports.razor`: every page needs a signed-in user unless it has `[AllowAnonymous]`.
- `dotnet ef` builds the host but does not run it; database start-up is a hosted service for that reason.
- The desktop app does not remember the sign-in (`remember_signin` preference is false by default).
- `HttpClient.PostAsJsonAsync` has no overload that takes a `Type`; use `JsonContent.Create(body, body.GetType())` with `PostAsync`.
- A `.csproj` must have only XML tags inside `<PropertyGroup>`; a stray text line gives MSB4 "`<#text>` is unrecognized".
- Licensing services (`LicenseBehavior`) resolve `ILicenseGate` lazily, so tests and cloud requests without the attribute never need the license services.

## 10. Documents (read before a module)

| Document | Use it for |
|---|---|
| Development Flow and Module Build Sequence (Word) | The order of modules, their steps and "done when" checks |
| Functional Requirements Specification (FRS) | Every function of every module (FR-Mxx-nn) |
| Module Status and Progress Report | What is done and what is next |
| SRS | Business rules and numbers |
| Database Schema Design | All 236 tables |
| Technical Architecture | Decisions (ADR), flows |
| `docs/M04-Licensing.md` | How licensing works, settings, and manual checks |
| `docs/M05-Business-Settings.md` | How business settings work, where data is stored, assumptions, and manual checks |
| `docs/M08-Customers.md` | How customers, addresses and groups work, assumptions, and manual checks |
| `docs/M09-Order-Taking.md` | How orders work, rules, assumptions, and manual checks |
| `docs/M10-Printing.md` | How printing works, slips, printers, manual checks |
| `docs/M11-Billing.md` | How billing and payments work, split rules, assumptions, and manual checks |
| `docs/M12-Reports.md` | How reports and the dashboard work, what counts as a sale, assumptions, and manual checks |
| `docs/M13-Live-Notifications.md` | Live alerts, who receives them, the kitchen list, manual checks |
| `docs/License-Testing.md` | How to test and reset license states in development |
| UI/UX Specification, Test Plan, Deployment Guide, Project Plan | As named |

Links are in `docs/DOCUMENTS.md`. Where a later section of a document says it replaces an earlier one, the later section wins.

## 11. Licensing (M04) in short

Read `docs/M04-Licensing.md` before touching anything license related.

- **Keys:** `XXXXX-XXXXX-XXXXX-XXXXX` (16 random + 4 checksum). Only an HMAC hash (with `License:KeyPepper`) is stored. The plain key is shown once.
- **License file:** `license.lic` (signed JSON, ECDSA P-256) in `%LocalAppData%\RestoPOS`. The License Server holds the private key; every app trusts only public keys (`License:TrustedKeys`).
- **Desktop and on-premise:** activation screen (`/activate`) first, then first-run setup. A 14-day trial needs name and phone (one trial per PC, phone, email). Start-up check: signature, PC fingerprint (3 of 4 parts), sequence against the last `LicenseRecord`, record hash chain, clock mark.
- **Cloud:** no file. A key creates a `Subscription`; the 14-day sign-up trial runs until then.
- **States:** NotActivated, Trial, Active, Expiring (14 days), Grace (7 days, paid only), Expired, Tampered, ClockError, Mismatch, Revoked, NotRequired.
- **Lock:** a desktop or on-premise PC that is NotActivated (never activated, or deactivated) refuses every request that is not anonymous (`LicenseBehavior`), and the screens go to `/activate` (`LicenseLock`).
- **Deactivate:** permission `License.Deactivate` (Owner by default). Frees the activation on the License Server and removes the file. The same key can be used again; a removed trial cannot be restarted. Changing a paid key frees the old one automatically. SuperAdmin can free all PCs of a key ("Free PCs").
- **Permissions:** `License.View`, `License.Activate`, `License.Deactivate`, `License.Generate` (platform only).
- **Not yet done (by plan):** offline activation, transfer, revoke screen, reminders, OS-protected secret, repair after restore (M17, M37); plans and feature switches (M34); SuperAdmin portal (M35).

## 12. Business Settings (M05) in short

Read `docs/M05-Business-Settings.md` before touching settings, tax, numbering or module switches. **No schema change was needed for M05; there is no M05 migration.**

- **Screens** (`Shared.UI/Pages/Settings`): business profile and logo, branches, tax and billing (with a test bill), payment methods, receipt design, document numbers, modules. Menu entries are under Administration.
- **Service:** one `ISettingsService` (Contracts), `LocalSettingsService` (Application/Services), `RemoteSettingsService` (Shared.UI), endpoints in `SettingsEndpoints` (`/api/v1/settings/...`). Use cases are in `Application/Features/Settings`.
- **Storage:** profile fields in `Tenant`; address, tax number, logo, branch opening hours, service charge and rounding in the `Setting` table (`SettingStore`, keys in `SettingKeys`); currencies are a fixed list in code (`CurrencyCatalog`); module catalog and business-type templates are in `ModuleCatalog` and are written to `Feature`, `BusinessTypeTemplate`, `TemplateFeature` at start-up by `ModuleCatalogSeeder`.
- **Reuse, do not rebuild:**
  - `BillCalculator` (service charge, tax, rounding): M11 Billing must use it.
  - `NumberSequenceService.NextAsync(branchId, DocumentKinds.X)`: M09, M11, M15 get document numbers here. It changes the row but does not save; save it with the new document. A concurrency error means retry.
  - `ModuleCatalog` and `ModuleState` (UI): a new optional module gets a key `module.xxx` and its menu item gets `Feature: "module.xxx"` in `NavMenu.razor`.
  - `OnboardingTick`: ticks an automatic onboarding step from inside a handler. The steps `business-info` and `branch` are automatic.
- **Assumptions to confirm against the SRS:** service charge is a percent of the items total and is not taxed; tax is on the items total and only taxes marked "Add to every new bill" are used (`TaxRate.AppliesTo` is stored but first used in M06); a fixed tax is a flat amount per bill; rounding is last; module defaults per business type are in `ModuleCatalog`.
- **Audit:** `business.profile.updated`, `branch.created/updated`, `tax.*`, `billing.settings.updated`, `payment_method.*`, `receipt_template.*`, `number_sequences.updated`, `modules.updated` and `template.applied` (the last two keep the old values).

## 12a. Menu Management (M06) in short

Read `docs/M06-Menu-Management.md` before touching the menu. **M06 needs one migration per database:** `MenuItem.ImageUrl` has no length limit now (picture stored as a data URI, 100 KB at most).

- **Screens** (`Shared.UI/Pages/Menu`): items (list and editor), categories, modifier groups, kitchen stations, POS view. `MenuTabs` is the small tab bar.
- **Service:** `IMenuService` (Contracts), `LocalMenuService`, `RemoteMenuService`, `MenuEndpoints` (`/api/v1/menu/...`). Use cases are in `Application/Features/Menu`.
- **Reuse, do not rebuild:** M09 POS reads the menu only through `GetPosMenuQuery`. `ItemCodes` makes `ITM-000001` codes. `MenuUi.SafeColor` must be used for any colour put in a style attribute.
- **Rules:** items are switched off, never deleted. A price change writes `MenuItemPriceHistory`. `IsAvailable` belongs to the kitchen (M14). The `menu` onboarding step is automatic.
- **Open point:** `Station` is a branch table but `MenuItem.StationId` is business-wide (see the M06 doc).

## 12b. Tables (M07) in short

Read `docs/M07-Tables.md` before touching tables. **No schema change, so no migration.**

- **Screens** (`Shared.UI/Pages/Tables`): floor map (`/tables`, Table.View) and floors and tables (`/tables/manage`, Table.Manage). `TableTabs` is the small tab bar.
- **Service:** `ITableService` (Contracts), `LocalTableService`, `RemoteTableService`, `TableEndpoints` (`/api/v1/tables/...`). Use cases are in `Application/Features/Tables`.
- **Reuse, do not rebuild:** M09 and M11 change a table's status only through `TableStatusService` (`OccupyAsync`, `BillingAsync`, `ReleaseAsync`). It changes the row but does not save; save it together with the order.
- **Rules:** Free and Reserved are set by hand; Occupied and Billing come from orders. A table with an open order (`CurrentOrderId`) cannot be changed by hand. A table is deleted (soft) only when Free with no open order. The `tables` onboarding step is automatic.

## 12c. Customers (M08) in short

Read `docs/M08-Customers.md` before touching customers. **No schema change, so no migration.**

- **Screens** (`Shared.UI/Pages/Customers`): list (`/customers`), editor (`/customers/new`, `/customers/{id}`), groups (`/customers/groups`). `CustomerTabs` is the small tab bar.
- **Service:** `ICustomerService` (Contracts), `LocalCustomerService`, `RemoteCustomerService`, `CustomerEndpoints` (`/api/v1/customers/...`). Use cases are in `Application/Features/Customers`.
- **Reuse, do not rebuild:** M09 finds a customer with `LookupAsync` (phone or name; returns group discount and default address). Phones are saved in the `+92...` form by `PhoneNumber.TryNormalize`; search with `CustomerRules.ApplySearch`.
- **Rules:** phone required and unique; code `CUS-000001` is automatic; groups store a discount that the order module applies later; a customer with orders or a balance is blocked, not deleted. Permissions: `Customer.View`, `Customer.Manage`.

## 12d. Order Taking (M09) in short

Read `docs/M09-Order-Taking.md` before touching orders. **No schema change, so no migration.**

- **Screens** (`Shared.UI/Pages/Orders`): open orders (`/orders`), order-taking screen (`/orders/new`, `/orders/{id}`). The cart lives on the screen; `SaveOrderCommand` sends all unsent lines at once.
- **Service:** `IOrderService` (Contracts), `LocalOrderService`, `RemoteOrderService`, `OrderEndpoints` (`/api/v1/orders/...`). Use cases are in `Application/Features/Orders`.
- **Reuse, do not rebuild:** totals only through `OrderTotalsService` (uses `BillCalculator`); numbers through `NumberSequenceService`; tables through `TableStatusService`; manager approval through `IApprovalService` on the screen and `OrderApprovalChecker` on the server. M11 must reuse these.
- **Rules:** prices are read from the menu on the server; sent lines are changed only by Void; Hold only before the first send; the kitchen gets one `KitchenTicket` per send (M10 prints it, M14 shows it). A customer is always optional on an order (walk-in name and phone are plain text; a saved customer is only suggested from the phone). A blocked customer is refused. Selling requests carry `[RequireActiveLicense]`; how to test license states is in `docs/License-Testing.md`.

## 12e. Printing (M10) in short

Read `docs/M10-Printing.md` before touching printing. **No schema change, so no migration.** Service `IPrintService` (content and log), `IPrinterTransport` (registered by the host), `SlipPrinter` (Shared.UI), use cases in `Application/Features/Printing`. M11 must print the invoice with the same `SlipBuilder` and `SlipPrinter`.

## 12f. Billing and Payments (M11) in short

Read `docs/M11-Billing.md` before touching billing. **No schema change, so no migration.** Service `IBillingService` (bill, split into invoices, pay, invoice list), use cases in `Application/Features/Billing`, screens `Shared.UI/Pages/Billing` (`/orders/{id}/pay`, `/billing/invoices`). The receipt is `GetInvoiceSlipQuery` in `Features/Printing/InvoiceSlip.cs` (same `SlipBuilder`, `SlipPrinter`).

- **Reuse, do not rebuild:** totals of a split come from `InvoiceMath` (uses `BillCalculator`); the invoice that takes the last lines gets the remainder, so invoices always add up to the order. Numbers through `NumberSequenceService`; tables through `TableStatusService`.
- **Rules:** cash may exceed the due amount (change), non-cash may not; part payment keeps the order open; credit is refused until M21; no tips until Phase 2; once an invoice exists the order cannot be changed (`order_billed`); a paid invoice is never cancelled (that is a return, M20). Permissions: `Payment.Take`, `Invoice.View`.

## 12g. Basic Reports and Dashboard (M12) in short

Read `docs/M12-Reports.md` before touching reports or the dashboard. **No schema change, so no migration; no new package.** Service `IReportService` (`GetReportAsync(kind, branchId?, from, to)`), use cases in `Application/Features/Reports` (`GetReportQuery`) and `Features/Dashboard`, endpoint `GET /api/v1/reports/{kind}`, screens `Shared.UI/Pages/Reports/ReportCenter.razor` (`/reports`) and `Pages/Dashboard.razor` (`/`).

- **Reuse, do not rebuild:** `ReportScope.SoldInvoices` is the one definition of a sale (sale invoice, Paid or Part paid, by `BusinessDate`); every report and the dashboard start from it. A report is one small table (`ReportDto`: columns, rows, totals, check, notes), so screen, print and Excel share it. New reports (M33) should return the same shape and a check against the invoices.
- **Rules:** full invoice total counts, even if part paid; equal-split invoices have no item lines (shown as one row); waiter-wise uses `Order.WaiterId`; every report carries a check (report total against the invoices). Sales figures on the dashboard need `Report.View` (server side). Pending deliveries, cash in drawer and low stock show N/A until M18, M15, M26.
- **Excel:** `ReportWorkbook` writes the `.xlsx` itself (no package; text is never a formula). Print uses `rsReport.print` (print dialog, "Save as PDF"). Saving the file in the MAUI desktop app is not checked yet.

## 12h. Live Notifications (M13) in short

Read `docs/M13-Live-Notifications.md`. No migration. To alert someone, use `NotificationPublisher` before the save and call `Flush()` after it; do not call the hub from a handler. Screens listen with `ILiveConnection` and also poll every 5 seconds, because two standalone desktops can share one database. Permission `Kitchen.Update`; screen `/kitchen` (M14 grows it into the kitchen display).

**Auto sign-out on idle is off** (owner, Dec 2026; `AuthSessionOptions.IdleTimeoutMinutes = 0`). This differs from the "auto logout on idle" part of SRS AUT-03. Do not turn it on again without asking.

**Licensing changes (Dec 2026, manual checks not confirmed):** several PCs share one database (records are per PC, deactivate touches only this PC), a trial cannot be deactivated, an upgrade retires the old key, and making or freeing keys asks for the SuperAdmin’s own password again. Details at the end of `docs/M04-Licensing.md`. Planned next: a signed offline activation file (each file usable once, repairs the local records).

## Release 1.0 in one month (owner, 26 Dec 2026)

Read `Release_1.0_One_Month_Plan.docx` before picking work; it overrides phase and week numbers elsewhere. 28 Dec to 24 Jan 2027: build and test M13 and licensing; then M15, part of M16 (table transfer and merge, cash drawer), late highlight on `/kitchen`, offline activation file, backup and restore, connection settings, installer, online License Server, pilot. Feature freeze 17 Jan. Everything else waits. Tests are required only for bill totals, the Z-report and license checks.

**2-month key type** (`LicenseType.Months2 = 4`, no migration). An app built before this change treats such a key as a trial, so update the client first.

## 13. Where we are

Modules M00 to M13 are written (M13 and the December licensing changes build on the owner’s PC; their manual checks are not confirmed). The owner builds in Visual Studio and sends build errors; fix them in small steps. Unit tests are not written yet (by the owner's choice, for now).

- **M04 Licensing:** the license-key feature is complete (confirmed by the owner).
- **M05 Business Settings:** all seven requirements (FR-M05-01 to FR-M05-07) are written and the patches were applied by the owner. The Modules screen was seen running. The other manual checks in `docs/M05-Business-Settings.md` are still to be confirmed by the owner.
- **Word documents are older than the code:** `FRS.docx` and `Module_Status.docx` (v1.0) still show M04 and M05 as not done. This file is the newer truth until they are rebuilt.
- **M06 Menu Management:** written (categories, items, sizes, modifier groups, stations, price history, on/off, POS view, sample menu of 60 items). The owner built it and the migration is done. Manual checks are in `docs/M06-Menu-Management.md`.
- **M07 Tables:** written (floors, tables, bulk add, floor map with colours and auto-refresh, manual Free/Reserved, test statuses, `TableStatusService` for M09/M11). The build succeeded (owner, M08 session); not yet run. Manual checks are in `docs/M07-Tables.md`.
- **M08 Customers:** written (customer list with search while typing, editor with addresses, groups with discount, lookup by phone for M09, `Customer.View` and `Customer.Manage`). **Built by the owner (18 Dec 2026), used while testing M10.** Existing businesses must give the two new permissions to Manager, Cashier and Waiter in Roles. Manual checks are in `docs/M08-Customers.md`.
- **M09 Order Taking:** written (open orders list, order-taking screen with item sheet for sizes and add-ons, customer attach, takeaway token, hold and resume, send to kitchen creating a `KitchenTicket`, discount with role limits and manager PIN, void of sent lines, cancel, group discount). **Built by the owner (18 Dec 2026), used while testing M10.** No migration. Manual checks and assumptions are in `docs/M09-Order-Taking.md`.
- **M10 KOT and Invoice Printing:** written, built and run by the owner. The bill opened in the print dialog / preview and looked fine (owner, 21 Dec 2026; see `docs/M10-Printing.md`). **Not yet tried on a real 58 mm or 80 mm thermal printer**, so the "done when" of M10 is only partly confirmed. No migration.
- **License fix (18 Dec 2026):** after restart the app showed "The license was changed". Cause: dates read back from the database have `Kind = Unspecified`, so `ToString("O")` lost the "Z" and the record hash did not match. `LicenseChecker` now accepts both kinds and stores dates as UTC to whole microseconds (`Stable`). The clock mark accepts any known fingerprint. Deactivate now also soft-deletes `LicenseRecords` and `LicenseClockMarks`. **Rule: never hash or sign a `DateTime` read from the database without fixing its Kind and precision first.**
- **Rule (owner, 18 Dec 2026): the database keeps only what the business needs.** `LicenseCheckLog` is no longer written (nobody read it); a bad license check goes to the application log (`ILogger`). The table and the entity still exist and stay empty; remove them with the next migration clean-up. Do not add a log table that no screen or report reads.
- **M11 Billing and Payments:** written on 19 Dec 2026 (bill screen, split by items or equal parts, multi-method payment with change, part payment, receipt with invoice number and payments, invoice list with reprint, new permissions `Payment.Take` and `Invoice.View`). **Built, manual checks done and pushed by the owner (21 Dec 2026); no migration.** Existing businesses must give the two new permissions to Manager and Cashier in Roles. Assumptions and manual checks are in `docs/M11-Billing.md`.
- **M12 Basic Reports and Dashboard:** written on 21 Dec 2026 (reports: daily, monthly, items, categories, payment methods, waiters, tax; date and branch filter; print/PDF and Excel; a check line on every report against the invoices; dashboard with real numbers, N/A for deliveries, cash in drawer and low stock). **Built, manual checks done and pushed by the owner (Dec 2026); the numbering migration is done for both databases.** No new package. The done-when (report totals equal the sum of invoices) is only confirmed after the manual checks in `docs/M12-Reports.md`. Excel saving in the desktop app is not checked.
- **Bug fixed (21-22 Dec 2026): duplicate order number, and the Numbering screen is removed.** Orders, invoices, payments and tickets have a unique index on (BranchId, Number) for all time, but the default reset rule was Daily (orders, tickets) or Yearly (invoices, payments), so the first order of a new day got ORD-00001 again and the save failed with `IX_Orders_BranchId_OrderNumber`. Owner decision (22 Dec 2026): no reset rule and no Numbering screen at all. The format is fixed in code (`DocumentKinds`), the counter never resets, and `NumberSequenceService.NextAsync` skips any number that already exists (deleted rows included). **Schema change:** `NumberSequence` keeps only `DocumentType` and `CurrentValue` (columns `Prefix`, `Suffix`, `Padding`, `ResetPolicy`, `LastResetOn` are gone) and the enum `NumberSequenceResetPolicy` is gone. It needs a migration for both databases (or recreate `Initial` while no client is live). FR-M05-05 is withdrawn: update the FRS and the Database Schema document.
- **M13 Live Notifications:** written on 23 Dec 2026. **Manual checks not confirmed; no migration; new package `Microsoft.AspNetCore.SignalR.Client`.** Manual checks are in `docs/M13-Live-Notifications.md`.
- **Still open from Phase 1:** M10 on a real thermal printer; no Urdu resource files in the repository.
- **Next:** week 1 of the one-month plan (build and test), then M15 Shifts, Cash and Day Closing. Full M14, M18 and M21 are after Release 1.0.

**M15 Shifts, cash and day close (29 Dec 2026, written, not compiled or run):** see `docs/M15-Shifts.md`. No migration. New permissions `Shift.Manage`, `Day.Close`, `Day.Reopen`. Setting "Use shifts" (default on): the first payment opens a shift with 0 cash if none is open; off means no shift at all. A closed day takes no new orders. The business day follows the cut-off hour (`OrderRules.BusinessDateAsync`).
