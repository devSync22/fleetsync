# Reports & Data Export — plan (KAN-370)

Owner: Thamod. Use case (`use-cases.md`): Operational Coordinator → *Generate Operational Reports*, which includes
*Export Report*. Screen: **Coordinator — Operational reports** (Figma 142:5026, `apps/web/src/features/reports`).
The Fleet Owner's *Generate Report* (Owner — Reports, 102:2591) reuses this module when the owner area is built.

## 1. What a report is

The coordinator picks a **report type**, a **period** and, optionally, a **base** and a **customer**, then
generates the report. The page shows four headline numbers, a bar chart and a table. **Export PDF** and
**Export Excel** save a file of that report, which is listed under *Recent exports* and can be downloaded again.

| Report type | Headline numbers | Chart | Table rows |
|---|---|---|---|
| `trip-summary` | Trips completed, trips cancelled, distance driven, revenue | Trips completed per day | Per vehicle type: trips, distance, revenue, cancelled |
| `vehicle-utilisation` | Fleet utilisation %, days on trips, idle days, vehicles in maintenance now | Vehicles on trips per day | Per vehicle type: vehicles, days on trips, idle days, in maintenance now |
| `driver-activity` | Active drivers, trips per driver, distance per driver, on-time starts % | Trips per driver (top 10) | Per driver: trips, distance, late starts, cancelled |
| `orders-payments` | Orders received, quotations sent, accepted, paid (LKR) | Orders received per day | Per payment state: orders, value, share |

### Definitions

- **Days** are Sri Lankan calendar days (Asia/Colombo), like every other module. A period is `from`–`to`, both
  included, at most 366 days. Days after today are not counted.
- **Completed / cancelled in the period**: the trip's `CompletedAt` / `CancelledAt` falls in it.
- **Distance**: end odometer − start odometer of the completed trips (from the driver's readings).
- **Revenue**: the accepted quotation total of the orders behind those completed trips that are **paid**.
- **Days on trips** (a vehicle): days on which one of its trips ran: only trips the driver started count, from
  the start to completion (or cancellation), or to now while still running. A trip cancelled before it started
  doesn't count. **Idle days** = days in the period − days on
  trips, for vehicles that are available today.
- **In maintenance now**: the Fleet module keeps only the current status (no history yet), so the report shows how
  many vehicles are under maintenance or out of service **today**, not service days. Service days need the
  Maintenance module's bookings (Arawindi) and are added then.
- **Late start**: the driver started more than **15 minutes** after the planned start.
- **Orders received**: orders submitted in the period. "Quotations sent", "accepted" and "paid" are counted among
  those orders.
- **Base** = the vehicle's home base. It filters the trip-based reports (trips run by vehicles of that base). Orders
  have no base, so *Orders and payments* ignores it and says so.
- **Customer** filters trips and orders of that customer. *Vehicle utilisation* is about the fleet, so it ignores
  the customer and says so.
- **Charts**: one bar per day up to 31 days, otherwise one bar per week (labelled by its Monday).

## 2. Module

A new **Reports module** (`FleetSync.Modules.Reports`, schema `reports`). It reads the other modules only through
their contracts and owns one table:

| `report_exports` | |
|---|---|
| `Id`, `ReportType`, `Title` | "Trip summary · 1 – 17 Dec 2026" |
| `PeriodFrom`, `PeriodTo`, `Base?`, `CustomerUserId?` | the settings the report was made with |
| `Format` (`pdf`, `excel`), `FileName`, `ContentType`, `Content` (bytea) | the file as exported, so a download later gives the same numbers |
| `CreatedByUserId`, `CreatedByName`, `CreatedAt` | shown under *Recent exports* |

Files are small (tens of KB), so they stay in PostgreSQL; no file storage is needed.

New read contracts (each implemented by the owning module, read-only):

| Contract | Module | Returns |
|---|---|---|
| `ITripsForReports.ListTripsAsync(from, to)` | Trips | Trips that ran, completed or were cancelled in the window: status, times, odometer, vehicle, driver, order |
| `IOrdersForReports.ListOrdersAsync(from, to)` / `GetOrderAmountsAsync(orderIds)` / `ListCustomersAsync()` | Orders | Orders submitted in the window with quotation and payment facts; accepted totals and payment state; customers for the filter |
| `IVehicleDirectory` (exists) | Fleet | Vehicles, home bases, type, status |
| `IStaffDirectory` (exists) | Auth | Driver roster and names |

**Export files**: Excel with **ClosedXML** (MIT); PDF with **QuestPDF** (Community licence — free for
individuals, students and companies under USD 1M revenue; set in code).

## 3. Endpoints (`RequireOperations`)

| Method | Route | |
|---|---|---|
| GET | `/api/reports/options` | Bases and customers for the filters |
| GET | `/api/reports/{type}?from=&to=&base=&customerId=` | The report (stats, chart, table) |
| POST | `/api/reports/exports` | `{ type, from, to, base?, customerId?, format }` → 201 with the export; the file is stored |
| GET | `/api/reports/exports?limit=` | Recent exports, newest first (default 5, max 50) |
| GET | `/api/reports/exports/{id}/file` | The stored file (`Content-Disposition: attachment`) |

Errors: `reports.unknown_type` (404), `reports.export_not_found` (404), `validation_failed` (bad dates, period over
366 days, unknown format).

The report is returned ready to show: stats as text, table cells as text plus the number behind them (Excel keeps
numbers as numbers), chart bars as numbers. The page, the PDF and the Excel file therefore show the same values.

## 4. Web

`features/reports` switches from the mock to these endpoints: options load the Base and Customer lists, periods are
built on the page (this month to date, the two months before, this quarter to date, last quarter), Generate calls
`GET /api/reports/{type}`, Export creates the export and downloads it, and the download buttons under *Recent
exports* fetch the stored file.

## 5. Slices

One PR: module + contracts + migration + endpoints + exports + web + tests (unit tests for the report rules,
integration tests for the endpoints, access and files, vitest for the web mapping).
