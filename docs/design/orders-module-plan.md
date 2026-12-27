# Orders module — implementation plan

Status: **Draft for team review** · Author: Thamod (Operational Coordinator backend) · 2026-11-17

The first coordinator module. It serves the coordinator web pages that already run on mock data
(`apps/web/src/features/orders`): Submitted orders, Review order / Prepare quote, Order details, Quotation sent /
Quotation details. It follows ADR-0002 (Backend Modules) and the patterns of the Auth module.

**Ownership.** The Orders module is shared: Thamod builds the coordinator side, Dissanayake the customer side
(place an order, accept or decline a quotation, My orders, Order details). Both sides use the same tables, so the
entities and status values below must be agreed by both **before the first migration**.

## 1. Module layout

```
apps/api/src/Modules/Orders/FleetSync.Modules.Orders/
├── Domain/            TransportOrder, CargoDetails, FareQuotation, QuotationLine, OrderEvent, enums, rules
├── Application/       one folder per use case: contracts (records), FluentValidation validators, service
│   ├── Common/        OrderError + OrderErrors catalogue, Result<T> (same shape as the Auth module)
│   ├── Listing/       list + tab counts for Submitted orders
│   ├── Details/       order details with history
│   └── Quotations/    save draft, send, read quotation
├── Infrastructure/    OrdersDbContext (schema "orders"), configurations, migrations, dev seeder
├── Endpoints/         Minimal API routes under /api/orders
└── OrdersModule.cs    AddOrdersModule() / MapOrdersEndpoints() — the only public types
tests/FleetSync.Modules.Orders.UnitTests/   domain rules and services
tests/FleetSync.IntegrationTests/Orders/    endpoints, roles, ownership, migrations (real PostgreSQL)
```

- PostgreSQL schema **`orders`** with its own `__EFMigrationsHistory` (not a Supabase-reserved name).
- Tables in PascalCase, like the Auth module (`TransportOrders`, `FareQuotations`, …).
- Error codes follow the Auth style: `orders.not_found`, `orders.already_quoted`, `orders.quotation_invalid`.
- JSON enums are kebab-case (host convention), so they match the web types directly (`pending-review`).

## 2. Entities

GUID keys, `decimal(18,2)` LKR, `DateTimeOffset` UTC, enums stored as strings (DI-05, DI-14, DI-27 proposed defaults).

### TransportOrder (EER TRANSPORT_ORDER + DI-12)

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| OrderNumber | string, unique | `ORD-1049`; from a PostgreSQL sequence in schema `orders` |
| CustomerUserId | Guid | The customer who placed it (Auth user). No FK across schemas |
| CustomerCompanyId | Guid? | From the customer's token/profile at placement |
| CustomerSnapshot | owned | Company name, contact name, phone, email **as at placement** (see §6) |
| Pickup / Destination | owned `Location` | Address, City, ContactName, ContactPhone |
| PickupAt | DateTimeOffset | Requested pickup date-time |
| DeliverBy | DateTimeOffset? | "Same day, before 15:00" |
| DistanceKm | int? | Entered by the coordinator while quoting (no GPS/route API) |
| Cargo | owned `CargoDetails` | CargoType (Pallets / Bags / Cartons / LooseItems), Description, WeightKg, UnitsCount, UnitsDetail, Handling, Note |
| RequiredVehicleType | enum? | Light5t / Heavy9t / Heavy14t (DI-11, DI-12) |
| Status | `OrderStatus` | §3 |
| PaymentStatus | `OrderPaymentStatus` | §3 — a projection; the Payments module will own payments |
| ReviewedByUserId | Guid? | EER *Reviews order* (0..1) |
| TripId | Guid? | Set by the Trips module when a trip is created |
| CreatedAt, UpdatedAt | DateTimeOffset | |

### FareQuotation (EER FARE_QUOTATION + DI-13)

| Field | Type | Notes |
|---|---|---|
| Id, OrderId | Guid | One order has 0..N quotations; at most one is current |
| QuotationNumber | string, unique | `QT-2026-0001` |
| Status | `QuotationStatus` | Draft / Sent / Accepted / Declined / Expired / Superseded |
| VehicleType | enum | Vehicle class priced |
| Lines | `QuotationLine[]` | Child table: Kind (Distance / Load / Handling / Special / Tolls / Other), Label, Detail, Amount |
| Total | decimal(18,2) | Sum of lines, computed in the domain; stored for reporting |
| ValidUntil | DateTimeOffset | Must be in the future when sent |
| MessageToCustomer | string? | |
| PreparedByUserId | Guid | EER *Prepares* |
| SentAt, RespondedAt | DateTimeOffset? | |
| DeclineReason | string? | Set by the customer side |

Rule (BR-32): a **sent quotation is never edited**. Re-quoting creates a new one and marks the old one Superseded.

### OrderEvent (history timeline — new, not in the EER)

`Id, OrderId, Type, Title, Detail, OccurredAt, ActorUserId?`. Written by the domain on each state change.
Both web pages already show this timeline (coordinator "Order history", customer "Updates").
**Needs a DI row** (proposed DI-30) because it is not in the EER.

### As built (slice 2)

Fields added while implementing, beyond the tables above:

- TransportOrder: `TripNumber` (shown before the Trips module can be asked), `ClosedAt`, and a `Version` row
  version (PostgreSQL `xmin`) so concurrent changes fail instead of overwriting.
- FareQuotation: `ViewCount`, `FirstViewedAt`, `LastViewedAt` ("Opened 2 times" on the web).
- OrderEvent: `Amount` (quotation and payment events).
- Numbers: sequences `orders.order_number_seq` (starts at 1100, above the seeded ORD-10xx) and
  `orders.quotation_number_seq` (`QT-yyyy-nnnn`).
- Every status change is a method on `TransportOrder` (Submit, SendQuotation, AcceptQuotation, RecordPayment,
  DeclineQuotation, ExpireQuotation, ScheduleTrip, StartTrip, Complete, Cancel). **The customer side should call these
  same methods** so both sides follow one set of rules.

### As built (slice 3)

- **Draft**: one nullable `jsonb` column `QuotationDraft` on `TransportOrders` (migration `AddQuotationDraft`). Only a
  pending order has one; sending clears it. Drafts are not written to the history.
- **Pricing**: the client sends `distanceKm` and the hand-priced lines only. The API adds the distance charge itself
  (km × `Orders:FareRates`, default 150 / 210 / 260); a `distance` line from the client is a 400.
  `GET /api/orders/fare-rates` gives the web the same rates.
- **Validity**: a sent quotation must be valid until a time in the future, at most 30 days ahead.
- **Email**: "Fare quotation ready · ORD-…" to the customer's contact email, with every line, the total, the deadline
  in Sri Lanka time and a link (`Orders:CustomerQuotationUrl`). Development saves it in `App_Data/dev-emails/`
  (same folder as the Auth module). A failed email is logged; the quotation stays sent.
- **Errors**: `orders.already_quoted` (409), `orders.no_quotation` (404), `orders.concurrent_change` (409, two
  coordinators saving the same order at once).

### As built (slice 4)

- The coordinator web pages (Submitted orders, Review order / Order details, Quotation sent / details) call the API
  through `features/orders/services/ordersApi.ts`; the orders mocks are gone. The service maps the API's ISO dates and
  numbers to the labels the components show, in Sri Lankan time.
- Submitted orders filters, pages and counts on the server (`tab`, `search`, `pickupDate`, and a new `payment` filter).
- Prepare quote: the coordinator enters the distance; the distance charge is previewed with the rates from
  `GET /api/orders/fare-rates` and priced again by the API on send. Lines left at LKR 0 are not sent.
- Not shown until the API can provide them: "Customer since" (Auth module data) and the sender's name on a quotation.
- Status values renamed in the web as agreed in §3 (`trip-scheduled`, `in-progress`, `cancelled`, `refunded`).

### As built (customer slice 1)

KAN-261 (customer side, Dissanayake; also the API contracts of KAN-259). The coordinator endpoints are unchanged.

- **Endpoints**, group `/api/customer/orders`, tag "Customer orders", policy **`RequireCustomer`** (`customer` only,
  added to `FleetSyncPolicies` and the host's `SharedPolicies`):

  | Method | Route | Use case | Response |
  |---|---|---|---|
  | POST | `/api/customer/orders` | Place Transport Order | 201 + `Location`, `{ orderNumber, status, createdAt }` |
  | GET | `/api/customer/orders?tab=&search=&period=&page=&pageSize=` | View My Orders | `{ items, page, pageSize, totalCount, tabCounts }` |
  | GET | `/api/customer/orders/{orderNumber}` | View Order Details | customer detail record |

- **Who the caller is** (§6): the new `ICustomerDirectory` in `FleetSync.Modules.Auth.Contracts`
  (`FindCustomerAsync(userId)` → `CustomerProfile(UserId, FullName, Email, Phone, IsActive, CompanyId, CompanyName)`),
  implemented by the Auth module. `CustomerScope` resolves the caller once per request from the token's `sub`. No
  customer record, no company or a deactivated account → **403 `orders.customer_profile_missing`** (DI-04 default).
  No token or claim changes.
- **Ownership is company-wide**: every query filters by the caller's `CustomerCompanyId` from the lookup, never from the
  request; another company's order is a **404 `orders.not_found`**, like an unknown one.
- **Snapshot** (§6, decision 5): company name + the placing user's own name, phone and email.
- **Placing**: the request is in API shape (ISO UTC `pickupAt` / `deliverBy`, numbers) and is validated like the web
  wizard (`newOrderValidation.ts`): required stops and contacts (addresses ≤ 300, names ≤ 150, "Keep it to N
  characters (now M)."), Sri Lankan mobile or landline phones (`0[1-9]` + 8 digits or `+94[1-9]` + 8 digits, spaces and
  dashes ignored, saved as `0XXXXXXXXX`), pickup in the future, deliver-by after pickup, weight > 0, whole unit count > 0, packing one of `pallets`,
  `cartons`, `bags`, `loose-items` (→ `CargoType`), only the six handling ids (`fragile`, `keep-upright`,
  `covered-truck`, `forklift-pickup`, `forklift-destination`, `loading-help`) without duplicates. The time rules are
  checked again with the same clock right before `TransportOrder.Submit`, so a pickup that passes in between is a 400,
  never a 500. The customer doesn't choose a vehicle type (the coordinator does when quoting).
- **Cargo (DI-12)**, migration **`AddCustomerOrderFields`**: `Cargo_Name` (the web's cargo type, "Ceramic tiles", 100),
  `Cargo_HandlingFlags` (the ticked needs as text, e.g. `Fragile, KeepUpright`), `Cargo_Description` raised from 200 to
  500, and an index on `(CustomerCompanyId, CreatedAt)`. `Cargo_Handling` still gets readable text ("Fragile, keep
  upright") so the coordinator, trip and driver screens need no change. An empty description falls back to the cargo
  name so coordinator lists always show a cargo line.
- **Trips copy**: Trips keeps a 200-character cargo description and a 100-character units detail. `OrdersForTrips` now
  sends the cargo **name** as the trip's cargo line when the order has one (customer orders); older orders are
  unchanged. The customer form limits units detail to 100 and the note to 500 so every customer order can become a trip.
- **My orders**: tabs and periods are the web's (`all`, `pending-review`, `quoted`, `in-progress` = accepted +
  trip-scheduled + in-progress, `completed`, `declined`; `last-30-days`, `last-3-months`, `last-12-months`,
  `all-time`, counted from the start of that Sri Lankan day). Defaults: `all`, `all-time`, 20 per page (max 100).
  Search matches the order number or either city. Tab counts come from one grouped query for the same search and
  period. Items are raw values; `amount` is the current quotation's total or null.
- **Details**: customer-specific records (no quotation draft, no view counts, no reviewer), the current quotation,
  `tripNumber` only (no vehicle or driver until Trips offers a read contract), `closedAt` and the history with the
  existing event wording.
- Not in this slice: accept / decline from the API, search across companies, trip vehicle and driver, payment details.

### As built (customer slice 2)

KAN-277 (also KAN-275; customer side, Dissanayake): the customer's answer to a fare quotation, the Quotations list and
quotation expiry. No migration. The coordinator endpoints are unchanged.

- **Endpoints**, all `RequireCustomer` and scoped to the caller's company through `CustomerScope` (slice 1); another
  company's order is a 404 `orders.not_found`:

  | Method | Route | Use case | Response |
  |---|---|---|---|
  | GET | `/api/customer/orders/{orderNumber}/quotation` | View Fare Quotation | current quotation + what was quoted |
  | POST | `/api/customer/orders/{orderNumber}/quotation/accept` | Accept Fare Quotation | 200, the quotation |
  | POST | `/api/customer/orders/{orderNumber}/quotation/decline` | Decline Fare Quotation | 200, the quotation |
  | GET | `/api/customer/quotations?tab=&page=&pageSize=` | Quotations list | `{ items, page, pageSize, totalCount, tabCounts, soonestAwaiting }` |

- **Effective status**: a sent quotation past its `ValidUntil` is `expired` in every customer response and list, even
  before the expiry job marks it. Accept and decline refuse it (409 **`orders.quotation_expired`**); the service checks
  this itself for decline, because `DeclineQuotation` only checks the order status.
- **Views**: **every GET counts as a view** (refreshes too) while the quotation can still be answered; the first one
  writes `QuotationOpened`. The coordinator sees the count ("Opened N times"). A view that loses a race with another
  change isn't counted; the GET still answers 200.
- **Answers**: accept → order Accepted, payment stays `awaiting-payment` (set when the quotation was sent). Decline needs
  a reason, trimmed, 1–500 characters (400 `validation_failed`), and closes the order (payment `no-payment`).
  **Repeating the same answer returns 200 unchanged**; the other answer is 409 **`orders.quotation_answered`** (extension
  `quotationStatus`). No sent quotation → 404 `orders.no_quotation`; an order not waiting for an answer → 409
  `orders.invalid_transition`.
- **Concurrency**: answers save through the order's row version (xmin). A lost race reloads once and decides again (so a
  customer racing the expiry job gets 409 expired); a second loss is 409 `orders.concurrent_change`.
- **Sender**: `sentBy` = the preparing coordinator's name from `IStaffDirectory.FindUsersAsync` with role "Operational
  Coordinator", or null when the account can't be found.
- **Quotations list**: each order's current quotation only (no drafts or superseded ones). Tabs `awaiting` (default; sent
  and still valid, soonest `validUntil` first), `accepted`, `declined`, `expired` (stored expired, or sent past its
  validity), `all` (the others newest `sentAt` first); 20 per page, max 100. Tab counts come from one grouped query;
  `soonestAwaiting` covers all pages.
- **Expiry job (DI-46)**: `QuotationExpiryService` runs `QuotationExpiryRunner` at start-up and every
  `Orders:QuotationExpiry:IntervalSeconds` (60), expiring up to `BatchSize` (100) orders per batch while batches come back
  full. A run takes `pg_try_advisory_lock`, so only one API instance works at a time; each order is saved on its own,
  and a save that loses to a customer answer is skipped. `Enabled` is false in the integration tests, which run the
  runner directly. Expiring closes the order, writes the history event and publishes `OrderStatusChanged` (Chat updates
  the room). No notifications in this slice (notifications plan: `quotation` is "planned (Orders)").

### As built (customer order details: the trip)

KAN-262. `GET /api/customer/orders/{orderNumber}` now has a `trip` object next to `tripNumber`: trip number, status (the
Trips API's value), vehicle plate, driver name, planned start and end, and the started / cargo picked up / completed
times. It comes from **`ITripsForCustomers`** (Trips.Contracts; Orders now references that contract project, which
references nothing back), asked only after the company check, so another company's trip is never read. `trip` is null
when the order never had a trip; vehicle and driver are null while the trip is a draft. No migration; the coordinator
endpoints are unchanged.

### As built (customer slice 3)

KAN-253 (customer side, Dissanayake): the customer's Dashboard, in one call. `GET /api/customer/dashboard`,
`RequireCustomer`, scoped to the caller's company through `CustomerScope` (no company or a deactivated account → 403
`orders.customer_profile_missing`). Read-only (no tracking), no migration. It lives in Orders until a Dashboards module
exists, because everything on the page except the trip's vehicle and driver is Orders data.

- **Response** (raw values; the web writes the captions and labels): `customer { fullName, companyName }`,
  `kpis { openOrders, quotationsToReview, tripsInProgress, completedThisMonth, completedThisMonthUnpaid }`,
  `soonestQuotation`, `latestOrders` (4), `activeTrip`, `recentPayments` (2). A company with no orders gets zeros,
  nulls and empty lists.
- **Open orders**: pending-review, quoted, accepted, trip-scheduled and in-progress (the web's open statuses). A quoted
  order whose quotation is past due but not yet expired by the job still counts as open.
- **Quotations to review / banner**: slice 2's "awaiting" rule (each order's current quotation, sent and still valid);
  the banner is the one with the soonest `validUntil`.
- **Trips in progress / trip card**: orders in progress; the card is the one whose trip started last. Assigned,
  started and completed times come from the order's history (`trip-scheduled`, `trip-started`, `delivered`).
  Vehicle plate, driver name and planned start/end come from the trip through **`ITripsForCustomers`** (the same
  contract as Order details, asked only for the company's own order); the trip's own number wins over the one the
  order recorded. Those four are null when the trip can't be found (vehicle and driver also when the vehicle or the
  driver's account can't be). The mapping is `CustomerDashboardRules.ActiveTrip`.
- **Completed this month**: completed orders whose `ClosedAt` falls in the current **Sri Lankan** calendar month
  (`CustomerDashboardRules.MonthBounds`); `completedThisMonthUnpaid` counts those not paid (the "All paid" caption).
- **Latest orders**: the newest 4 by `CreatedAt`, with cargo name (or description), weight and status.
- **Recent payments**: no Payments module yet, so they come from the orders' `PaymentReceived` history entries (time
  and amount), newest 2, only for orders still paid (a refunded payment drops off). `invoiceId` is always null until
  Payments issues invoices; the web hides the Invoice button.
- **Tests**: rules unit-tested with fixed times (month bounds around Colombo midnight, the trip card with and without
  a trip); integration tests build orders at fixed past times and check "completed this month" through the service
  with a fixed clock, so nothing depends on when CI runs. One integration test saves a real assigned trip (Fleet
  vehicle, Auth driver) and checks the card's plate, driver name and planned window.

## 3. Status values (needs agreement — DI-14)

The two frontends use slightly different names. Proposed single list, sent as kebab-case:

| Backend `OrderStatus` | JSON | Coordinator web today | Customer web today |
|---|---|---|---|
| PendingReview | `pending-review` | same | same |
| Quoted | `quoted` | same | same |
| Accepted | `accepted` | same | same |
| TripScheduled | `trip-scheduled` | `trip-created` → **rename** | same |
| InProgress | `in-progress` | (shown as trip-created) → **add** | same |
| Completed | `completed` | same | same |
| Declined | `declined` | same | same |
| QuotationExpired | `quotation-expired` | same | same |
| Cancelled | `cancelled` | `trip-cancelled` → **rename** | same |

`OrderPaymentStatus`: `not-due`, `awaiting-payment`, `paid`, `payment-failed`, `refunded`, `no-payment`.

Allowed transitions are enforced in the domain:
`PendingReview → Quoted → Accepted | Declined | QuotationExpired`,
`Accepted (paid) → TripScheduled → InProgress → Completed`, and `→ Cancelled` from Accepted / TripScheduled /
InProgress **before cargo pickup** (DI-06, owned by the Trips module).

I will rename the coordinator web values to match (they are my pages).

## 4. Coordinator endpoints (this plan)

All under `/api/orders`, tag `Orders`, policy **`RequireOperations`**.

| Method | Route | Use case | Web call it replaces |
|---|---|---|---|
| GET | `/api/orders?tab=&search=&pickupDate=&page=&pageSize=` | View Submitted Orders, Search / Filter, View Orders Payment Status | `getSubmittedOrders` |
| GET | `/api/orders/{orderNumber}` | Review Customer Order / View order details (with history) | `getOrderDetail` |
| PUT | `/api/orders/{orderNumber}/quotation/draft` | Prepare Fare Estimation (save) | `saveQuotationDraft` |
| POST | `/api/orders/{orderNumber}/quotation/send` | Send Fare Quotation (+ email) | `sendQuotation` |
| GET | `/api/orders/{orderNumber}/quotation` | Quotation sent / details | `getSentQuotation` |
| GET | `/api/orders/fare-rates` | Rates the Prepare quote form prices with | `fareRates.ts` (constants today) |

- The list returns `{ items, page, pageSize, totalCount, tabCounts }` (default 20, max 100).
- Routes use the **order number** because the web URLs and people use it; the GUID is still the key.
- Errors: 404 `orders.not_found`, 409 `orders.already_quoted` / `orders.invalid_transition`,
  400 `validation_failed` (empty lines, total ≤ 0, `validUntil` in the past, missing distance).
- Sending a quotation sets the order to Quoted and PaymentStatus to `awaiting-payment`, writes an OrderEvent and
  emails the customer (§6).

**Customer endpoints** (Dissanayake): `/api/customer/orders` — place, list mine, details, accept, decline.
Place, list and details are built (see *As built (customer slice 1)* in §2); view, accept, decline, the Quotations
list and quotation expiry too (*As built (customer slice 2)*).
Ownership comes from the token (`CustomerUserId` / company), never from the request; another customer's order → 404.

## 5. Policies

ADR rules say to use the shared names. Only `RequireFleetAdministrator` and `RequireAuditTrailReader` exist (inside
the Auth module, internal). Proposal:

- Move the shared policy names and role lists into the host (or a small `FleetSync.Modules.Shared` project) so every
  module can use them. Role values are the Auth module's: `owner`, `fleet-administrator`, `coordinator`, `driver`,
  `mechanic`, `customer`.
- `RequireOperations` = `coordinator` (+ `fleet-administrator`? **to confirm against the auth contract**).
- Never include `owner` in a write policy.

## 6. Cross-module dependencies (ask before building)

| Need | From | Proposal |
|---|---|---|
| Customer company name, contact, email for an order | Auth (holds `CustomerCompanies`, users) | Snapshot onto the order at placement (an order should show the details it was placed with). Later: read through a `FleetSync.Modules.Auth.Contracts` lookup (Prasad) |
| Send the quotation email | Auth has an internal `IEmailSender` (pickup folder in dev) | Move `IEmailSender` to a shared project or a Notifications module (Welihena / Arawindi). Until then Orders writes to the same dev pickup folder |
| Payment status | Payments module (Dissanayake) | Orders keeps `PaymentStatus` as a projection; Payments updates it through an Orders contract method or a domain event |
| Trip id and trip progress | Trips module (coordinator) | Trips calls an Orders contract (`MarkTripScheduled`, `MarkInProgress`, `MarkCompleted`, `MarkCancelled`) |
| Vehicle classes and per-km rates (150 / 210 / 260) | Fleet (no owner, OI-27); pricing method OI-07 | Configuration in Orders (`Orders:FareRates`) until Fleet owns vehicle types |

## 7. Development data

A Development-only seeder fills the `orders` schema with the orders the web mocks show (ORD-1028 … ORD-1054,
including the three quoted orders and their quotations), so the coordinator pages look the same before customers can
place real orders. It runs only in Development and only when the tables are empty.

## 8. Tests

- Unit: status transitions, BR-32 (sent quotation immutable / superseded), total = sum of lines, validation rules.
- Integration (PostgreSQL `fleetsync_test`): the migration applies; list paging and tab counts; draft → send →
  quoted; 409 on a second send; 404 for an unknown order; **403 for `customer`, `driver` and `owner`** on every
  coordinator endpoint; 401 without a token.

## 9. Delivery slices (one PR each)

1. Module skeleton: project, `OrdersDbContext` + schema, shared policies, OrderStatus, empty migration, wiring in `Program.cs`.
2. Entities + migration + Development seeder; `GET /api/orders` and `GET /api/orders/{orderNumber}`.
3. Quotations: draft, send (+ email), read.
4. Coordinator web: switch `ordersApi.ts` from mocks to `apiClient`; rename the status values in §3.

## 10. Decisions needed before slice 2

| # | Question | Who | Default if no answer |
|---|---|---|---|
| 1 | Status lists in §3 | Thamod, Dissanayake | As proposed |
| 2 | Order fields and cargo shape (DI-12) | Thamod, Dissanayake | As in §2 |
| 3 | Quotation lines and numbering (DI-13) | Thamod, Prasad | As in §2 |
| 4 | `RequireOperations` role list; where shared policies live | Prasad | `coordinator` only, host project |
| 5 | Customer details: snapshot vs live lookup | Prasad, Dissanayake | Snapshot |
| 6 | Email sender location | Welihena, Arawindi | Shared project |
| 7 | OrderEvent table (new DI-30) | Team | Add it |
