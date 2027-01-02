# FleetSync API — guide for Claude Code

FleetSync is a fleet management system (team devSync, IN2901 Software Development Project).
This folder is the **backend**: one ASP.NET Core API, built as a modular monolith, serving the web app
(`apps/web`: Customer, Operational Coordinator, Fleet Administrator, Fleet Owner) and the mobile app
(`apps/mobile`: Driver, Mechanic).

Before you change anything, look at the current code: the notes below describe the repo as of late October 2026,
and teammates may have added modules since. Follow what already exists over what this file guesses.

## Design sources — read these before building a feature

| File | What it gives you |
|---|---|
| `docs/design/use-cases.md` | Who does what. Every endpoint should serve a use case listed there. |
| `docs/design/data-model.md` | The EER: entities, attributes, relationships with cardinalities, status values, proposed table mapping. |
| `docs/design/class-diagram.md` | The UML class diagram: domain behaviour, and how it maps to the layers here. |
| `docs/design/design-issues.md` | **Known conflicts** between the diagrams, the requirements, the auth contract, the UI and the code (`DI-xx`). |
| `docs/design/figma-screens.md` | Every screen, with a Figma link. Use it to see which fields a screen sends and shows. |
| `docs/adr/` | Decisions already made. These win over everything else. |

Two more documents are kept outside the repo: the **Requirements Analysis & Refinement Document** (IDs such as
`FR-TRIP-004`, `BR-18`, `OI-24`) and the **Authentication API Contract** (endpoints, JWT, roles, error codes; IDs such as `OD-02`).
If the developer gives you either one, use it. Both are drafts: only items marked *Confirmed* are agreed.

### Which source wins

1. An ADR in `docs/adr/`, or a row marked **Decided** in `design-issues.md`.
2. The code that is already merged, when it is deliberate.
3. Items marked *Confirmed* in the Authentication API Contract (for identity and auth) or the requirements document.
4. The diagrams in `docs/design/`.
5. Items marked *Proposed*, *Pending Validation* or *Open* — use them as defaults only, behind a setting or in one place that is easy to change.

### When sources disagree — the rule

Never resolve a conflict quietly in code. When the task touches something the sources disagree on:

1. Check `design-issues.md`. If the conflict is listed and still **Open**, follow its *proposed default*, tell the developer
   you did, and name the issue ID (for example "follows DI-08 default") in your summary.
2. If it is not listed, **stop and tell the developer**: what disagrees, where, and the fix you suggest. Add a new
   `DI-xx` row once they agree.
3. When code ends up differing from a diagram, update the matching text file in `docs/design/` in the same change:
   the entity or relationship in `data-model.md`, the class in `class-diagram.md`, the status of the issue in
   `design-issues.md`. Then tell the developer which drawings (draw.io / FigJam) need the same edit, because you cannot edit them.
4. A decision that affects more than one module (key types, naming, endpoint style, status values) needs an ADR in
   `docs/adr/` (next number after the existing ones). Draft it and let the developer and team approve it.

## Stack (in this repo — do not change without an ADR)

- **ASP.NET Core 10** Web API on .NET 10, the current LTS release (`global.json`; team decision, DI-28), OpenAPI via `Microsoft.AspNetCore.OpenApi`
  (browsable with Scalar at `/scalar` in Development)
- Entity Framework Core 10 with Npgsql, **PostgreSQL 18** (ADR-0003: development on the team's shared **Supabase**
  database, see `docs/runbooks/supabase-database.md`; production on **Azure Database for PostgreSQL**; tests on the CI
  PostgreSQL service or an optional local `compose.yaml` / native install). Never apply migrations to Supabase from a
  feature branch (only Thamod, Senuth or Prasad apply them, from `main`), and never point integration tests at it.
- Health checks: `/health`, `/health/live`, `/health/ready` (database)
- Tests: xUnit — unit tests per module plus `tests/FleetSync.UnitTests`; `tests/FleetSync.IntegrationTests` (real PostgreSQL)
- Auth (per the Authentication API Contract): ASP.NET Core Identity + JWT Bearer, HS256, access token 15 min,
  refresh token 7 days in an HttpOnly cookie, rotated on use

The requirements document and the auth contract still say ASP.NET Core 8. Ignore that: the team decided on ASP.NET Core 10 (DI-28).
Never downgrade a package to an 8.x version because a document mentions 8.

## Solution layout (modular monolith — ADR-0002)

> The first version of this guide described one shared Clean Architecture solution with a single `FleetSyncDbContext`.
> **ADR-0002 (Accepted) replaced that**: each business module is its own project. Follow ADR-0002.

```
apps/api/
├── FleetSync.slnx
├── src/
│   ├── FleetSync.Api/                 host: composes modules; ProblemDetails, CORS, JSON, health checks,
│   │                                  deny-by-default authorization, OpenAPI, middleware order
│   ├── FleetSync.Domain/              shared kernel (currently empty)
│   ├── FleetSync.Application/         shared kernel (currently empty)
│   ├── FleetSync.Infrastructure/      FleetSyncDbContext for the shared baseline migration (schema public)
│   └── Modules/<Name>/FleetSync.Modules.<Name>/
│       ├── Domain/                    entities, enums, domain rules
│       ├── Application/               one folder per use case: contracts, validators, service
│       ├── Infrastructure/            <Name>DbContext (own schema + migrations), adapters (email, storage…)
│       ├── Endpoints/                 Minimal API routes
│       └── <Name>Module.cs            the only public entry points: Add<Name>Module() / Map<Name>Endpoints()
└── tests/
    ├── FleetSync.UnitTests/
    ├── FleetSync.Modules.<Name>.UnitTests/
    └── FleetSync.IntegrationTests/
```

Inside a module, dependencies still point inward: Domain knows nothing else; Application never uses HTTP or a
vendor SDK directly. Everything except `<Name>Module` is `internal`.

### Modules (modular monolith)

| Module folder | Covers | Requirements module | Owner |
|---|---|---|---|
| `Identity` | Registration, login, tokens, accounts, roles, applications, profile change requests | M01 | Prasad |
| `Audit` | Audit log | M01 | Prasad |
| `Fleet` | Vehicles, driver profiles, odometer readings, service types | M02 | not assigned (OI-27) |
| `Customers` | Customer companies | M03 | Dissanayake |
| `Orders` | Transport orders, fare quotations | M04 | Dissanayake, Prasad |
| `Trips` | Trips, assignment, driver trip execution, trip notes, proof of delivery | M05, M06 | Idusara, Welihena |
| `Availability` | Vehicle and driver availability | M07 | Idusara |
| `Maintenance` | Maintenance logs, schedules, vehicle issues | M08 | Arawindi |
| `Notifications` | In-app and push notifications (email goes through `Email`) | M09 | Welihena, Arawindi |
| `Email` | Transactional email to external addresses: delivery log, retries, attachments | M09 | Arawindi |
| `Chat` | Conversations and messages | team extension | Welihena |
| `Mail` | Internal mail | team extension | — |
| `Documents` | File upload, storage, verification | M10 | Arawindi |
| `Payments` | PayHere payments, refunds, invoices | team extension | Dissanayake |
| `Dashboards` | Role dashboards | M11 | Prasad and role owners |
| `Reports` | Reports and exports | M12 | Idusara |

**Current state:** `Identity` and `Audit` are implemented together as the `Auth` module
(`Modules/Auth/FleetSync.Modules.Auth`, schema `identity`, routes under `/api/auth`). It also holds
`CustomerCompanies`, which the table assigns to `Customers`. Whether to rename or split it is an open decision.

Other modules read staff accounts through `FleetSync.Modules.Auth.Contracts` (`IStaffDirectory`: active drivers with
licence class and expiry, active mechanics, names and roles by id). It is read-only; a missing licence expiry counts as
not valid. Customers are read
through `ICustomerDirectory` (the account with its company, active or not); the Orders customer endpoints
(`/api/customer/orders`) use it to scope every query to the caller's company. The customer Dashboard
(`GET /api/customer/dashboard`, `CustomerDashboardService`, customer slice 3) is in the Orders module too: read-only
counts and lists for the caller's company, with recent payments taken from the orders' `PaymentReceived` history and
their invoice numbers from the Payments module (`IInvoiceLookup`).

`Orders` (`Modules/Orders/FleetSync.Modules.Orders`, schema `orders`, routes under `/api/orders`) is being built from
`docs/design/orders-module-plan.md` (agreed by the team): coordinator side by Thamod, customer side by Dissanayake.

`Fleet` (`Modules/Fleet/FleetSync.Modules.Fleet`, schema `fleet`) is a **minimal** version built by Thamod until a
Fleet owner is named (`docs/design/trips-availability-plan.md` §2.1): vehicles and odometer readings, a read-only
`GET /api/fleet/vehicles` for coordinators, and `FleetSync.Modules.Fleet.Contracts` (`IVehicleDirectory`,
`IOdometerRecorder`) for the Trips module. The Fleet Administrator's Manage Vehicles (KAN-233, `VehicleAdministration`)
lives under `/api/fleet/admin/vehicles` (`RequireFleetAdministrator`, its own route group because group policies stack):
list with status counts, get, add, edit (plate fixed; a higher odometer becomes a manual reading) and
`PUT …/{plate}/status` (`available`, `under-maintenance`, `out-of-service`, `retired`; retiring is final). Vehicles
gained `ModelYear` and `ChassisNumber` (unique when given). Trip-based states aren't shown there (DI-48).

`Trips` (`Modules/Trips/FleetSync.Modules.Trips`, schema `trips`, routes under `/api/trips`) is being built from
`docs/design/trips-availability-plan.md` (coordinator side and availability, Thamod) and
`docs/design/trips-driver-module-plan.md` (driver endpoints, Welihena, inside the same module). It talks to Orders
through `FleetSync.Modules.Orders.Contracts` (`IOrdersForTrips`) and to Fleet through `Fleet.Contracts`. A trip change
and the matching order change (or odometer reading) run in **one database transaction**: use `TripTransactions` and
pass its `DbTransaction` to the contract method; never save them separately. `Trips.Contracts` holds the trip events
other modules handle (`ITripEventHandler<T>`). `VehicleType` is the Fleet contract's enum everywhere (Orders imports it
as a global alias). Coordinator endpoints so far (slices 2 and 3): `GET /api/trips/ready-orders`,
`GET /api/trips/candidates`, `POST /api/trips`, `GET /api/trips` (list, search, status counts),
`GET /api/trips/attention`, `GET /api/trips/{tripNumber}`, `GET /api/trips/{tripNumber}/candidates` (Change
assignment: who is free in the trip's window or new times, leaving the trip's own booking out),
`PUT /api/trips/{tripNumber}/assignment` (assign a draft,
reassign or reschedule; a reason is required once assigned) and `POST /api/trips/{tripNumber}/cancel` (DI-06: refused
once cargo is picked up), and `POST /api/trips/{tripNumber}/mark-completed` (KAN-294: the coordinator completes the
trip for the driver after the proof of delivery, with the ending odometer and a reason; plan §7.1). Availability page (slice 4, `RequireOperations`): `GET /api/availability/day?date=` — every
vehicle, active driver and active mechanic with their trips on one Sri Lankan day (UTC instants plus `HH:mm` clipped
to the day), the mechanic's peak overlapping trips, and an all-day `service` block for a vehicle under maintenance or
out of service from today on (`AvailabilityDayService`). Driver reads (KAN-309, `RequireDriver`):
`GET /api/trips/driver/{today,upcoming,history,stats/week,profile,{tripNumber}}`. Driver steps (KAN-310,
`RequireDriver`): `POST /api/trips/{tripNumber}/{start,pickup,complete}`, checked by the state machine
`Trip.Allows(DriverStep)`; a repeat of a finished step returns the trip unchanged. Pickup takes 0–3 loading photos
(`trips.TripPickupPhotos`, DI-43). Notes: `POST /api/trips/{tripNumber}/notes` while in progress (`trips.TripNotes`). Proof of delivery (KAN-315/317/318):
`POST /api/trips/{tripNumber}/proof-of-delivery` (driver, multipart) and `GET …/proof-of-delivery[/photos/{photoId}]`
(driver of the trip or coordinator); `complete` needs it. Photos go through `ITripEvidenceStore` (draft behind `Drafts:Enabled`, DI-44). Availability rules live in
`Application/Availability` (`AvailabilityRules` for the fixed checks, `TripBookings` for overlaps with the turnaround
buffer and the `pg_advisory_xact_lock` per vehicle, driver and mechanic, `AssignmentChecker` for the shared
assign/reassign checks); any new assign or reassign path must go through `AssignmentChecker.LockAndFindClashAsync`
inside `TripTransactions`. Trip notifications go through `TripNotifier`.

The customer's Order details read the order's trip (vehicle plate, driver name, planned window, step times) through
`ITripsForCustomers` (Trips.Contracts, read-only; the Orders module references `Trips.Contracts`, which references nothing).

Chat reads who is on an order through `IOrdersForChat` (Orders.Contracts) and `ITripsForChat` (Trips.Contracts), both
read-only (DI-45). Orders publishes `OrderStatusChanged` (`IOrderEventHandler<T>`) after commit for its own status
changes, from `OrderStatusInterceptor` on the DI-registered `OrdersDbContext`; changes saved in the Trips transaction are
announced by the trip events instead. A room's coordinator before a trip is the order's `ReviewedByUserId`, after it
`TripNotifier.CoordinatorOf` (the latest assignment's).

`Reports` (`Modules/Reports/FleetSync.Modules.Reports`, schema `reports`, routes under `/api/reports`,
`RequireOperations`) is built by Thamod from `docs/design/reports-plan.md` (KAN-370, Generate Operational Reports +
Export Report). It owns only `reports.ReportExports` (the stored PDF/Excel files); report figures are computed on
request from the other modules through `IOrdersForReports` (Orders.Contracts), `ITripsForReports` (Trips.Contracts),
`IVehicleDirectory` and `IStaffDirectory`. Endpoints: `GET /api/reports/options` (bases and customers for the filters),
`GET /api/reports/{trip-summary|vehicle-utilisation|driver-activity|orders-payments}?from=&to=&base=&customerId=`,
`POST /api/reports/exports` (`format` `pdf`|`excel`, 201), `GET /api/reports/exports?limit=` and
`GET /api/reports/exports/{id}/file`. PDFs use QuestPDF (Community licence), Excel files ClosedXML.

`Payments` (`Modules/Payments/FleetSync.Modules.Payments`, schema `payments`) is built by Dissanayake from
`docs/design/payments-module-plan.md` (KAN-266/267/269/270/393; see its "As built (slice 1)"). Customer endpoints
(`RequireCustomer`, company from the token): `POST /api/customer/orders/{orderNumber}/payments` (start a PayHere
checkout: 201 with the signed payload for the JS SDK, 200 when an open attempt is reused), `GET /api/customer/payments`
(history with KPIs) and `GET /api/customer/payments/{paymentNumber}` (result page). PayHere posts results to
`POST /api/payments/payhere/notify` (`AllowAnonymous`, form-encoded, checked by `md5sig` and the amount; rate limit
`payments-notify`): 400 only for an unreadable form or a missing signed field, 200 for everything else, rejected calls
recorded in `payments.PaymentNotifications` and logged. The order is updated through `IOrdersForPayments`
(Orders.Contracts) inside `PaymentTransactions` (same pattern as `TripTransactions`); after commit Payments publishes
`PaymentSucceeded` / `PaymentFailed` (`IPaymentEventHandler<T>`, Payments.Contracts). A success that can't be recorded on
the order keeps `OrderRecorded = false` and logs a warning for a manual refund. Invoices (see the plan's "As built
(invoices)"): one per paid order in `payments.Invoices` / `InvoiceLines`, numbered `INV-{year}-{000001}` from
`payments.invoice_number_seq` and dated at the payment, issued by `InvoiceIssuer` from the `PaymentSucceeded` handler
and backfilled at startup (`InvoiceBackfill`, repeatable); idempotent through unique indexes on `PaymentId` and
`OrderId`. The order's details are copied on issue via `IOrdersForPayments.GetInvoiceDetailsAsync`.
`GET /api/customer/invoices/{invoiceNumber}/pdf` returns the PDF (QuestPDF, logo embedded from the web's
`logo-icon.svg`, company details from `Payments:Invoice:*`); other modules read invoice numbers through `IInvoiceLookup`
(Payments.Contracts; Orders uses it for the dashboard's recent payments). Refunds are not built yet.
The merchant secret lives only in user secrets / the VM `.env` (`Payments__PayHere__*`), never in git, the web app or
logs. Without the merchant id and secret the API still starts (Production too) with Payments disabled: checkout
answers 503 `payments.gateway_unavailable` and one warning is logged at startup. Settings that are given are validated
strictly (both or neither, digits-only id, an https `NotifyUrl` in Production) and a mistake stops the API.

`Email` (`Modules/Email/FleetSync.Modules.Email`, schema `email`, routes under `/api/emails`,
`RequireFleetAdministrator`) is built by Arawindi from `docs/design/email-module-plan.md` (KAN-354/355/357). It is
**transactional email to outside addresses**, not the internal staff Mail module (DI-25). Other modules will call
`IEmailService` (`FleetSync.Modules.Email.Contracts`); none does yet (Auth and Orders still use their own pickup
senders). Sends are queued as `email."EmailLogs"` rows and delivered by `EmailDispatchWorker` (retries with backoff,
`IdempotencyKey` dedupe, attachments spooled to disk, bodies of token emails redacted with `RedactBodyInLog`).
Admin endpoints: list/get the log, send (JSON or multipart), retry, cancel, and `POST /api/emails/test`.
`Email:Transport` is `Pickup` in every environment (`.eml` files in `Email:PickupDirectory`) until a server sets
`Email__Transport=smtp` with `Email__Smtp__*`; SMTP without a host stops the API at startup. The integration tests turn
the worker off (`Email:WorkerEnabled=false`) and run it themselves.

Fleet Administrator account tools (KAN-233, Auth module, DI-49): `POST /api/auth/users` creates a staff account as an
application already approved by the admin (the usual activation link; `StaffAccountService`), `PUT /api/auth/users/{id}/role`
swaps between driver, mechanic, coordinator and owner (subtype row follows, sessions end, `ROLE_CHANGED` audited),
`POST /api/auth/users/{id}/password-reset`, `GET /api/auth/drivers` (licence status), `GET /api/auth/customer-companies`
with `PUT …/{id}/status` for every contact, and `GET /api/auth/admin-dashboard` (`AdminDirectoryService`). Service types
(Reference data) wait for the Maintenance module (DI-15).

Shared policy and role **names** live in the shared kernel (`FleetSync.Application/Security`: `FleetSyncPolicies`,
`FleetSyncRoles`); the host registers their role lists once (`FleetSync.Api/Security/SharedPolicies.cs`). Add a policy
there only when the team has agreed its role list. Today: `RequireOperations` = `coordinator`, `RequireDriver` = `driver`, `RequireCustomer` = `customer`,
`RequireFleetAdministrator` = `fleet-administrator` (account management in Auth, DI-01/DI-02, and email delivery
management in Email). Modules use these names and never register a policy of the same name themselves.

Per ADR-0002, each module owns its own `DbContext`, PostgreSQL schema and migrations history table. Schema names must
not clash with the schemas Supabase reserves (`auth`, `storage`, `realtime`, `extensions`, `graphql`, `vault`, …).
Modules talk to each other through a published `FleetSync.Modules.<Name>.Contracts` project or domain events, never by
reading or editing another module's tables.

## Data and EF Core rules

- Every model change comes with a migration in the same change. CI fails on missing migrations
  (`dotnet ef migrations has-pending-model-changes`). Commands: `docs/runbooks/database-migrations.md`.
- Never edit a migration that is already on `main`; add a new one.
- Use the proposed defaults in `design-issues.md` until decided, in particular:
  GUID keys (DI-05), `decimal(18,2)` LKR for money (DI-27), enums stored as strings (DI-14),
  ASP.NET Core Identity for users (DI-03).
- All times in UTC (`DateTimeOffset` / `timestamptz`).
- No hard deletes of vehicles, users, trips or maintenance records: deactivate or retire them.
- If table and column naming is not settled yet, propose it in an ADR before the first module's tables are added.

## API rules

- REST, JSON in camelCase, ISO 8601 UTC dates, routes under `/api/<module>/...`.
- Errors as RFC 9457 Problem Details with `errorCode` and `traceId`; no stack traces outside Development.
- Lists are paginated: default 20, maximum 100.
- Deny by default: every endpoint requires an authenticated user unless marked anonymous, and declares its roles with the
  shared policies from the auth contract (`RequireFleetOwner`, `RequireFleetManagement`, `RequireOperations`, `RequireStaff`,
  `RequireDriver`, `RequireMechanic`, `RequireCustomer`). Do not define new role lists under those names.
  (The host sets the fallback policy; mark public endpoints with `AllowAnonymous()`.)
- **Account management is Fleet Administrator only** (DI-01, DI-02): creating accounts, reviewing applications, approving,
  rejecting, suspending and changing roles. This overrides the auth contract, which gives staff creation and approval to the
  Fleet Owner. Use a dedicated policy (e.g. `RequireFleetAdministrator`) for these endpoints. This covers **customer
  accounts too**: after email verification a customer stays PENDING (AWAITING_APPROVAL) until a Fleet Administrator approves.
- **The Fleet Owner is read-only everywhere.** Fleet Owner access is limited to GET endpoints (dashboards, analysis, reports,
  audit trail, exports). Never include FleetOwner in a policy that guards a create, update, delete or approval endpoint.
- Check ownership in the query, not only the role: a Driver sees only their own trips; a Customer sees only their own
  company's records, taking the company from the token, never from the request; another company's record returns 404.
- Business rules live in the backend (Domain or Application), never only in the UI. Examples: allowed status
  transitions, no double booking of a driver or vehicle, odometer readings never decrease.
- Every endpoint appears in OpenAPI with request and response types. The frontends generate or copy types from it.
- If an endpoint style (controllers or minimal APIs) already exists, follow it; if not, ask before choosing.
  (Minimal APIs are in use.)

## Scope rules

- The use cases are the scope. Do not add features that are not in `use-cases.md`; flag them instead.
- **No GPS, live map, ETA, telematics or IoT** anywhere.
- The coordinator assigns a vehicle, a driver and a mechanic per trip; a driver is never tied to one vehicle.
- Fleet Owner endpoints are read-only.
- In scope by team decision, even though the requirements draft lists them as "won't have": **chat, payments, the mobile app
  and the internal mail system** (DI-21, DI-22, DI-23, DI-25). Build them; do not flag them as out of scope.
- Trip cancellation (DI-06): allowed while the trip is Draft, Assigned or In Progress, **but only until the driver has picked
  up the cargo**. Once `cargo_picked_up_at` is set, refuse cancellation. Enforce this in the backend, not only in the UI.
- Payments: card only, through PayHere. Cancelling an Assigned or In Progress trip that has a successful payment starts an
  automatic full refund (DI-06, DI-22).
- Chat pairs allowed: Customer ↔ Coordinator, Coordinator ↔ Driver, Coordinator ↔ Mechanic, Driver ↔ Mechanic (DI-21).
- Never put passwords, NIC numbers or tokens in logs, JWTs or notifications.
  (Development emails are saved to `App_Data/dev-emails/`, not logged, for this reason.)

## Tests

- Unit tests for domain rules and Application services in `FleetSync.UnitTests` or the module's
  `FleetSync.Modules.<Name>.UnitTests` project.
- Integration tests for anything that depends on the database (constraints, concurrency, migrations) in
  `FleetSync.IntegrationTests`, against PostgreSQL (`docs/runbooks/database-testing.md`).
- Add tests with every rule you implement, including the failure cases (wrong role, wrong owner, invalid transition).
- Manual API test suites and their test-case document: `apps/api/tests/manual/`, `docs/testing/auth-api-testing.md`.

## Commands

```
docker compose up -d                                   # optional local PostgreSQL, only for local integration tests
dotnet build apps/api/FleetSync.slnx
dotnet test apps/api/tests/FleetSync.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Auth.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Orders.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Fleet.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Trips.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Payments.UnitTests
dotnet test apps/api/tests/FleetSync.Modules.Email.UnitTests
dotnet test apps/api/tests/FleetSync.IntegrationTests  # needs a local fleetsync_test database; otherwise runs in CI
dotnet run --project apps/api/src/FleetSync.Api
npm run dev:api                                        # same, from the repo root
npm run dev:api:lan                                    # also listens on the LAN (port 5215) for the mobile app on a phone
```

## Working with the developer

- Show a short plan before writing code for a new feature: entities touched, endpoints, migrations, and any `DI-xx` involved.
- Leave git to the developer: do not create branches, commit, push or open pull requests unless asked.
- When you finish, list what changed, which design files you updated, and any open issue the work depends on.
