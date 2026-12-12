# Progress: Senuth Dintharu (Welihena) — driver, proof of delivery, chat and notifications

**Last updated:** 12 December 2026

This page describes the code on `main` (up to `31e3e87`, KAN-315/317/318 proof of delivery, #56) plus the
`Drafts:Enabled` setting from branch `feat/hosted-demo-drafts`, which is merged together with this page.
Jira statuses are as of the date above.

## Scope

| Feature | Jira | Epic | What it covers |
|---|---|---|---|
| Driver Dashboard | KAN-86 | KAN-11 Driver, Mechanic & Maintenance Operations | Driver home, trips, trip steps with odometer readings, trip history, driver profile (mobile + Trips driver API) |
| Proof of Delivery | KAN-89 | KAN-11 | Delivery evidence (receiver, signature, photos), trip completion (mobile + Trips API) |
| Real-time Chat | KAN-87 | KAN-12 | Order chat rooms for customer, coordinator, driver and mechanic (Chat module, SignalR, web + mobile) |
| Push Notifications | KAN-88 | KAN-12 | In-app inbox, push to phones, preferences (Notifications module, web + mobile) |
| Contracts | KAN-395 | KAN-387 | Driver, proof of delivery and chat API contracts |

## Status by feature

### Driver Dashboard (KAN-86)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-306 | Requirements & Driver Journey | To Do | — |
| KAN-307 | Mobile UI & Interaction Design | To Do | Screens follow the Figma driver frames |
| KAN-308 | Mobile Frontend Development | Done | Driver home, trip details, start trip, cargo picked up, active trip, trip history, profile, renew licence |
| KAN-309 | Driver Dashboard Backend APIs | In Review | `GET /api/trips/driver/*` reads, driver profile (with the DI-39 / DI-40 drafts) |
| KAN-310 | Trip Status & Odometer Integration | Done | `POST /api/trips/{tripNumber}/{start,pickup,complete}` with odometer readings through Fleet.Contracts |
| KAN-311 | Functional, Mobile & Access Testing | In Progress | API integration tests (drivers only, own trips only); mobile Jest tests |
| KAN-312 | Code Review & Refactoring | To Do | — |
| KAN-313 | Documentation & Demonstration | To Do | — |

### Proof of Delivery (KAN-89)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-314 | Requirements & Delivery Evidence Rules | To Do | Rules implemented from the driver plan; not written up as a requirements document |
| KAN-315 | Data Model & API Contracts | Done | `trips.ProofsOfDelivery`, `trips.ProofOfDeliveryPhotos` (migration `AddProofOfDelivery`) |
| KAN-316 | Driver Proof of Delivery UI | Done | Proof of delivery screen, complete trip screen |
| KAN-317 | Backend Evidence Capture & Validation | Done | Multipart submit, file type and size checks, evidence store (DI-44 draft) |
| KAN-318 | Trip Completion & Document Integration | In Progress | `complete` requires a proof of delivery (DI-42 resolved); Documents integration waits for M10 |
| KAN-319 | Functional, Security & Integration Testing | In Progress | Integration tests for submit, read access, 503 without storage |
| KAN-320 | Code Review & Refactoring | To Do | — |
| KAN-321 | Documentation & Demonstration | To Do | — |

### Real-time Chat (KAN-87)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-338 | Requirements & Conversation Flow | To Do | Flow documented in `docs/design/chat-module-plan.md` |
| KAN-339 | Chat Architecture & API Contracts | Done | Chat module, schema `chat`, REST + SignalR hub |
| KAN-340 | Chat Frontend Development | Done | Web chat page (coordinator, customer); mobile chat rooms and chat room (driver, mechanic) |
| KAN-341 | Real-time Messaging Backend | Done | Messages, seen receipts, hub events `MessageReceived`, `MessagesSeen`, `RoomUpdated` |
| KAN-342 | Order Room & Role-based Integration | Done | Allowed pairs per DI-21; read-only rooms after completion; chat notifications |
| KAN-343 | Real-time, Permission & Load Testing | In Progress | Integration tests for REST, hub and database; load testing not started |
| KAN-344 | Code Review & Refactoring | To Do | — |
| KAN-345 | Documentation & Demonstration | To Do | — |

### Push Notifications (KAN-88)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-346 | Requirements & Notification Triggers | To Do | — |
| KAN-347 | Notification Architecture & Delivery Design | To Do | Design in `docs/design/notifications-module-plan.md` |
| KAN-348 | Notification UI & Preferences | Done | Web notification bell; mobile notification settings card and unread badge |
| KAN-349 | Push Delivery Backend Implementation | Done | Notifications module, Expo push delivery, receipt checker |
| KAN-350 | Event Integration & Delivery Handling | In Review | Trip and chat events send notifications through `INotificationSender` |
| KAN-351 | Delivery, Permissions & Failure Testing | In Progress | Integration tests for inbox, devices, preferences, push delivery |
| KAN-352 | Code Review & Refactoring | To Do | — |
| KAN-353 | Documentation & Demonstration | To Do | — |

### Contracts (KAN-395)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-395 | Driver, Proof of Delivery & Chat Contracts | Done | `Trips.Contracts` (trip events, `ITripProofOfDelivery`), `Notifications.Contracts` (`INotificationSender`) |

## Endpoints delivered

Every route needs a signed-in user. "Own" means the query is limited to the caller's records; anything else returns 404.

### Trips — driver side (`/api/trips`)

| Method | Route | Who can call it |
|---|---|---|
| GET | `/api/trips/driver/today` | Driver (own trips; 204 when there is none) |
| GET | `/api/trips/driver/upcoming` | Driver (own trips, paged) |
| GET | `/api/trips/driver/history` | Driver (own trips, paged) |
| GET | `/api/trips/driver/stats/week` | Driver (own trips) |
| GET | `/api/trips/driver/profile` | Driver (own profile) |
| GET | `/api/trips/driver/{tripNumber}` | Driver (own trip) |
| POST | `/api/trips/{tripNumber}/start` | Driver (own trip) |
| POST | `/api/trips/{tripNumber}/pickup` | Driver (own trip) |
| POST | `/api/trips/{tripNumber}/complete` | Driver (own trip; needs a proof of delivery) |

### Proof of delivery (`/api/trips`)

| Method | Route | Who can call it |
|---|---|---|
| POST | `/api/trips/{tripNumber}/proof-of-delivery` | Driver of the trip (multipart) |
| GET | `/api/trips/{tripNumber}/proof-of-delivery` | Driver of the trip, coordinator |
| GET | `/api/trips/{tripNumber}/proof-of-delivery/photos/{photoId}` | Driver of the trip, coordinator |

### Chat (`/api/chat`)

| Method | Route | Who can call it |
|---|---|---|
| GET | `/api/chat/rooms` | Coordinator, customer, driver, mechanic (own rooms) |
| GET | `/api/chat/rooms/{orderNumber}` | Room members |
| GET | `/api/chat/rooms/{orderNumber}/participants` | Room members |
| GET | `/api/chat/rooms/{orderNumber}/threads/{participantId}/messages` | Room members, allowed pairs only (DI-21) |
| POST | `/api/chat/rooms/{orderNumber}/threads/{participantId}/messages` | Room members, allowed pairs only; refused in read-only rooms |
| POST | `/api/chat/rooms/{orderNumber}/threads/{participantId}/seen` | Room members, allowed pairs only |
| WS | `/api/chat/hub` (SignalR) | Same roles as REST; token in the header or `?access_token=` |

### Notifications (`/api/notifications`)

| Method | Route | Who can call it |
|---|---|---|
| GET | `/api/notifications` | Any signed-in user (own notifications) |
| POST | `/api/notifications/read` | Any signed-in user (own notifications) |
| POST | `/api/notifications/devices` | Driver, mechanic |
| DELETE | `/api/notifications/devices/{id}` | Driver, mechanic (own devices) |
| GET | `/api/notifications/preferences` | Driver, mechanic |
| PUT | `/api/notifications/preferences` | Driver, mechanic |

### Draft endpoints (only with `Drafts:Enabled`, seeded accounts only)

| Method | Route | Purpose |
|---|---|---|
| POST | `/api/chat/dev/join` | Puts a seeded account on the sample rooms `ORD-DEV-1001` to `ORD-DEV-1003` |
| POST | `/api/chat/dev/rooms/{orderNumber}/status` | Changes a sample room's order and trip status |
| POST | `/api/notifications/dev/test` | Sends a sample notification to the caller |

## Screens connected to the real API

| App | Screen | Connected | Notes |
|---|---|---|---|
| Mobile (driver) | Driver home | Yes | Today, upcoming and weekly stats; the "Issues reported" tile still uses the vehicle-issues mock (DI-41) |
| Mobile (driver) | Trip details | Yes | |
| Mobile (driver) | Trip history | Yes | |
| Mobile (driver) | Start trip | **No** | Backend exists (KAN-310); the app still calls the mock |
| Mobile (driver) | Cargo picked up | **No** | Backend exists (KAN-310); the app still calls the mock |
| Mobile (driver) | Active trip — trip notes | **No** | No backend endpoint yet |
| Mobile (driver) | Proof of delivery | Yes | |
| Mobile (driver) | Complete trip | Yes | |
| Mobile (driver) | Profile | Yes | Licence number and address come from the DI-39 draft |
| Mobile (driver) | Renew licence | Yes | Request goes to Auth; the licence photo is not uploaded yet (Documents) |
| Mobile (driver) | Report vehicle issue | **No** | Mock only; no Maintenance API yet |
| Mobile (driver, mechanic) | Chat rooms, chat room | Yes | REST + SignalR |
| Mobile (driver, mechanic) | Notification settings, unread badge, push registration | Yes | |
| Web (coordinator, customer) | Chat page | Yes | REST + SignalR |
| Web (coordinator, customer) | Notification bell | Yes | |

## Running on drafts

Drafts run only when `Drafts:Enabled` is true (on in `appsettings.Development.json`, off by default, set on the demo
host with `Drafts__Enabled=true`). Sample values are labelled `SAMPLE` and are shown only to the seeded test accounts
(`…@fleetsync.local`) and their sample trips (`ORD-SAMPLE-*`). With the setting off, the API returns null fields or
503 instead. The API logs one warning at startup listing the active drafts.

| Draft | Stands in for | Waiting for | Class to replace |
|---|---|---|---|
| Driver licence number and address | Driver-profile data not in `IStaffDirectory` | Driver & Vehicle Availability contract, KAN-301 (Thamod), or new Auth fields (Prasad) — DI-39 | `Trips/Infrastructure/Drafts/DraftDriverTripSources.cs` → `DraftDriverProfileDetails` |
| Customer contact and place names on a trip | Order details a trip does not copy | Orders.Contracts lookup from the trip ↔ order integration, KAN-294 (Thamod) — DI-40 | `Trips/Infrastructure/Drafts/DraftDriverTripSources.cs` → `DraftTripOrderDetails` |
| Proof-of-delivery photo storage | File storage | Documents contract, M10 (Aravindi) — DI-44 | `Trips/Infrastructure/Drafts/DraftTripEvidenceStore.cs` → `DraftTripEvidenceStore` (photos go to `Drafts:EvidencePath`) |
| Sample trips skip the Orders status change | Real orders behind the seeded trips | Dev seeder using real orders, KAN-294 (Thamod) — DI-42 | `Trips/Application/DriverTrips/DriverTripSteps.cs` → `MoveOrderAsync` (remove the sample check) |
| Chat room participants | Order, trip and account data for rooms | Orders, Trips and Auth contracts for participants | `Chat/Infrastructure/Participants/InMemoryChatParticipantResolver.cs` (registered in `ChatModule`); the sample rooms in `Chat/Endpoints/DevEndpoints.cs` go with it |
| Test notification | Events from modules that do not send yet | Trips, Orders and Maintenance events | `Notifications/Endpoints/DevEndpoints.cs` (remove when real events cover the inbox) |

Paths are under `apps/api/src/Modules/`.

## Dependencies and blockers

| Waiting on | For | Blocks |
|---|---|---|
| Thamod Idusara | Driver-profile contract (KAN-301) | Real licence number and address on the driver profile (DI-39) |
| Thamod Idusara | Trip ↔ order integration and Orders.Contracts lookup (KAN-294) | Real customer contact and place names (DI-40); seeder using real orders (DI-42); chat participants from real orders |
| Aravindi | Documents contract (M10) | Real photo storage for proof of delivery (DI-44) and pickup photos (DI-43); KAN-318 Documents integration; licence photo upload |
| Aravindi | Maintenance vehicle-issue API and issue count (KAN-326) | Report vehicle issue screen; "Issues reported" counts (DI-41) |
| Prasad | Seeding the shared test accounts on Supabase | Signing in to the shared dev database and the hosted demo |
| Team | Agreement on `Drafts:Enabled` (a setting used by three modules) | Recording it as an ADR or design-issue row |
| Team | VM configuration: `Drafts__Enabled`, `Drafts__EvidencePath`, evidence volume | Drafts on the hosted demo |

## Known limitations

- Start trip, cargo picked up and trip notes on mobile still use mocks; the start and pickup endpoints exist, the notes endpoint does not.
- Pickup photos are ignored by `POST /pickup` until Documents offers storage (DI-43).
- Chat rooms live in memory: they are lost on an API restart, and seeded accounts must join again.
- Push delivery is off in Development (`Push:Enabled` false); it needs a real device with Expo push.
- The 2,000 km odometer jump limit (`Trips:MaxOdometerJumpKm`) still needs team confirmation (DI-43).
- Load testing for chat (KAN-343) has not started.

## Next steps

1. Connect start trip and cargo picked up on mobile to the KAN-310 endpoints; build the trip notes endpoint.
2. Finish testing: KAN-311, KAN-319, KAN-343 (including load testing), KAN-351.
3. Get KAN-309 and KAN-350 through review; then the code review tickets KAN-312, KAN-320, KAN-344, KAN-352.
4. Write up requirements and design: KAN-306, KAN-307, KAN-314, KAN-338, KAN-346, KAN-347.
5. Documentation and demonstrations: KAN-313, KAN-321, KAN-345, KAN-353.
6. Replace each draft as its contract is merged (see "Running on drafts"), then turn `Drafts:Enabled` off on the demo host.
