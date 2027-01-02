# FleetSync — Customer Orders and Quotations: manual test cases (KAN-279)

Manual test cases for the customer side of the Orders module: placing an order, My orders, Order details, fare
quotations (sent by the coordinator, answered by the customer), the Quotations list, the trip shown on Order details
and the customer dashboard API. Fill in the **Result** column as you run them (✅ Pass / ❌ Fail + a note).

| | |
| --- | --- |
| **Code under test** | `main` at `fbba13b` (KAN-263, KAN-277), plus the open branches listed per area below |
| **Environment** | API on `http://localhost:5215` (Development, .NET 10); web on `http://localhost:5173` (`npm run dev:web`) |
| **Database** | Local PostgreSQL 18, `fleetsync_dev` on `127.0.0.1`. **Never** run these against Supabase (ADR-0003) |
| **Method** | API: HTTP calls (Postman, `FleetSync.Api.http` or `curl`) with a bearer token. Web: by hand in the browser |
| **Design** | [orders-module-plan.md](../design/orders-module-plan.md) §2 (as built), §3 (statuses), §4 (endpoints) |
| **Last updated** | 2026-12-24 |

## Summary

| Area | Needs branch | Cases | Result |
| --- | --- | ---: | --- |
| 1. Place order (web wizard + API) | `main` | 12 | |
| 2. My orders and Order details | `main` | 15 | |
| 3. Quotation sent by the coordinator | `main` | 6 | |
| 4. Customer quotation (view, accept, decline, expiry) | `main` | 14 | |
| 5. Quotations list | API: `main`; web: `feat/KAN-278-web-customer-quotations` | 9 | |
| 6. Trip on Order details (`ITripsForCustomers`) | `feat/KAN-262-trips-for-customers` | 6 | |
| 7. Customer dashboard API | `feat/KAN-253-api-customer-dashboard` | 9 | |
| | | **71** | |

**Expected result** gives the HTTP status and, where there is one, the ProblemDetails `errorCode`. A 400 from
validation has `errorCode` `validation_failed` and an `errors` object keyed by field (for example `cargo.unitsDetail`).
401 and 403 come from the authorization policies (`RequireCustomer` on `/api/customer/*`, `RequireOperations` on
`/api/orders/*` and `/api/trips/*`) and carry no Orders error code.

## Test data

### Accounts

Development only. Set `Auth:DevTestAccounts:Password` in User Secrets and restart the API (see
[auth-module.md](../runbooks/auth-module.md)). Every test account uses that password. Get a token with
`POST /api/auth/login` (`email`, `password`) and send it as `Authorization: Bearer <accessToken>`.

| Role | Email | Used for |
| --- | --- | --- |
| Customer | `customer@fleetsync.local` | Company "FleetSync Test Customer (Pvt) Ltd". Places and answers orders |
| Operational Coordinator | `coordinator@fleetsync.local` | Sends quotations, creates and assigns trips |
| Driver | `driver@fleetsync.local` | Driver on the assigned trip (area 6) |
| Mechanic | `mechanic@fleetsync.local` | Mechanic on the assigned trip (area 6) |
| Fleet Administrator | `admin@fleetsync.local` | Approves a second customer (below) |

**Another company's order** (the 404 cases): the orders seeded by `Orders:SeedDevelopmentData` (for example the ones
on the coordinator's Submitted orders page) don't belong to the test customer's company, so any of them works. For a
real second company, register a customer at `/auth/register`, verify the email from `App_Data/dev-emails/`, approve
it as the admin, and place an order with that account.

### An order with a quotation

1. As the customer, place an order (case PO1), with a pickup at least a day ahead. Note the `orderNumber` (e.g. `ORD-1104`).
2. As the coordinator, send a quotation:

   ```http
   POST /api/orders/ORD-1104/quotation/send
   Authorization: Bearer <coordinator token>
   Content-Type: application/json

   {
     "vehicleType": "heavy-9",
     "distanceKm": 120,
     "lines": [
       { "kind": "load", "label": "Loading", "detail": "Forklift at pickup", "amount": 2500 },
       { "kind": "tolls", "label": "Expressway tolls", "detail": null, "amount": 1200 }
     ],
     "validUntil": "<a UTC time 1–30 days ahead, e.g. 2026-12-31T12:30:00Z>",
     "message": "Price includes loading at your warehouse."
   }
   ```

   Line kinds you can send: `load`, `handling`, `special`, `tolls`, `other`. Leave out `distance`: the API prices it.
   Vehicle types and rates per km: `light-5` LKR 150, `heavy-9` LKR 210, `heavy-14` LKR 260
   (`GET /api/orders/fare-rates`).
3. The order is now `quoted` and the customer gets the quotation email (saved in `App_Data/dev-emails/`).

For an **expiring quotation** (cases CQ11–CQ14), send one with `validUntil` about 3 minutes ahead. The expiry job runs
once at startup and then every 60 seconds (`Orders:QuotationExpiry:IntervalSeconds`).

### A paid order (areas 6 and 7)

Creating a trip needs an order that is accepted **and paid** (`GET /api/trips/ready-orders`). The dashboard's Recent
payments need a `PaymentReceived` event. Until the Payments module's checkout exists (KAN-269, slice 1), no endpoint
records a payment. For now, mark one of the test customer's accepted orders as paid **on the local `fleetsync_dev`
only**. This copies what `TransportOrder.RecordPayment` writes:

```sql
-- Local fleetsync_dev only. Never on Supabase. Replace ORD-1104 with an accepted order of the test customer.
BEGIN;
UPDATE orders."TransportOrders"
   SET "PaymentStatus" = 'Paid', "UpdatedAt" = now()
 WHERE "OrderNumber" = 'ORD-1104' AND "Status" = 'Accepted' AND "PaymentStatus" = 'AwaitingPayment';
INSERT INTO orders."OrderEvents" ("Id", "OrderId", "Type", "OccurredAt", "ActorUserId", "Detail", "Amount")
SELECT uuidv7(), o."Id", 'PaymentReceived', now(), o."CustomerUserId", 'manual-test', q."Total"
  FROM orders."TransportOrders" o
  JOIN orders."FareQuotations" q ON q."OrderId" = o."Id" AND q."Status" = 'Accepted'
 WHERE o."OrderNumber" = 'ORD-1104';
COMMIT;
```

Check that the `UPDATE` reports one row before you commit. Once checkout exists, pay with a PayHere sandbox card instead.

---

## 1. Place order

Web: `/customer/new-order` (three steps: Route → Cargo → Review). API: `POST /api/customer/orders`, 201 with
`orderNumber`, `status` `pending-review`, `createdAt`, and a `Location` header.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| PO1 | Place a valid order | Signed in as the customer | Fill Route (Colombo 10 → Kandy, pickup tomorrow 08:00, contacts with 10-digit phones such as `077 214 5590`), Cargo (Ceramic tiles, Pallets, 8000 kg, 16), tick "I confirm these details are correct.", **Submit order** | Goes to `/customer/orders/<new number>`; status Pending review; the order is first in My orders | Web | |
| PO2 | Place a valid order through the API | Customer token | `POST /api/customer/orders` with `pickup`, `pickupAt` (future), `destination`, `cargo` (`cargoType`, `packing` `pallets`, `weightKg` 8000, `unitsCount` 16, `handling` `["fragile"]`) | 201; body `status` `pending-review`; `Location` ends with the order number; the order's company is the caller's, whatever the body says | API | |
| PO3 | Next shows the step's errors | On Route, nothing filled in | Press **Next: cargo details** | Stays on Route; errors such as "Enter the pickup address." and "Enter a phone number." under the fields; focus moves to the first one | Web | |
| PO4 | Submit without the confirmation | All steps valid, on Review | Press **Submit order** without ticking the box | "Tick the box to confirm before you submit."; no request is sent | Web | |
| PO5 | Missing fields from the API | Customer token | `POST /api/customer/orders` with `{}` | 400 `validation_failed`; `errors` has `pickup`, `pickupAt`, `destination`, `cargo` | API | |
| PO6 | Invalid values from the API | Customer token | Send a phone `12345`, `weightKg` 0, `unitsCount` 2.5, `packing` `boxes`, `handling` `["fragile","fragile"]` | 400 `validation_failed`; messages "Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.", "Enter a weight above 0 kg…", "Enter a whole number above 0.", "Use one of: pallets, cartons, bags, loose-items.", "Each handling need may appear only once." | API | |
| PO7 | Server 400 shown on the field | On Review with Cargo weight `100000000` (the web only checks > 0) | Tick the box, **Submit order** | API answers 400 on `cargo.weightKg`; the wizard jumps back to Cargo and shows "Enter a weight up to 99,999,999 kg." under Weight, with focus on it; no banner | Web | |
| PO8 | Unit size limit (web) | On Cargo | Type 101 characters in the unit size field (label depends on packing), **Next** | "Keep it to 100 characters (now 101)."; can't move on | Web | |
| PO9 | Unit size limit (API) | Customer token | `cargo.unitsDetail` of 101 characters | 400 `validation_failed`, `errors["cargo.unitsDetail"]` | API | |
| PO10 | Pickup date in the past (web) | On Route | Choose yesterday as the pickup date, **Next** | "Choose a date from today onwards." | Web | |
| PO11 | Pickup time already passed (web and API) | On Route; customer token | Web: today with a time an hour ago, **Next**. API: `pickupAt` one minute ago | Web: "This time has already passed. Choose a later time." API: 400, `errors["pickupAt"]` "The pickup time has already passed. Choose a later time." | Web + API | |
| PO12 | Deliver-by before pickup | Customer token | `deliverBy` equal to `pickupAt` | 400, `errors["deliverBy"]` "Deliver-by must be after the pickup date and time." | API | |

## 2. My orders and Order details

Web: `/customer/orders` and `/customer/orders/:orderId`. API: `GET /api/customer/orders?tab=&search=&period=&page=&pageSize=`
and `GET /api/customer/orders/{orderNumber}`. Tabs: `all`, `pending-review`, `quoted`, `in-progress` (accepted,
trip-scheduled and in-progress), `completed`, `declined`. Periods: `last-30-days`, `last-3-months`, `last-12-months`,
`all-time`. Page size: default 20, maximum 100.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| MO1 | Tabs and counts | The customer has orders in at least three statuses (pending review, quoted, declined) | Open My orders; click each tab | Each tab lists only its statuses; the count on every tab matches its rows; In progress also lists accepted (awaiting payment) orders | Web | |
| MO2 | Tab counts from the API | As MO1 | `GET /api/customer/orders?tab=quoted` | 200; `items` only `quoted`; `tabCounts` has all six tab ids, and `tabCounts.all` equals the sum of the others | API | |
| MO3 | Search | An order to Kandy | Type `kandy`, then part of an order number (e.g. `1104`) in "Search order number or city" | Matches on order number or pickup/destination city, any case; tab counts follow the search | Web | |
| MO4 | Search with no match | — | Search `zzz` | Empty state "No matching orders" with the search text | Web | |
| MO5 | Period filter | An order older than 30 days (or use the seeded data) | Switch Last 30 days → All time | Older orders appear only for the longer periods; counts change with the period | Web | |
| MO6 | Paging | More than 20 orders in one tab (place more, or use `pageSize=2` in the API) | `GET /api/customer/orders?pageSize=2&page=2`; on the web use the pager | 200; `page` 2, `pageSize` 2, `totalCount` unchanged, the next 2 newest orders | API + Web | |
| MO7 | Invalid list query | Customer token | `?tab=open`, `?period=week`, `?page=0`, `?pageSize=101` | 400 `validation_failed` for each, naming the allowed values or the range | API | |
| MO8 | Empty tab | A tab with no orders, e.g. Completed | Open it | Empty state "No completed orders" / "Delivered orders appear here." | Web | |
| MO9 | Order details | An order with a sent quotation | Open it from My orders | Route, cargo, quotation, history and progress match the order; the breadcrumb goes back to My orders | Web | |
| MO10 | Order details from the API | Customer token | `GET /api/customer/orders/ORD-1104` | 200 with route, cargo, the current quotation and the history | API | |
| MO11 | Another company's order → 404 | An order number of another company (see Test data) | `GET /api/customer/orders/<that number>`; also open `/customer/orders/<that number>` | API: 404 `orders.not_found`. Web: "Order not found" | API + Web | |
| MO12 | Unknown order → 404 | — | `GET /api/customer/orders/ORD-999999` | 404 `orders.not_found`, the same response as MO11 (no hint the order exists) | API | |
| MO13 | Coordinator token → 403 | Coordinator token | `GET /api/customer/orders` and `GET /api/customer/orders/ORD-1104` | 403 | API | |
| MO14 | No token → 401 | — | The same calls without `Authorization` | 401 | API | |
| MO15 | Customer token on coordinator routes → 403 | Customer token | `GET /api/orders`, `GET /api/orders/ORD-1104` | 403 | API | |

## 3. Quotation sent by the coordinator

API: `POST /api/orders/{orderNumber}/quotation/send` (coordinator). See Test data for the body.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| QS1 | Send a quotation | Order pending review; coordinator token | Send the Test data body | 201; `Location` `/api/orders/ORD-1104/quotation`; order status `quoted`, payment status `awaiting-payment`; email in `App_Data/dev-emails/` | API | |
| QS2 | Distance charge added by the API | As QS1 (`heavy-9`, 120 km) | Read the response lines | First line kind `distance`, label "Distance charge", detail "120 km × LKR 210", amount 25200; total = 25200 + 2500 + 1200 = **LKR 28,900** | API | |
| QS3 | Client can't send the distance line | Another pending order | Add a line with `"kind": "distance"` | 400 `validation_failed`: "Don't send the distance charge: it is calculated from distanceKm." | API | |
| QS4 | Validity limits | Another pending order | `validUntil` in the past; then 31 days ahead; then `distanceKm` 0 | 400: "The quotation must be valid until a time in the future." / "A quotation can be valid for at most 30 days." / `distanceKm` range 1–2000 | API | |
| QS5 | Send twice | The order from QS1 | Send again | 409 `orders.already_quoted` | API | |
| QS6 | Customer can't send | Customer token | Send for the customer's own order | 403 | API | |

## 4. Customer quotation

API: `GET /api/customer/orders/{orderNumber}/quotation`, `POST …/quotation/accept`, `POST …/quotation/decline`
(`{ "reason": "…" }`, 1–500 characters). Web: `/customer/quotations/:orderId` (Fare quotation page).
Use a new quoted order for each answer case.

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| CQ1 | View a quotation | A quoted order | `GET /api/customer/orders/ORD-1104/quotation` | 200; status `sent`, lines incl. the distance charge, total, `validUntil`, the coordinator's message and name | API | |
| CQ2 | Viewing counts as opened | As CQ1 | GET twice, then the coordinator opens `GET /api/orders/ORD-1104/quotation` | The coordinator side shows the quotation was opened (a `QuotationOpened` history entry) | API | |
| CQ3 | No quotation yet | An order pending review | GET its quotation | 404 `orders.no_quotation` | API | |
| CQ4 | Accept | A quoted order | `POST …/quotation/accept` | 200; quotation status `accepted`; the order becomes `accepted` with payment `awaiting-payment`; history "Quotation accepted" | API | |
| CQ5 | Accept again → 200 | The order from CQ4 | `POST …/quotation/accept` again | 200 with the same quotation; no second history entry | API | |
| CQ6 | Accept on the web | A quoted order | Open the Fare quotation page, **Accept** | Goes to Order details with the banner "Quotation accepted" / "Payment will be available soon." *(web from `feat/KAN-278-web-customer-quotations`)* | Web | |
| CQ7 | Decline with an empty reason → 400 | A quoted order | `POST …/quotation/decline` with `{ "reason": "  " }` | 400 `validation_failed`, `errors["reason"]` "Tell the coordinator why you are declining."; the order stays `quoted` | API | |
| CQ8 | Decline with a reason | A quoted order | `POST …/quotation/decline` with `{ "reason": "Found a closer supplier." }` | 200; quotation `declined` with the reason; the order becomes `declined` (closed, payment `no-payment`) | API | |
| CQ9 | Decline on the web | A quoted order | **Decline**, leave Reason empty, confirm; then type a reason and confirm | Empty: the error shows under the Reason box. With a reason: the page shows the declined state | Web | |
| CQ10 | Accept after decline → 409 | The order from CQ8 | `POST …/quotation/accept` | 409 `orders.quotation_answered`, `quotationStatus` `declined`; nothing changes. (Decline after accept gives the same code with `accepted`) | API | |
| CQ11 | Accept an expired quotation → 409 | A quotation sent with `validUntil` ~3 min ahead; wait until it has passed | `POST …/quotation/accept` (even before the job has run) | 409 `orders.quotation_expired` | API | |
| CQ12 | Decline an expired quotation → 409 | As CQ11 | `POST …/quotation/decline` with a reason | 409 `orders.quotation_expired` | API | |
| CQ13 | The expiry job expires it | A quotation past its `validUntil`, API running | Wait up to 60 s (or restart the API: the job also runs at startup), then GET the order | Order status `quotation-expired`, payment `no-payment`, `QuotationExpired` in its history; the quotation shows `expired`; the API log has no errors | API | |
| CQ14 | Expired on the web | As CQ13 | Open the Fare quotation page | The page shows it expired; Accept and Decline aren't offered | Web | |

## 5. Quotations list

API: `GET /api/customer/quotations?tab=&page=&pageSize=`. Tabs: `awaiting` (default; sent and still valid),
`accepted`, `declined`, `expired` (also sent ones past validity), `all`. The response has `items`, `tabCounts` and
`soonestAwaiting`. Web: `/customer/quotations` (connected to the API on `feat/KAN-278-web-customer-quotations`).

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| QL1 | Default tab is awaiting | At least one awaiting quotation | `GET /api/customer/quotations` | 200; only sent, still-valid quotations, soonest `validUntil` first | API | |
| QL2 | Tab counts | Quotations in each state (from area 4) | `GET /api/customer/quotations?tab=all` | `tabCounts` for all five tabs; `all` = awaiting + accepted + declined + expired; drafts and superseded quotations never counted | API | |
| QL3 | Past validity counts as expired before the job runs | A quotation that passed `validUntil` within the last minute | GET `?tab=awaiting` and `?tab=expired` | Not in awaiting; listed in expired | API | |
| QL4 | Invalid tab | — | `?tab=open` | 400 `validation_failed`: "Use one of: awaiting, accepted, declined, expired, all." | API | |
| QL5 | Tabs on the web | As QL2 | Click Awaiting answer, Accepted, Declined, Expired, All | Each tab's rows and count match the API | Web | |
| QL6 | Soonest awaiting banner | Two awaiting quotations with different `validUntil` | Open the page | Banner names the count waiting and the order that expires soonest, e.g. "… · ORD-1104 expires Tue, 29 Dec 2026 at 18:00", with "After a quotation expires, the coordinator has to price the order again." | Web | |
| QL7 | No banner when nothing waits | No awaiting quotations | Open the page | No banner; `soonestAwaiting` is null in the API | Web + API | |
| QL8 | Empty state | A customer with no quotations (e.g. the second company) | Open Awaiting answer, then All | "No quotations waiting for your answer" / "No quotations yet" with their descriptions | Web | |
| QL9 | Company scoping and roles | Second company with its own quotation | List as each customer; call with a coordinator token; without a token | Each customer sees only their company's; coordinator 403; no token 401 | API | |

## 6. Trip on Order details (`ITripsForCustomers`)

`GET /api/customer/orders/{orderNumber}` gains a `trip` object: `tripNumber`, `status` (`draft`, `assigned`,
`in-progress`, `completed`, `cancelled`), `vehiclePlate`, `driverName`, `plannedStart`, `plannedEnd`, `startedAt`,
`cargoPickedUpAt`, `completedAt`. Needs `feat/KAN-262-trips-for-customers` and a paid order (see Test data).

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| TI1 | No trip yet | An accepted, paid order without a trip | Customer: GET the order | 200; `trip` is null | API | |
| TI2 | Draft trip → no vehicle or driver | As TI1 | Coordinator: `POST /api/trips` with `{ "orderNumber": "ORD-1104" }` (no vehicle, driver or mechanic). Customer: GET the order | `trip.status` `draft`; `vehiclePlate` and `driverName` null; `plannedStart`/`plannedEnd` set (the order's pickup window) | API | |
| TI3 | Assigned trip → vehicle, driver and window | The draft from TI2 | Coordinator: `GET /api/trips/{tripNumber}/candidates`, then `PUT /api/trips/{tripNumber}/assignment` with a free vehicle, `driver@fleetsync.local`'s id and `mechanic@fleetsync.local`'s id. Customer: GET the order | `trip.status` `assigned`; `vehiclePlate` (the chosen vehicle, e.g. `WP LB-4521`), `driverName` "Test Driver"; `plannedStart`/`plannedEnd` match the assignment | API | |
| TI4 | Step times | The assigned trip | Driver starts the trip and records pickup (mobile app or `POST /api/trips/{tripNumber}/start`, `/pickup`). Customer: GET the order | `trip.status` `in-progress`; `startedAt` and `cargoPickedUpAt` set | API | |
| TI5 | Cancelled trip still shown | A second assigned trip, before pickup | Coordinator: `POST /api/trips/{tripNumber}/cancel` with a reason. Customer: GET the order | `trip.status` `cancelled` (the latest cancelled trip is shown when there's no active one) | API | |
| TI6 | Another company never sees the trip | The order from TI3 | Second customer: GET that order | 404 `orders.not_found` (the trip isn't read before the company check) | API | |

## 7. Customer dashboard API

`GET /api/customer/dashboard` (customer only). Needs `feat/KAN-253-api-customer-dashboard`. The web dashboard is
still mock data (KAN-254), so these are API cases only. Response: `customer` (`fullName`, `companyName`), `kpis`
(`openOrders`, `quotationsToReview`, `tripsInProgress`, `completedThisMonth`, `completedThisMonthUnpaid`),
`soonestQuotation`, `latestOrders` (4 newest), `activeTrip`, `recentPayments` (2 newest).

| ID | Title | Preconditions | Steps | Expected result | Type | Result |
| --- | --- | --- | --- | --- | --- | --- |
| CD1 | New company: all zero | The second customer before placing any order | GET the dashboard | 200; `customer` names them and their company; all KPIs 0; `soonestQuotation` and `activeTrip` null; empty lists | API | |
| CD2 | Counts | The test customer after areas 1–4 | GET the dashboard; compare with My orders | `openOrders` = orders not completed, declined, expired or cancelled; `quotationsToReview` = awaiting quotations (QL1); `tripsInProgress` = orders in progress | API | |
| CD3 | Soonest quotation | Two awaiting quotations | GET the dashboard | `soonestQuotation` is the one with the earliest `validUntil`, same as `soonestAwaiting` in QL6 | API | |
| CD4 | Latest orders | More than 4 orders | GET the dashboard | `latestOrders` has the 4 newest by `createdAt`, newest first, with their status | API | |
| CD5 | Active trip | The in-progress order from TI4 | GET the dashboard | `activeTrip` is that order, with `startedAt` from its history. (Vehicle, driver and planned window are null on this branch until it reads `ITripsForCustomers`) | API | |
| CD6 | Recent payments | One or two paid orders (see Test data: "A paid order") | GET the dashboard | `recentPayments` lists them newest first with `orderNumber`, `paidAt`, `amount` = the quotation total; `invoiceId` null | API | |
| CD7 | Completed this month | An order completed this month (complete the TI4 trip with proof of delivery) | GET the dashboard | `completedThisMonth` counts it (Sri Lankan calendar month); `completedThisMonthUnpaid` counts completed ones not paid | API | |
| CD8 | Company scoping | Both customers have orders | GET the dashboard as each | Each sees only their own company's counts, orders and payments | API | |
| CD9 | Roles | — | Coordinator token; no token | 403; 401 | API | |

## Findings

Record failures here: the case ID, what happened, the request and response (no tokens or passwords), and the fix or
issue raised.

| Case | What happened | Follow-up |
| --- | --- | --- |
| | | |
