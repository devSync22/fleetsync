# Trips and Availability — coordinator side, assignment and availability plan

Status: **Accepted** (agreed with the team, 2026-12-06) · Author: Thamod Idusara (M05, M07) · KAN-394

Covers KAN-290 (trip lifecycle), KAN-291 (trip data model and contracts), KAN-298 (availability rules) and KAN-299
(availability data model and contracts). The implementation follows the slices in §10.

**Relation to the driver plan.** [`trips-driver-module-plan.md`](trips-driver-module-plan.md) (Welihena, KAN-395)
defines the driver endpoints, the trip status and stage, pickup and proof of delivery. **This plan adopts it as
written** and adds what it leaves to the Trips owner: creating and assigning trips, the coordinator's trip screens,
cancellation, and driver/vehicle/mechanic availability. §9 records the answers to the driver plan's decisions.

## 1. Scope and ownership

| Part | Owner | Where |
|---|---|---|
| Trip entity, assignment, coordinator endpoints, cancellation | Thamod (M05) | Trips module, this plan |
| Driver endpoints, pickup, proof of delivery | Welihena (M06), inside the Trips module | Driver plan |
| Availability rules and the day schedule | Thamod (M07) | Trips module (§3) |
| Vehicles and odometer readings (minimal) | Thamod, until a Fleet owner is named (§2.1) | Fleet module |
| Driver and mechanic accounts, licence data | Prasad | Auth module, through a contract (§2.2) |
| PayHere payment gateway | Dissanayake | Payments |
| **Refund process** | **Thamod — after the payment gateway exists** (§6) | Payments / Orders, later |
| Push / in-app / email notifications | Welihena, Arawindi | Notifications (`INotificationSender`, merged) |

Use cases served (`use-cases.md`): *Create Trip* (includes Check Vehicle Availability, Check Driver Availability, Assign
Vehicle, Driver and Mechanic, Send Trip Assignment Push Notification, Send Trip Detail Email to Customer), *Monitor
Active Trips*, *View Trip Details*, *Manage Trip*, *Cancel Trip* (extended by Provide Cancellation Reason).

**Not in this plan:** the refund (§6), driver leave (§4), service bookings from Maintenance (§4).

## 2. Unblocking decisions

### 2.1 Vehicles — a minimal Fleet module (decided: option B)

The Fleet module has no owner (OI-27), and every trip needs a vehicle. **Thamod builds a minimal Fleet module now**;
the Fleet Administrator's *Manage Vehicles* screens and endpoints stay with the future Fleet owner, who extends it.

| Entity | Fields |
|---|---|
| Vehicle (DI-11) | `Id`, `Plate` (unique, `WP CAB-4521`), `Make?`, `Model`, `VehicleType` (`light-5`, `heavy-9`, `heavy-14` — the same values as quotations), `CapacityTonnes`, `HomeBase`, `Status` (`available`, `under-maintenance`, `out-of-service`, `retired`), `CurrentOdometerKm` |
| OdometerReading (DI-10) | `Id`, `VehicleId`, `ValueKm`, `RecordedAt`, `RecordedByUserId`, `Source` (`trip-start`, `trip-end`, `maintenance`, `manual`); a reading lower than the latest is refused |

`Fleet.Contracts`: `IVehicleDirectory` (list and find vehicles) and `RecordOdometerReading(vehicleId, km, source,
userId)` (used by the driver's start and complete, driver plan §7). "On trip" is **not** stored on the vehicle: it is
worked out from trips (§5). Schema `fleet`.

### 2.2 Drivers and mechanics — Auth `IStaffDirectory` (decided)

`FleetSync.Modules.Auth.Contracts` holds an `IStaffDirectory`. It was planned for Prasad; Thamod built it with slice 2
(it blocked the candidates and create-trip endpoints) as a read-only addition to Auth, for Prasad to review:

| Method | Returns |
|---|---|
| `ListActiveDriversAsync()` | `StaffDriver`: `userId, fullName, phone, email, isActive, licenceClass, licenceExpiry` |
| `ListActiveMechanicsAsync()` | `StaffMechanic`: `userId, fullName, phone, email, isActive` |
| `FindDriverAsync(id)` / `FindMechanicAsync(id)` | one driver or mechanic, active or not (to explain why one can't be assigned) |
| `FindUsersAsync(ids)` | `UserSummary`: `userId, fullName, phone, email, role, isActive` — trip details, history, customer email |

"Active" = the account's `IsActive` flag (not deactivated by a Fleet Administrator). `DriverLicenceClass` mirrors the
Auth licence groups (`light`, `light-lorry`, `heavy`, `heavy-trailer`). **A missing licence expiry counts as not
valid** (`StaffDriver.LicenceValidOn`): the forms make expiry optional today, and assigning a driver whose licence
can't be checked would break the rule. **Staff code** (e.g. `DRV-014` on the Figma cards) is not stored anywhere yet,
so it is left out of the contract; both points are open questions for Prasad.

It also fills "Customer since" and the quotation's "Sent by" on the Orders pages. A mechanic's speciality, workshop and
open jobs (Figma candidate cards) stay hidden until the Maintenance module (Arawindi) can provide them.

## 3. Module layout

```
apps/api/src/Modules/Fleet/FleetSync.Modules.Fleet/             schema "fleet" (minimal, §2.1)
apps/api/src/Modules/Fleet/FleetSync.Modules.Fleet.Contracts/
apps/api/src/Modules/Trips/
├── FleetSync.Modules.Trips/            schema "trips", routes /api/trips and /api/availability
│   ├── Domain/            Trip, TripAssignment, TripEvent (+ TripNote, ProofOfDelivery from the driver plan)
│   ├── Application/
│   │   ├── CoordinatorTrips/   list, details, ready orders, candidates, create, reassign, cancel
│   │   ├── Availability/       availability rules, day schedule
│   │   ├── DriverTrips/        (driver plan)
│   │   └── ProofOfDelivery/    (driver plan)
│   ├── Infrastructure/    TripsDbContext, migrations, dev seeder
│   └── Endpoints/
└── FleetSync.Modules.Trips.Contracts/  trip events for Notifications, Chat, Payments, Reports, Dashboards
apps/api/src/Modules/Orders/FleetSync.Modules.Orders.Contracts/   what Trips needs from Orders (§6)
```

**Read contracts** in `Trips.Contracts` (read-only, no tracking): `ITripsForChat` (who is on an order's trip, DI-45),
`ITripsForReports` (trips in a period), `ITripProofOfDelivery` (driver plan), and **`ITripsForCustomers`** (KAN-262):
`FindForOrderAsync(orderNumber)` gives the order's current trip (not cancelled, else the latest cancelled one, as for
Chat) with trip number, status, vehicle plate (Fleet `IVehicleDirectory`), driver name (Auth `IStaffDirectory`), planned
start and end, and started / cargo picked up / completed times. Vehicle and driver are null while the trip is a draft.
The Orders module's customer Order details use it.

Availability lives inside the Trips module: it is computed mostly from trip assignments. Same patterns as Orders:
Minimal APIs, `Result<T>` with `trips.*` / `fleet.*` error codes, FluentValidation, GUID keys created in the domain
(`ValueGenerated.Never`), enums as strings, `xmin` row version, `decimal(18,2)` for money.

## 4. Entities (Trips module)

### Trip (EER TRIP + DI-07, DI-35)

| Field | Notes |
|---|---|
| `Id`, `TripNumber` | `TRP-2300`, … from a sequence above the numbers the mocks use |
| `OrderId`, `OrderNumber` | One order has at most one **active** trip (EER *Produces* 0..1); a cancelled trip doesn't count |
| Order snapshot | Customer name, pickup/destination (`Location`), cargo summary, weight, distance — copied when the trip is created, so lists need no cross-module call |
| `Status` | `draft`, `assigned`, `in-progress`, `completed`, `cancelled` (driver plan §2, DI-31) |
| `PlannedStart`, `PlannedEnd` (DI-07) | The window used for availability (§5) |
| Current assignment | `VehicleId?`, `DriverUserId?`, `MechanicUserId?` — empty while `draft` (EER 0..1) |
| `CreatedByUserId`, `CoordinatorNote?` | The note is shown to the driver (driver plan `coordinatorNote`) |
| Driver progress | `StartedAt`, `StartOdometerKm`, `CargoPickedUpAt` + pickup fields (DI-35), `DeliveredAt`, `CompletedAt`, `EndOdometerKm` — written by the driver endpoints; `CompletedAt` and `EndOdometerKm` also by *Mark completed* (§7.1) |
| Completion | `CompletedByUserId` (the driver, or the coordinator for them), `CompletionReason?` (only when the coordinator marked it completed) |
| Cancellation | `CancelledAt`, `CancelledByUserId`, `CancellationReason` |
| `Version` | `xmin`: a coordinator cancelling while the driver picks up — exactly one wins (driver plan §5) |

### TripAssignment (DI-08)

One row per assignment, never edited: `TripId`, `VehicleId`, `DriverUserId`, `MechanicUserId`, `AssignedByUserId`,
`AssignedAt`, `Reason?` (on reassignment), `EndedAt?`. The current links stay on `Trip` for fast reads; the history is
here (FR-TRIP-007).

### TripEvent (DI-38)

The coordinator's *Activity* list and lifecycle steps (created, assigned, reassigned, started, picked up, delivered,
completed, cancelled), written by the domain like `OrderEvent` (DI-30).

### Deferred

- **Driver leave (DI-17, FR-DRIVER-007).** No use case records leave; availability ignores leave for now.
- **Service bookings on the availability timeline.** From Maintenance (Arawindi, DI-15) later; until then a vehicle
  `under-maintenance` is unavailable all day.

## 5. Availability rules (KAN-298)

All times in UTC; calendar days in Sri Lanka time, like Orders.

**Trip window.** `PlannedStart` = the order's pickup time. `PlannedEnd` = the order's `DeliverBy`, or when it has none,
`PlannedStart` + 8 hours. The coordinator can change both when creating or reassigning. A **turnaround buffer** of
1 hour (`Trips:TurnaroundMinutes`) is added after every trip.

| Resource | Available for a window when… |
|---|---|
| Vehicle | `Status` is `available` · its `VehicleType` is the quotation's vehicle type or larger · `CapacityTonnes` ≥ cargo weight · no other active trip overlaps (window + buffer) |
| Driver | account active · licence class can drive the vehicle type (below) · licence valid until `PlannedEnd` · no other active trip overlaps (window + buffer) |
| Mechanic | account active · supports at most `Trips:MaxTripsPerMechanic` (**3**) overlapping trips (DI-09) |

"Active trip" = status `assigned` or `in-progress`. A driver or vehicle on an `in-progress` trip that runs past its
`PlannedEnd` stays busy until the trip completes.

| Vehicle type | Licence classes allowed (Auth `LicenceClass`) |
|---|---|
| `light-5` | `light-lorry`, `heavy`, `heavy-trailer` |
| `heavy-9`, `heavy-14` | `heavy`, `heavy-trailer` |

**No double booking (FR-TRIP-003).** Creating or reassigning runs in one transaction that takes a PostgreSQL
transaction-level advisory lock per driver, vehicle and mechanic (`pg_advisory_xact_lock`), re-checks the overlap, then
writes. Two coordinators assigning the same driver at the same moment: the second waits, sees the overlap and gets
`trips.driver_unavailable`. No PostgreSQL extension is needed, so it behaves the same on Supabase and Azure (ADR-0003).

## 6. Order integration (`Orders.Contracts`) and the deferred refund

A new `FleetSync.Modules.Orders.Contracts` exposes the Orders domain methods to Trips. The Trips change and the Orders
change run in **one database transaction** (both contexts share the connection), so they never get out of step.

| Contract method | When Trips calls it | Order becomes |
|---|---|---|
| `GetTripReadyOrdersAsync()` / `GetTripReadyOrderAsync(orderNumber)` | Create trip screen | — (accepted + paid, no active trip) |
| `MarkTripScheduledAsync(orderId, tripId, tripNumber, coordinatorUserId)` | Trip created **with** an assignment | `trip-scheduled` |
| `MarkInProgressAsync(orderId, driverUserId)` | Driver **starts** the trip | `in-progress` |
| `MarkCompletedAsync(orderId, actorUserId)` | Driver completes the trip, or the coordinator marks it completed (§7.1) | `completed` |
| `MarkCancelledAsync(orderId, reason, userId)` | Coordinator cancels the trip | `cancelled` |

**Refund — deferred.** The rule stays as decided (DI-06): cancelling a trip whose order was paid gets an automatic full
refund. But the refund needs Dissanayake's PayHere payment gateway, and **Thamod builds the refund process after it
exists**. Until then:

- A cancelled order whose payment was `paid` **keeps `paid`**; its history says "Refund to be processed". (Today the
  Orders domain sets `refunded` on cancel; slice 3 changes that, so the screens never claim money was returned.)
- Trips publishes `TripCancelled` (in `Trips.Contracts`) with the order and payment facts, so the refund process can
  pick up every cancelled paid order — including ones cancelled before it existed.
- The refund process (later, Thamod): call PayHere, record a REFUND row, and move the order's payment to `refunded`.

## 7. Coordinator endpoints (`RequireOperations`)

Shapes follow the web types in `apps/web/src/features/trips/types.ts` and `availability/types.ts`.

| Method | Route | Use case / web screen |
|---|---|---|
| GET | `/api/trips?status=&search=&date=&page=&pageSize=` | *Monitor Active Trips* — Trips table, counts per status, flags `notStartedOnTime`, `endOdometerMissing`, `completedToday` |
| GET | `/api/trips/attention` | "Needs attention" + latest driver updates on the Trips page |
| GET | `/api/trips/{tripNumber}` | *View Trip Details* — order facts, people, odometer, lifecycle, activity, `pickedUpAt` |
| GET | `/api/trips/ready-orders` | Create trip → choose order (paid orders without an active trip) |
| GET | `/api/trips/candidates?orderNumber=&plannedStart=&plannedEnd=` | Create trip → vehicles, drivers, mechanics that fit (§5), each with why it fits or not |
| POST | `/api/trips` | *Create Trip*: `{ orderNumber, plannedStart?, plannedEnd?, vehicleId?, driverUserId?, mechanicUserId?, note? }` → 201. All three given → `assigned`; none → `draft` |
| GET | `/api/trips/{tripNumber}/candidates?plannedStart=&plannedEnd=` | Change assignment → the same lists for a draft or assigned trip, in its own window or new times; the trip's own booking doesn't count as a clash. Refused (409) once the driver has started |
| PUT | `/api/trips/{tripNumber}/assignment` | *Manage Trip*: assign a draft or reassign before start, with `reason` (writes `TripAssignment`) |
| POST | `/api/trips/{tripNumber}/cancel` | *Cancel Trip*: `{ reason }` (required). Allowed while `draft`, `assigned`, or `in-progress` **before cargo pickup** (DI-06) |
| POST | `/api/trips/{tripNumber}/mark-completed` | *Mark completed* (§7.1): `{ endOdometerKm, reason }` → the updated trip details |
| GET | `/api/availability/day?date=` | Availability page — vehicles with trip bookings, drivers, mechanics |

A trip leaves `draft` only with a vehicle, a driver **and a mechanic** (DI-09). On create / reassign / cancel, Trips sends
through `INotificationSender`: `TripAssigned`, `TripUpdated` or `TripCancelled` to the driver and mechanic (push + in-app),
and the trip detail email to the customer. A notification failure never undoes the trip.

### 7.1 Mark completed (KAN-294, decided 2026-12-17)

Completing a trip is the driver's step (*Complete Trip*). When the driver can't (e.g. their phone died after the
delivery), the coordinator can close the trip for them from Trip details. This is **not on the use case diagram**;
Thamod decided to add it, so the diagram should get it as an extension of *Manage Trip*.

- **Same rules as the driver:** only `in-progress` **after the proof of delivery** (`trips.pod_required` before it); the
  ending odometer must be above the start (`trips.odometer_not_above_start`) and within `Trips:MaxOdometerJumpKm`
  (`trips.odometer_jump_too_large`). A **reason** is required.
- One transaction, like the driver's step: the trip (`CompletedByUserId` = the coordinator, `CompletionReason`), the
  Fleet odometer reading (`trip-end`, recorded by the coordinator) and the order (`completed`).
- After the commit: an in-app + push notification to the driver with the reason, and `TripCompleted` is published as
  for the driver's step. The Trips page's "driver updates" list leaves it out (it isn't the driver's update).
- `GET /api/trips/{tripNumber}` adds `canBeMarkedCompleted` and `markedCompleted { completedAt, markedBy, reason }`.

**Errors** (`trips.*`): `trips.not_found`, `trips.order_not_ready` (not paid, or already has an active trip),
`trips.vehicle_unavailable`, `trips.driver_unavailable`, `trips.mechanic_unavailable`, `trips.licence_not_valid`,
`trips.vehicle_too_small`, `trips.cargo_picked_up` (cancel refused after pickup, DI-06), `trips.invalid_transition`,
`trips.concurrent_change`, `validation_failed`. Fleet: `fleet.vehicle_not_found`, `fleet.odometer_below_last`.

## 8. Development data

Development-only seeders, like Orders: Fleet vehicles from the web mocks (`WP CAB-4521`, `NW LE-7730`, …) and the trips
the Trips and Availability pages show (TRP-2203 in progress, TRP-2208 picked up, …), linked to the seeded orders and to
the shared test driver and mechanic accounts.

## 9. Answers to the driver plan's decisions (its §9)

| # | Driver plan question | Answer |
|---|---|---|
| 1 | Status values + driver `stage` (DI-31) | Agreed as written |
| 2 | Pickup fields on TRIP and a PROOF_OF_DELIVERY table (DI-35) | Agreed |
| 3 | Optional `placeName` on Orders `Location` (DI-36) | Agreed — an optional field and an Orders migration |
| 4 | Does start or pickup move the order to `in-progress`? | **Start** |
| 5 | Who writes the driver endpoints | **Welihena**, in the Trips module after slice 1 exists, reviewed by Thamod |
| 6 | Who owns vehicles and odometer readings | Thamod builds the minimal Fleet module (§2.1) until a Fleet owner is named |
| 7, 8 | Photo limits; vehicle issue route | Arawindi — unchanged |

## 10. Delivery slices (one PR each)

| Slice | Content | Jira | Branch |
|---|---|---|---|
| 0 | Minimal Fleet module (vehicles, odometer readings, contract) + seed vehicles | KAN-302 (part) | `feat/KAN-302-fleet-vehicles-minimal` |
| 1 | Trips module skeleton, `Trip`, `TripAssignment`, `TripEvent`, migration, `Orders.Contracts` | KAN-291, KAN-293 | `feat/KAN-293-trip-creation-api` |
| 2 | Ready orders, candidates, create trip, no double booking, notifications | KAN-293, KAN-301, KAN-302 | same |
| 3 | Trip list, details, attention, reassign, cancel (DI-06, refund deferred §6) | KAN-294 | `feat/KAN-294-trip-status-assignment` |
| 4 | Availability day schedule | KAN-301, KAN-302 | `feat/KAN-301-driver-vehicle-availability-api` |
| 5 | Web: Trips, Create trip, Trip details, Cancel trip, Availability pages on the API | KAN-294, KAN-303, KAN-286 | per slice |
| — | Driver endpoints and proof of delivery (driver plan) | KAN-395 (Welihena) | theirs |
| later | Refund process, after the PayHere gateway (Dissanayake) | new Jira task | — |

Tests in every slice: domain rules (transitions, cancel after pickup, licence and capacity fit, overlap with buffer),
integration tests against PostgreSQL (concurrent assignment of the same driver, 403 for every non-coordinator role,
404 for unknown trips), and the web mapping.

## 11. Decisions (agreed 2026-12-06)

| # | Question | Decision |
|---|---|---|
| 1 | Who builds vehicles now? | Thamod builds a minimal Fleet module (option B) |
| 2 | Staff data from Auth | `IStaffDirectory` in `FleetSync.Modules.Auth.Contracts` (built by Thamod in slice 2, Prasad reviews) |
| 3 | DI-07 trip window | Pickup time → deliver-by, or + 8 h; 1 h turnaround buffer; editable by the coordinator |
| 4 | DI-08 history and double booking | `TripAssignment` history + advisory-lock overlap check |
| 5 | DI-09 mechanic | Required to leave `draft`; at most 3 overlapping trips per mechanic |
| 6 | Trips ↔ Orders consistency | One shared transaction |
| 7 | DI-17 driver leave | Later — no use case today |
| 8 | Mechanic speciality / workshop / open jobs | Hidden until Maintenance provides them |
| 9 | Trip number format | `TRP-nnnn`, sequence from 2300 |
| 10 | `TRIP_EVENT` table | Added (DI-38) |
| 11 | Refund | Deferred: Thamod builds it after Dissanayake's PayHere gateway; cancelled paid orders stay `paid` until then (§6) |
