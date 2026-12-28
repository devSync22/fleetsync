# Trips module — driver side and proof of delivery (API contract)

Status: **Draft for team review** · Author: Welihena (driver app, M06) · KAN-395 · 2026-12-04

The driver's part of the Trips module: reading assigned trips, the trip steps (start, cargo pickup, notes, proof of
delivery, complete) and the odometer readings they record. It serves the driver screens that already run on mock data
(`apps/mobile/src/features/trips`, `apps/mobile/src/features/proof-of-delivery`).

**Ownership.** The Trips module belongs to **Thamod Idusara** (M05: trips, assignment, coordinator side). This document
is only the contract for the driver endpoints, so both sides agree before code is written. **No C# project is created
for it**: the DTOs below go into Thamod's `FleetSync.Modules.Trips` when it exists. Items marked
**"to confirm with Thamod"** are proposals until he agrees.

## Requirements

What the driver side does on `main` today. The details (fields, routes, error shapes) are in §2–§5 below; the driver
use cases are in [use-cases.md](use-cases.md) (Driver).

### Driver journey (KAN-306)

Every step below is for the `driver` role only (`RequireDriver`; a mechanic, customer or owner gets 403) and only on a
trip currently assigned to that driver: any other trip returns 404 `trips.not_found`. The server sets every
timestamp. After each step the coordinator who created the trip gets an in-app `trip-updated` notification. Repeating
a step that is already done returns the trip unchanged. Any step on a cancelled trip is refused with
`trips.cancelled`; a step out of order with `trips.invalid_step`.

| # | Step | Who | What is recorded | Blocked when |
|---|---|---|---|---|
| 1 | **Assigned**: the trip appears on Home (`/driver/today`) or in Upcoming | Coordinator assigns; driver reads | Driver, vehicle and mechanic on the trip; the driver gets a `trip-assigned` notification (in-app + push) | — (cancelled trips are left out of Today) |
| 2 | **Start trip** with the starting odometer | Driver | `startedAt`, `startOdometerKm`; an odometer reading on the vehicle (source TripStart); status `in-progress`, stage `started`; the order moves to `in-progress` | Not `assigned` or not scheduled today (`trips.not_today`); reading not a whole km > 0, below the vehicle's last reading (`trips.odometer_below_last`) or more than 2,000 km above it (`trips.odometer_jump_too_large`) |
| 3 | **Cargo picked up**: who handed it over, cargo condition, optional seal number, 0–3 loading photos | Driver | `cargoPickedUpAt` (from now on the coordinator can't cancel, DI-06), handover fields, photo references (`trips.TripPickupPhotos`); stage `picked-up` | Stage is not `started`; a photo is not JPEG/PNG/WebP or over 5 MB, or more than 3 (`trips.invalid_photo`); photos sent where no photo storage exists (`trips.storage_unavailable`) |
| 4 | **Trip notes**, any number while the trip is in progress | Driver | One note per request (1–500 characters, never edited; a correction is a new note), oldest first in `notes` | Status is not `in-progress` |
| 5 | **Proof of delivery** | Driver | See the delivery evidence rules below; stage `delivered` | Stage is not `picked-up`; a second submission |
| 6 | **Complete trip** with the ending odometer | Driver (or the coordinator for the driver, `mark-completed`, KAN-294) | `completedAt`, `endOdometerKm`; an odometer reading (source TripEnd); status `completed`; the order moves to `completed` | No proof of delivery yet (`trips.pod_required`); reading not above the start (`trips.odometer_not_above_start`) or more than 2,000 km above it (`trips.odometer_jump_too_large`) |

Outside the trip steps:

- **Trip history**: the driver's completed and cancelled trips, newest first, 20 per page (max 100). **Upcoming**:
  assigned trips on later days, soonest first. **This week**: completed trips and kilometres since Monday (Sri Lanka
  time).
- **Profile**: name, contact, licence class and expiry from the staff directory; licence number, address, member
  since and last sign-in are draft values until DI-39 is resolved. Changing the password goes through Auth.
- **Chat**: the driver may message the trip's coordinator and mechanic only (DI-21), in the order's room; the room
  becomes read-only once the trip is completed or cancelled ([chat-module-plan.md](chat-module-plan.md)).

### Delivery evidence rules (KAN-314)

1. The system shall accept one proof of delivery per trip, from the trip's driver only. A second submission is
   refused (409 `trips.proof_of_delivery_exists`).
2. The system shall accept the proof of delivery only after cargo pickup (stage `picked-up`); before that, or on a
   cancelled trip, it is refused (409 `trips.invalid_step` / `trips.cancelled`).
3. The system shall require the recipient's name, 2–80 characters (400 `validation_failed`).
4. The system shall require the cargo condition: `all-received`, `some-missing` or `damaged` (400
   `validation_failed`).
5. The system shall accept optional notes of at most 500 characters (400 `validation_failed`).
6. The system shall accept an optional signature stored as JSON strokes (`paths`, `padWidth`, `padHeight`,
   `signedAt`), never as an uploaded image: 1–200 paths of at most 4,000 characters, each made only of SVG path
   commands and numbers; pad size 1–2000 (400 `validation_failed`).
7. The system shall accept 0–3 photos, each JPEG, PNG or WebP checked by the file's content (not its name or declared
   type) and at most 5 MB (400 `trips.invalid_photo`).
8. The system shall refuse a submission and a photo download where no photo storage is configured, rather than lose
   the files (503 `trips.storage_unavailable`, DI-44).
9. The system shall set the submission time and the submitting driver on the server, and move the trip to stage
   `delivered`.
10. The system shall refuse to complete a trip until its proof of delivery exists (409 `trips.pod_required`).
11. The system shall show the proof of delivery and its photos only to the trip's driver and to coordinators; another
    driver's trip returns 404 `trips.not_found`, and a trip without one returns 404
    `trips.proof_of_delivery_not_found`. Photos are served as downloads. The customer's view is planned (customer
    side).
12. The system shall not record the delivery location (no GPS).

## 1. Where it lives

```
apps/api/src/Modules/Trips/FleetSync.Modules.Trips/        (created by Thamod)
├── Application/DriverTrips/        driver reads, start, pickup, notes, complete
├── Application/ProofOfDelivery/    submit and read proof of delivery
└── Endpoints/DriverTripEndpoints.cs, ProofOfDeliveryEndpoints.cs
```

Schema `trips` (Thamod's). Routes under `/api/trips`. Error codes `trips.*`.

## 2. Status and stage — to confirm with Thamod (DI-31)

A trip has one **status** for everyone and, for the driver, a finer **stage**.

| `status` (JSON) | Meaning |
|---|---|
| `draft` | Created by the coordinator, not yet assigned |
| `assigned` | Driver, vehicle and mechanic assigned |
| `in-progress` | The driver started it |
| `completed` | Ending odometer recorded after proof of delivery |
| `cancelled` | Cancelled by the coordinator (only before cargo pickup, DI-06) |

| `stage` (JSON, driver only) | Set by | Status at that point |
|---|---|---|
| `not-started` | — | `draft` or `assigned` (a cancelled trip keeps the stage it had reached) |
| `started` | `POST /start` | `in-progress` |
| `picked-up` | `POST /pickup` (sets `cargoPickedUpAt`, which locks cancellation, DI-06) | `in-progress` |
| `delivered` | `POST /proof-of-delivery` | `in-progress` |
| `delivered` | `POST /complete` keeps the stage; the status becomes `completed` | `completed` |

`stage` is derived from `startedAt`, `cargoPickedUpAt` and the proof of delivery, so it never disagrees with them.
Spelling follows the Orders plan (`cancelled`, `in-progress`).

Allowed driver steps: `assigned` (scheduled today) → **start** → **pickup** → **proof of delivery** → **complete**.
Every step is refused with `trips.cancelled` once the trip is cancelled, and with `trips.invalid_step` when it is out
of order.

## 3. Response shapes

Times are ISO 8601 UTC. IDs are GUIDs; `tripNumber` (`TRP-2208`) and `orderNumber` (`ORD-1053`) are the readable
numbers used in routes (as in the Orders plan). Field names for stops and cargo follow the Orders plan (DI-36).

### DriverTripResponse

Used by every driver read, including the lists (one shape, as the app already has one `Trip` type).

| Field | Type | Notes |
|---|---|---|
| `id` | GUID | |
| `tripNumber` | string | `TRP-2208` |
| `orderId`, `orderNumber` | GUID, string | |
| `customerName` | string | Company name from the order's customer snapshot |
| `status`, `stage` | enum | §2 |
| `scheduledStart` | date-time | Planned pickup time (DI-07) |
| `plannedEnd` | date-time | End of the trip window (DI-07); the app shows it when there is no `deliverBy` |
| `deliverBy` | date-time? | From the order (optional in Orders) |
| `distanceKm` | int? | Entered by the coordinator while quoting |
| `pickup`, `destination` | `Location` | `{ placeName?, address, city, contactName?, contactPhone? }`. `placeName` is null until Orders stores it (DI-36, DI-40) |
| `vehicle` | object? | `{ id, plate, model, capacityTonnes, lastOdometerKm }` — from Fleet; null if the vehicle can't be found |
| `cargo` | object | `{ cargoType, description, weightKg, unitsCount?, unitsDetail?, handling?, note? }` — from Orders |
| `coordinatorNote` | string? | Note the coordinator adds when assigning |
| `people` | `TripPerson[]` | `{ userId?, name?, role, detail?, phone? }`, in the order customer, mechanic, coordinator; role `coordinator`, `mechanic` or `customer`. `detail` = company for a customer. The customer's `userId` and `name` are null until DI-40 is done |
| `startedAt`, `startOdometerKm` | date-time?, int? | Set by start |
| `cargoPickedUpAt` | date-time? | Set by pickup |
| `deliveredAt` | date-time? | Set by proof of delivery |
| `completedAt`, `endOdometerKm` | date-time?, int? | Set by complete |
| `cancelledAt` | date-time? | Set by the coordinator |
| `notes` | `TripNoteResponse[]` | The driver's notes, oldest first (empty until the notes step, KAN-310) |
| `issueCount` | int | Vehicle issues reported on this trip (from Maintenance, §7); 0 until then (DI-41) |

`TripNoteResponse` = `{ id, text, createdAt }`.

## 4. Endpoints

Policy names are the shared ones from `apps/api/CLAUDE.md` (Prasad is moving them to the host, Orders plan §5).
**Ownership is checked in the query**: a driver only sees trips currently assigned to them; any other trip returns
404 `trips.not_found`, never 403, so trip numbers can't be probed.

### Driver reads — `RequireDriver`

| Method | Route | Response | Notes |
|---|---|---|---|
| GET | `/api/trips/driver/today` | 200 `DriverTripResponse` · 204 none | A trip in progress (whatever day it started); otherwise the assigned trip scheduled today; otherwise the one completed today. Cancelled trips are left out |
| GET | `/api/trips/driver/upcoming?page=&pageSize=` | 200 paged | `assigned` trips on later days, soonest first |
| GET | `/api/trips/driver/history?page=&pageSize=` | 200 paged | `completed` and `cancelled`, newest first |
| GET | `/api/trips/driver/stats/week` | 200 `{ tripCount, distanceKm }` | Completed trips since Monday 00:00 Sri Lanka time |
| GET | `/api/trips/driver/profile` | 200 `DriverProfileResponse` · 404 `trips.driver_profile_not_found` | Driver — Profile (KAN-309). `{ userId, fullName, email?, phone?, isActive, licenceClass, licenceExpiry?, licenceNumber?, address?, memberSince?, lastSignInAt? }`: account and licence from `IStaffDirectory`; the rest is a draft, null until DI-39 is done. Change requests come from Auth's `GET /api/auth/profile-change-requests/mine` |
| GET | `/api/trips/driver/{tripNumber}` | 200 `DriverTripResponse` | Separate from the coordinator's trip details, so the two shapes don't clash |

Paged = `{ items, page, pageSize, totalCount }`, default 20, max 100 (outside 1–100, or `page` < 1: 400
`validation_failed`). "Today" uses the Sri Lanka date (UTC+05:30). **Implemented in KAN-309** (reads only; the steps
below are KAN-310).

### Driver steps — `RequireDriver`

The server sets every timestamp (`startedAt`, `cargoPickedUpAt`, …); the phone's clock is not trusted. Each step
returns the updated `DriverTripResponse` unless stated.

| Method | Route | Body | Rules | Result |
|---|---|---|---|---|
| POST | `/api/trips/{tripNumber}/start` | `{ startOdometerKm }` | status `assigned`, scheduled today; whole km > 0 and **≥ the vehicle's last reading** | 200. Status `in-progress`, stage `started`; records an odometer reading (source TripStart, DI-10); calls Orders `MarkInProgress` |
| POST | `/api/trips/{tripNumber}/pickup` | multipart: `handedOverBy` (2–80), `cargoCondition` (`all-loaded`, `fewer-than-ordered`, `damaged`), `sealNumber?` (≤ 20, letters, digits, `-`), `photos` (0–3) | stage `started` | 200. Stage `picked-up`; sets `cargoPickedUpAt` (DI-06); photos stored as trip documents (`pickup-photo`) |
| POST | `/api/trips/{tripNumber}/notes` | `{ text }` (1–500, trimmed) | status `in-progress` | 201 `TripNoteResponse` |
| POST | `/api/trips/{tripNumber}/complete` | `{ endOdometerKm }` | stage `delivered`; whole km **> `startOdometerKm`** | 200. Status `completed`; records an odometer reading (source TripEnd); calls Orders `MarkCompleted`; triggers the trip completion email (§7) |

**Implemented in KAN-310:** start, pickup (with 0–3 loading photos in the evidence store, DI-43), notes and complete.
Notes are not a step: any number while the trip is in progress, never edited (a correction is a new note), returned
oldest first in `notes`; no notification or event (table `trips.TripNotes`). A step is checked against one state
machine (`Trip.Allows`). **Repeating a step that is already done returns the trip as it is** (200, no new reading,
order change or notification); the same step with a different odometer reading is `trips.invalid_step`. Two identical
requests at once: the trip row's `xmin` lets one save, and the other retries and finds it done. Until proof of
delivery exists, `complete` also runs from `picked-up` (DI-42). After each
step the coordinator (the trip's creator) gets an in-app `trip-updated` notification, and Trips publishes
`TripStarted`, `CargoPickedUp` or `TripCompleted`; proof of delivery and the completion email hook in as handlers.

**Implemented in KAN-315/317/318:** proof of delivery (submit and the two reads below). Submitting is the `Deliver`
step of the same state machine (stage `picked-up` only; a second one is 409, not a repeat), and `complete` again
needs stage `delivered` (`trips.pod_required`, DI-42 resolved). Photos go to `ITripEvidenceStore`, a Development-only
draft until Documents has a contract (DI-44); elsewhere submit and photo downloads answer 503. Reads are for the
trip's driver and coordinators (module policy `RequireTripProofOfDeliveryReader`); the customer read comes with the
customer side. Other modules use `ITripProofOfDelivery` (Trips.Contracts). No location is recorded (no GPS).

Photos (pickup and proof of delivery): JPEG, PNG or WebP, checked by content not extension, at most 5 MB each, at most 3
(proposed).

### Proof of delivery

| Method | Route | Who | Body / result |
|---|---|---|---|
| POST | `/api/trips/{tripNumber}/proof-of-delivery` | driver (`RequireDriver`) | multipart: `recipientName` (2–80), `cargoCondition` (`all-received`, `some-missing`, `damaged`), `notes?` (≤ 500), `signature?` (JSON text, below), `photos` (0–3). Stage must be `picked-up`; one per trip. → 201 `ProofOfDeliveryResponse`; stage becomes `delivered` |
| GET | `/api/trips/{tripNumber}/proof-of-delivery` | the trip's driver; coordinator (`RequireOperations`); customer of the order's company (`RequireCustomer`) | 200 `ProofOfDeliveryResponse` · 404 when none |
| GET | `/api/trips/{tripNumber}/proof-of-delivery/photos/{documentId}` | same | 200 the image (served as a download, `Content-Disposition: attachment`) |

**Signature** (DI-35): the receiver's strokes as drawn on the pad, matching the app's `PodSignature` type. Stored as
JSON, never as an uploaded SVG or image, so no file can carry script.

```json
{ "paths": ["M10 20 L30 40 Q50 60 70 40"], "padWidth": 320, "padHeight": 160, "signedAt": "2026-12-04T05:12:00Z" }
```

Validation: 1–200 paths, each at most 4,000 characters, made only of SVG path commands and numbers
(`MmLlHhVvCcSsQqTtZz`, digits, `.`, `-`, `,`, spaces); `padWidth` and `padHeight` 1–2000. The web app draws it as
SVG paths.

**ProofOfDeliveryResponse**

| Field | Type |
|---|---|
| `id` | GUID |
| `tripId`, `tripNumber` | GUID, string |
| `recipientName` | string |
| `cargoCondition` | enum |
| `notes` | string? |
| `signature` | object? (above) |
| `photos` | `{ documentId, fileName, contentType, sizeBytes }[]` |
| `submittedAt` | date-time |
| `submittedBy` | `{ userId, name }` |
| `tripStage` | enum — `delivered` |

## 5. Errors

RFC 9457 ProblemDetails with `errorCode` and `traceId`, as in the Auth module.

| `errorCode` | Status | When |
|---|---|---|
| `validation_failed` | 400 | `errors` holds messages per field (camelCase) |
| `trips.not_found` | 404 | Unknown trip, or not assigned to this driver / not this customer's |
| `trips.driver_profile_not_found` | 404 | `GET /driver/profile` for a token whose account isn't a driver in the staff directory |
| `trips.cancelled` | 409 | Any driver step after the coordinator cancelled |
| `trips.invalid_step` | 409 | Step out of order; `detail` names the expected step, extensions `tripStatus` and `stage` hold the current ones |
| `trips.not_today` | 409 | Start on a trip scheduled for another day |
| `trips.odometer_below_last` | 400 | Start reading < vehicle's last reading; extension `lastOdometerKm` |
| `trips.odometer_not_above_start` | 400 | End reading ≤ start reading; extension `startOdometerKm` |
| `trips.odometer_jump_too_large` | 400 | Start more than `Trips:MaxOdometerJumpKm` (2,000) above the vehicle's last reading, or end that far above the start; extensions `fromOdometerKm`, `maxJumpKm` (DI-43) |
| `trips.invalid_photo` | 400 | Not JPEG/PNG/WebP by content, empty or over 5 MB, or more than 3; `detail` says which |
| `trips.pod_required` | 409 | `complete` before the proof of delivery (KAN-318) |
| `trips.storage_unavailable` | 503 | Submit or photo download where no evidence storage exists yet (DI-44) |
| `trips.proof_of_delivery_exists` | 409 | A second submission for the same trip |
| `trips.proof_of_delivery_not_found` | 404 | GET before it was submitted |

A coordinator cancelling at the same moment as a driver step: both run in a transaction with a concurrency check on
the trip row, so exactly one wins and the other gets `trips.cancelled` or, for the coordinator, the DI-06 refusal.

## 6. Vehicle issues — assumption only (Arawindi, M08)

The driver app also reports vehicle issues during a trip. That belongs to the Maintenance module (DI-18, DI-32), so
**no contract is defined here**. What the driver app assumes:

- `POST /api/trips/{tripNumber}/issues` (or a Maintenance route Arawindi picks): multipart `category`, a
  "can keep driving" answer, `description` (≤ 500), `photos` (0–3). The server takes the vehicle from the trip and the
  reporter from the token.
- `GET` the driver's own reported issues, newest first.
- The trip's `issueCount` comes from Maintenance (a contract call or an `IssueReported` event).
- A report posts a chat event message ("Issue reported 10:15 · Tyres") and notifies the coordinator and mechanic.

## 7. Cross-module dependencies (assumptions to confirm)

| Need | From | Assumption |
|---|---|---|
| Trip entity, assignment (driver, vehicle, mechanic, coordinator), `cargoPickedUpAt`, cancellation (DI-06), status values | Trips — Thamod | As in §2; driver endpoints live in his module |
| Order number, customer snapshot, `Location`, cargo, `deliverBy`, `distanceKm` | Orders — Thamod | Read through an Orders contract; field names per the Orders plan |
| `MarkInProgress`, `MarkCompleted` on the order | Orders — Thamod | Called on start and complete (Orders plan §6) |
| Vehicle plate, model, capacity, last odometer; record a reading that never decreases | Fleet — no owner yet (OI-27) | A Fleet contract `RecordOdometerReading(vehicleId, km, source, userId)` that rejects lower values (DI-10) |
| Store and read trip photos | Documents — Arawindi (M10, DI-19) | Store a file against a trip → `documentId`; types `pickup-photo`, `pod-photo` |
| Shared policies `RequireDriver`, `RequireOperations`, `RequireCustomer`; user names and phones; a customer's company | Auth — Prasad | Policies moved to the host; an Auth contract lookup (the token has no company claim) |
| Push and in-app notifications (trip assigned, updated, cancelled) | Notifications — Welihena | Trips publishes the events below; Notifications sends them |
| Trip completion email to the customer | Email Management — Arawindi (KAN-92) | Requested through Notifications' email channel (see notifications plan) |
| Chat room status and trip event messages | Chat — Welihena | Trips publishes the events below |

**Events published by Trips** (in-process domain events): `TripAssigned`, `TripUpdated`, `TripStarted`,
`CargoPickedUp`, `TripDelivered`, `TripCompleted`, `TripCancelled`. Payload:
`{ tripId, tripNumber, orderId, orderNumber, driverUserId?, mechanicUserId?, coordinatorUserId, occurredAt }`.

## 8. Tests (when implemented)

- Unit: step order, odometer rules (≥ last, > start), cancelled trip refuses every step, signature validation.
- Integration: 404 for another driver's trip, 403 for `mechanic`, `customer` and `owner` on driver steps, 401 without a
  token, one proof of delivery per trip, cancel vs pickup race.

## 9. Decisions needed

| # | Question | Who | Default if no answer |
|---|---|---|---|
| 1 | Status values + driver `stage` (§2, DI-31) | Thamod | As proposed |
| 2 | Pickup fields on TRIP and a PROOF_OF_DELIVERY table (DI-35) | Thamod | As proposed |
| 3 | Optional `placeName` on Orders `Location` (DI-36) | Thamod | Added, optional |
| 4 | Does start or pickup move the order to `in-progress`? | Thamod | Start |
| 5 | Who writes the driver endpoints inside the Trips module | Thamod, Welihena | Welihena, in Thamod's module, reviewed by him |
| 6 | Who owns vehicles and odometer readings (OI-27, DI-10) | Team | Fleet module, owner to be named |
| 7 | Photo limits (JPEG/PNG, 5 MB, 3 per step) | Arawindi (Documents) | As proposed |
| 8 | Vehicle issue route and values (§6, DI-32) | Arawindi | As in §6 |
