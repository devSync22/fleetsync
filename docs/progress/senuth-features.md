# Progress: Senuth Dintharu (Welihena) — driver, proof of delivery, chat and notifications

**Last updated:** 19 Dec 2026

Describes the code on `main` up to `41375d6` (#75). Jira statuses are as of the date above.

## At a glance

| Feature | Jira | Done | In Progress | To Do |
|---|---|---|---|---|
| Driver Dashboard | KAN-86 | KAN-306, 307, 308, 309, 310 | KAN-311 | KAN-312, 313 |
| Proof of Delivery | KAN-89 | KAN-314, 315, 316, 317 | KAN-318, 319 | KAN-320, 321 |
| Real-time Chat | KAN-87 | KAN-338, 339, 340, 341, 342 | KAN-343 | KAN-344, 345 |
| Push Notifications | KAN-88 | KAN-346, 347, 348, 349, 350 | KAN-351 | KAN-352, 353 |
| Contracts | KAN-395 | KAN-395 | — | — |

What is left: testing (KAN-311, 319, 343, 351), the Documents part of KAN-318, then code review and
documentation/demo tickets for each feature.

## Status by feature

### Driver Dashboard (KAN-86)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-306 | Requirements & Driver Journey | Done | `docs/design/trips-driver-module-plan.md` → Requirements / Driver journey (#75) |
| KAN-307 | Mobile UI & Interaction Design | Done | Driver frames in `docs/design/figma-screens.md`; screens built in KAN-308 |
| KAN-308 | Mobile Frontend Development | Done | Home, trip details, start, cargo picked up, active trip, history, profile, renew licence, change password, report issue (mock, DI-41) |
| KAN-309 | Driver Dashboard Backend APIs | Done | `GET /api/trips/driver/*` (with the DI-39 / DI-40 drafts) |
| KAN-310 | Trip Status & Odometer Integration | Done | Start, pickup (with photos), notes, complete; odometer readings through Fleet.Contracts |
| KAN-311 | Functional, Mobile & Access Testing | In Progress | API integration tests (driver only, own trips only); mobile Jest tests |
| KAN-312 | Code Review & Refactoring | To Do | — |
| KAN-313 | Documentation & Demonstration | To Do | Demo script below |

### Proof of Delivery (KAN-89)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-314 | Requirements & Delivery Evidence Rules | Done | `docs/design/trips-driver-module-plan.md` → Requirements / Delivery evidence rules (#75) |
| KAN-315 | Data Model & API Contracts | Done | `trips.ProofsOfDelivery`, `trips.ProofOfDeliveryPhotos` |
| KAN-316 | Driver Proof of Delivery UI | Done | Proof of delivery and complete trip screens |
| KAN-317 | Backend Evidence Capture & Validation | Done | Multipart submit, photo type (by content) and size checks, signature validation, evidence store (DI-44 draft) |
| KAN-318 | Trip Completion & Document Integration | In Progress | `complete` requires a proof of delivery (done); Documents integration waits for M10 |
| KAN-319 | Functional, Security & Integration Testing | In Progress | Integration tests for submit, read access, 503 without storage |
| KAN-320 | Code Review & Refactoring | To Do | — |
| KAN-321 | Documentation & Demonstration | To Do | Demo script below |

### Real-time Chat (KAN-87)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-338 | Requirements & Conversation Flow | Done | `docs/design/chat-module-plan.md` |
| KAN-339 | Chat Architecture & API Contracts | Done | Chat module, schema `chat`, REST + SignalR hub |
| KAN-340 | Chat Frontend Development | Done | Web chat (coordinator, customer); mobile chat (driver, mechanic) |
| KAN-341 | Real-time Messaging Backend | Done | Messages, seen receipts, hub events `MessageReceived`, `MessagesSeen`, `RoomUpdated` |
| KAN-342 | Order Room & Role-based Integration | Done | Rooms for real orders from trip events (DI-45 copy); allowed pairs (DI-21); read-only after completion |
| KAN-343 | Real-time, Permission & Load Testing | In Progress | Integration tests for REST, hub and database; load testing not started |
| KAN-344 | Code Review & Refactoring | To Do | — |
| KAN-345 | Documentation & Demonstration | To Do | Demo script below |

### Push Notifications (KAN-88)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-346 | Requirements & Notification Triggers | Done | `docs/design/notifications-module-plan.md` → Requirements and triggers (#75) |
| KAN-347 | Notification Architecture & Delivery Design | Done | `docs/design/notifications-module-plan.md` §1–§6 |
| KAN-348 | Notification UI & Preferences | Done | Web bell; mobile settings card, unread badge, tap handling |
| KAN-349 | Push Delivery Backend Implementation | Done | Notifications module, Expo push queue and worker, receipt checker |
| KAN-350 | Event Integration & Delivery Handling | Done | Trips and Chat send through `INotificationSender` |
| KAN-351 | Delivery, Permissions & Failure Testing | In Progress | Integration tests for inbox, devices, preferences, push; real-device push still to test |
| KAN-352 | Code Review & Refactoring | To Do | — |
| KAN-353 | Documentation & Demonstration | To Do | Demo script below |

### Contracts (KAN-395)

| Ticket | Title | Status | In the code |
|---|---|---|---|
| KAN-395 | Driver, Proof of Delivery & Chat Contracts | Done | API plans in `docs/design/`; `Trips.Contracts`, `Notifications.Contracts` |

## Pull requests

All merged into `main` unless marked.

**Driver Dashboard (KAN-86)**
- #16 Mobile app foundation and driver/mechanic sign-in
- #17 KAN-308 Driver Home and Trip details
- #19 KAN-308 Driver trip flow from start to completion
- #22 KAN-308 Driver trip history and report vehicle issue
- #23 KAN-308 Driver profile, licence renewal and change password
- #52 KAN-309 Driver dashboard backend APIs + mobile integration
- #54 KAN-310 Driver trip steps with odometer readings
- #64 KAN-310 Connect Start trip and Cargo pickup to the API
- #65 KAN-310 Trip notes and pickup loading photos (API + mobile)
- #71 KAN-310 Step errors no longer overwrite the problem status

**Proof of Delivery (KAN-89)**
- #18 KAN-316 Driver proof of delivery (mobile)
- #56 KAN-315/317/318 Proof of delivery (API + mobile)

**Real-time Chat (KAN-87)**
- #14 KAN-340 Web chat for coordinators and customers
- #20 KAN-340 Mobile chat for drivers and mechanics
- #38 KAN-341 Chat REST API (rooms, threads, messages, seen)
- #43 KAN-341 Real-time chat with SignalR
- #72 KAN-342 Chat rooms for real orders (API + apps)
- KAN-342 Chat rooms read from the Orders and Trips contracts; `chat."ChatRooms"` dropped (DI-45)

**Push Notifications (KAN-88)**
- #13 KAN-348 Web notification panel for all four roles
- #21 KAN-348 Mobile notifications for drivers and mechanics
- #36 KAN-349 Notifications module
- #37 KAN-349 In-app notification sender and dev test endpoint
- #44 KAN-349 Notifications endpoints and Expo push delivery
- #49 KAN-350 Chat notifications, RoomUpdated and push receipts
- #74 Sample chat notification names a real room

**Chat and notifications together**
- #48 Replace chat and notification mocks with the real backend
- #57 Supabase runbook: Notifications and Chat migrations

**Tests**
- #15 KAN-343 / KAN-351 Web tests for chat and notifications
- #24 KAN-311 / 319 / 343 / 351 Mobile app tests

**Contracts and docs (KAN-395)**
- #34 KAN-395 API contracts for driver trips, proof of delivery, chat and notifications
- #75 KAN-306 / 314 / 346 Driver journey, delivery evidence rules and notification triggers
- #51 Azure VM hosting runbook
- #58 `Drafts:Enabled` for the hosted demo + progress page
- #50 Remove stray root tsconfig.json

## Endpoints delivered

Every route needs a signed-in user. "Own" means the query only returns the caller's records; anything else is 404.

### Trips — driver (`/api/trips`)

| Method | Route | Who can call it |
|---|---|---|
| GET | `/api/trips/driver/today` | Driver (own; 204 when none) |
| GET | `/api/trips/driver/upcoming` | Driver (own, paged) |
| GET | `/api/trips/driver/history` | Driver (own, paged) |
| GET | `/api/trips/driver/stats/week` | Driver (own) |
| GET | `/api/trips/driver/profile` | Driver (own) |
| GET | `/api/trips/driver/{tripNumber}` | Driver (own) |
| POST | `/api/trips/{tripNumber}/start` | Driver (own) |
| POST | `/api/trips/{tripNumber}/pickup` | Driver (own; multipart, 0–3 photos) |
| POST | `/api/trips/{tripNumber}/notes` | Driver (own; while in progress) |
| POST | `/api/trips/{tripNumber}/complete` | Driver (own; needs a proof of delivery) |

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
| WS | `/api/chat/hub` (SignalR, server → client only) | Same four roles; token in the header or `?access_token=` |

### Notifications (`/api/notifications`)

| Method | Route | Who can call it |
|---|---|---|
| GET | `/api/notifications` | Any signed-in user (own) |
| POST | `/api/notifications/read` | Any signed-in user (own) |
| POST | `/api/notifications/devices` | Driver, mechanic |
| DELETE | `/api/notifications/devices/{id}` | Driver, mechanic (own) |
| GET | `/api/notifications/preferences` | Driver, mechanic |
| PUT | `/api/notifications/preferences` | Driver, mechanic |
| POST | `/api/notifications/dev/test` | Draft: only with `Drafts:Enabled`, seeded `…@fleetsync.local` accounts only |

## Screens on the real API

| App | Screen | Real API | Notes |
|---|---|---|---|
| Mobile (driver) | Home | Yes | Today, upcoming, weekly stats; the "Issues reported" count is still a mock (DI-41) |
| Mobile (driver) | Trip details, trip history | Yes | |
| Mobile (driver) | Start trip | Yes | |
| Mobile (driver) | Cargo picked up (with photos) | Yes | |
| Mobile (driver) | Active trip — trip notes | Yes | |
| Mobile (driver) | Proof of delivery, complete trip | Yes | |
| Mobile (driver) | Profile, renew licence | Yes | Licence number and address are DI-39 drafts; renewal goes to Auth, no licence photo upload yet |
| Mobile (driver) | Report vehicle issue | **No** | Mock; no Maintenance API yet (DI-41) |
| Mobile (driver, mechanic) | Chat rooms, chat room | Yes | REST + SignalR |
| Mobile (driver, mechanic) | Notification settings, unread badge, push registration | Yes | |
| Web (coordinator, customer) | Chat page (`/coordinator/chat`, `/customer/chat`) | Yes | REST + SignalR |
| Web (all roles) | Notification bell | Yes | Reloads when opened and every minute |

## Running on drafts

Drafts run only when `Drafts:Enabled` is true (on in `appsettings.Development.json`; `Drafts__Enabled=true` on the
demo host). Sample values are labelled `SAMPLE` and shown only to the seeded `…@fleetsync.local` accounts and their
sample trips (`ORD-SAMPLE-*`). With the setting off, the API returns null fields or 503.

| Draft | Stands in for | Replaced by |
|---|---|---|
| Evidence photo storage (DI-44) | Documents storage for proof-of-delivery photos; files go to `Drafts:EvidencePath` | Documents contract (Aravindi, M10) |
| Pickup photos (DI-43) | Same evidence store, references in `trips.TripPickupPhotos` | Documents contract (Aravindi, M10) |
| Driver licence number, address (DI-39) | Driver-profile data not in `IStaffDirectory` | KAN-301 contract (Thamod) or Auth fields (Prasad) |
| Customer contact, place names on a trip (DI-40) | Order details a trip doesn't copy | Orders.Contracts lookup (Thamod) |
| Test notification | Events from modules that don't send yet | Real events from Orders, Maintenance, Payments |

## Waiting on teammates

| Waiting on | For | Blocks |
|---|---|---|
| Thamod — Trips.Contracts | A vehicle id on `ChatTrip` (`ITripsForChat`) | "Driver · <plate>" in chat (DI-45 follow-up) |
| Thamod — Orders.Contracts | Orders a coordinator reviewed | Pre-trip rooms in a coordinator's chat list (DI-45 follow-up) |
| Aravindi — Documents (M10) | File storage contract | Moving POD and pickup photos off the draft store (DI-43, DI-44); KAN-318 Documents part; licence photo upload |
| Aravindi — Maintenance (KAN-326) | Vehicle issue API and issue count | Report vehicle issue screen and "Issues reported" count (DI-41) |
| Team decision | The 2,000 km odometer jump limit (`Trips:MaxOdometerJumpKm`, DI-43) | Confirming or changing the typo guard |
| KAN-351 (me, with team Expo/Firebase access) | `eas init` (Expo project id in `app.json`) and FCM credentials | Real push to a phone: without a project id the app gets no push token, so pushes are skipped |

## Known limitations

- **Paging:** mobile trip lists load the first 100 trips; web and mobile chat load the latest 100 rooms and 100
  messages per thread (no "load earlier" yet); the web bell shows the latest 50 notifications.
- **Sample trips** (`ORD-SAMPLE-*`) have no real order, so they get no chat room.
- **Driver detail in chat** is "Driver", not "Driver · <plate>": `ITripsForChat` has no vehicle yet (DI-45).
- **A coordinator's chat list** shows an order only once it has a trip; before that the room opens by number (DI-45).
- **Web chat** shows a read-only room only when a send is refused (`chat.room_closed`); mobile shows it up front.
- **Chat send rate limit** (30 per minute, plan §4) is not built.
- **Customer emails** (trip assigned, cancelled, completion) are requested but only logged until Email Management (KAN-92).
- **Customer view of proof of delivery** is not built yet (customer side).
- **Push** is off in Development (`Push:Enabled` false); queued pushes and unchecked receipts are lost on an API restart.
- **Load testing** for chat (KAN-343) has not started.

## End-to-end tests

Run against the local `fleetsync_dev` database only (never Supabase), with the seeded `…@fleetsync.local` accounts.

### Web results (Playwright, `apps/web/e2e`)

19 Dec 2026: **9 of 9 passed** (about 26 s), and 36 of 36 over four repeats, no retries. The tests run one at a time
(`workers: 1`): they share the four dev accounts, so in parallel they changed each other's unread counts.

| Test | Result |
|---|---|
| Coordinator opens an order room from the list, sends a message; it is still there after a reload | ✓ |
| Customer sends to the coordinator; it arrives live in the coordinator's open page | ✓ |
| A completed trip's room shows Completed and keeps its history | ✓ |
| A new chat message raises the coordinator's bell count; opening it marks it read | ✓ |
| Wrong password shows "Incorrect email or password" | ✓ |
| A signed-out visitor is sent to sign in | ✓ |
| A customer opening a coordinator page is sent back to `/customer` | ✓ |
| Sending in a read-only room shows the server's reason | ✓ |
| With the API down, sign-in shows "Can't reach FleetSync" instead of a blank page | ✓ |

### Mobile results (Maestro, `apps/mobile/e2e`)

19 Dec 2026: **6 of 6 passed in one run** on the Android emulator (Pixel 7, Android 15, Expo Go 58), against the local API.

| Test | Result |
|---|---|
| Happy path: sign in, profile, today's trip, start (valid odometer), pickup with a gallery photo, note, chat to the coordinator, proof of delivery with signature, complete, trip in history | ✓ |
| Wrong password shows "Incorrect email or password" | ✓ |
| Odometer below the vehicle's last reading shows the server's message | ✓ |
| Completing before the proof of delivery is blocked | ✓ |
| A chat message sent offline shows "Not sent · Tap to retry" and sends on retry | ✓ |
| A notification switch that fails to save reverts and shows "Not saved" | ✓ |

Found by the device runs:

| Issue | Status |
|---|---|
| Every proof-of-delivery signature from a phone was rejected: the app sent the pad size as a fraction (e.g. 331.43) and the API reads whole numbers | Fixed in `podApi.ts`, with a Jest test |
| "Received by" on the proof of delivery starts filled with the text "Not available yet" when the trip has no receiver contact | Open |
| `POST /api/auth/login` with no email returns 500 instead of a validation error (`FieldRules.Email`, Auth) | Open, for the Auth owner |

### How to run E2E tests

Both suites need the API running against local `fleetsync_dev` (Docker Postgres, all migrations applied), with the
dev-account password in `E2E_PASSWORD` (from `dotnet user-secrets list`, `Auth:DevTestAccounts:Password`). Before
signing anyone in, each suite checks that the API reads the local database and stops if it does not.

Start the API (port 5216 here, so it never clashes with an API on 5215 pointed elsewhere):

```
cd apps/api/src/FleetSync.Api
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://0.0.0.0:5216 Drafts__Enabled=true \
  Auth__RateLimiting__PermitLimit=10000 dotnet run --no-launch-profile
```

Web (Playwright starts the Vite dev server itself):

```
cd apps/web
API_PROXY_TARGET=http://localhost:5216 E2E_PASSWORD=… npm run test:e2e
```

Mobile (Maestro, Android emulator with Expo Go installed; `~/.maestro/bin` and `~/Android/Sdk/platform-tools` on `PATH`):

```
cd apps/mobile
E2E_API_URL=http://localhost:5216 E2E_PASSWORD=… npm run test:e2e            # all flows
E2E_API_URL=http://localhost:5216 E2E_PASSWORD=… npm run test:e2e -- wrong-password   # one flow
```

The runner creates its own vehicle and trips, pauses the driver's other in-progress trip for the run, and removes or
restores everything at the end. It starts Metro with `--no-dev`, because a development bundle lets `.env.local`
override the API address. Screenshots of a failed step are under `~/.maestro/tests/`.

### Postman API tests

`tests/postman` holds a Postman collection for the driver dashboard, trip steps, proof of delivery, chat and
notifications. 25 Dec 2026: **98 of 98 checks passed** (55 requests, about 5 s) against local `fleetsync_dev`.

Each run makes its own paid order and trip through the API, including a simulated PayHere result, so the API needs a
PayHere merchant id and secret. Use any made-up secret, the same one for the API and the tests (`local-test` below):

```
cd apps/api/src/FleetSync.Api
ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5216 Drafts__Enabled=true \
  Auth__RateLimiting__PermitLimit=10000 Payments__PayHere__MerchantId=1000000 \
  Payments__PayHere__MerchantSecret=local-test dotnet run --no-launch-profile
```

**With Newman** (from the repo root, after `npm install`; needs a Linux or macOS shell):

```
API_PROXY_TARGET=http://localhost:5216 E2E_PASSWORD=… E2E_PAYHERE_SECRET=local-test npm run test:postman
```

It first checks that the API reads the local database, like the Playwright suite. The HTML report is
`tests/postman/TestResults/report.html` (gitignored; request and response bodies are left out, so it holds no password).

**In the Postman desktop app:**

1. Import `FleetSync-Senuth.postman_collection.json` and `local.postman_environment.json`, then select the
   **FleetSync local** environment.
2. In the environment, set `baseUrl` to `http://localhost:5216`, and fill in `password` and `payHereSecret` as local
   (current) values only. Never export or commit them.
3. In Settings → General, set the working directory to `tests/postman`, so the upload requests find their photos.
4. Run the whole collection in order: later requests use what earlier ones saved.

Good to know:

- Every request is refused unless `baseUrl` is localhost. Postman can't see which database that API uses, so check it is
  `fleetsync_dev` yourself; only the npm script checks it for you.
- Completed trips and orders can't be deleted through the API, so each run leaves one of each, adds 13 km to a
  vehicle and marks driver@'s notifications read.
- 401 and 403 role errors have no `errorCode` (they come from the sign-in check, not a module), so those tests check
  the status and title instead.

### Audit findings (19 Dec 2026)

A read-only review of the auth, chat, notifications and driver-trip code, plus CI. Most of it holds up well:
transactions, idempotent retries, customer scoping and file storage are done carefully. These are the issues found.

| # | Severity | Issue | Where | Fix | Status |
|---|---|---|---|---|---|
| 1 | Must fix | Two browser tabs refreshing at the same moment look like token theft, so the server ends every session from that sign-in | `SessionService.RefreshAsync` (Auth) | Skip the family revoke when the token was replaced in the last ~30 s; add an integration test | Open |
| 2 | Must fix | The mobile app signs the driver out, and deletes "Keep me signed in", on any refresh failure, including a lost signal | `apps/mobile/src/contexts/AuthContext.tsx` | Sign out only when the refresh answers 401; add a Jest test. The web has the same pattern, milder (a reload recovers) | Open |
| 3 | Should fix | CI never runs the web (Vitest) or mobile (Jest) unit tests | `.github/workflows/ci.yml` | Add `npm test` for both workspaces | Open |
| 4 | Should fix | The login/refresh rate limit (10 a minute) is per connection IP with no forwarded headers, so users behind one proxy or campus Wi-Fi share it | `AuthModule.AddRateLimits`, `SessionEndpoints` | `UseForwardedHeaders` in the host; take refresh off the public limit or raise it | Open |
| 5 | Should fix | The web chat ignores the room's `isReadOnly`, so you can type in a closed room and only learn on send (mobile already closes the composer) | `apps/web/src/features/chat` | Read `isReadOnly`; disable the composer and show the reason | Open |

Smaller items: a first-time concurrent `PUT /notifications/preferences` can return 500; re-registering a push token
moves it without proof of ownership; `POST /notifications/read` does not cap the number of ids.

Not reviewed: Reports, Orders pricing, Fleet, Auth registration and password reset, most web pages outside chat and
notifications, the mechanic app, and the migrations.

## Demo script (10 minutes)

Accounts: `driver@`, `coordinator@`, `customer@`, `mechanic@fleetsync.local` (passwords from the team, not written here).

**Why the demo uses a new trip:** seeded driver trips are samples without a real order, so they get no chat room.
Creating the trip on the web fires `TripAssigned`, which builds the room with coordinator, driver, mechanic and customer.

### Setup (before the reviewer arrives)

```bash
# 1. API (from the repo root; Development loads user secrets and the seeders)
dotnet run --project apps/api/src/FleetSync.Api          # http://localhost:5215, Scalar at /scalar

# 2. Web (second terminal)
npm install && npm run dev:web                            # Vite proxies /api to the API

# 3. Mobile on the Android emulator (third terminal; start the emulator first)
#    apps/mobile/.env.local: EXPO_PUBLIC_API_BASE_URL=http://10.0.2.2:5215/api
cd apps/mobile && npx expo start --android
#    or, from the repo root:
npm run dev:mobile
```

Then on the web as **coordinator@**: Trips → Create trip → choose an order placed by **customer@** → set the window
early today (for example 06:00–07:30) → assign **driver@**, a vehicle other than the sample trip's, and **mechanic@**.
The early window matters: driver@ already has a seeded 09:30 sample trip today, Home shows the earliest one, and the
1-hour turnaround buffer would refuse an overlapping window. Sign in on the emulator as **driver@**, and in a second
browser window as **customer@**.

### Walkthrough

1. **Driver profile** (mobile, driver@). *Say:* "Account and licence come from Auth; licence number and address are
   labelled samples until the driver-profile contract exists (DI-39)."
2. **Today's trip** on Home → open it. *Say:* "Only trips assigned to this driver are visible; any other trip number
   returns 404, so trips can't be probed."
3. **Start trip** with an odometer reading. Try one below the vehicle's last reading first. *Say:* "The server refuses
   readings that go backwards or jump more than 2,000 km; the reading is stored on the vehicle in Fleet."
4. **Cargo picked up** with one photo. *Say:* "Photos are checked by content, not file name, max 5 MB. From now on the
   coordinator can no longer cancel (DI-06)." Show the coordinator's bell: "Cargo picked up" arrived.
5. **Add a note** on the active trip. *Say:* "Notes are never edited; a correction is a new note."
6. **Chat with the coordinator** (mobile chat tab ↔ web `/coordinator/chat`). Send from both sides. *Say:* "SignalR
   pushes the message live; the 'seen' tick updates when the other side opens the thread. A driver can message the
   coordinator and mechanic, never the customer (DI-21)."
7. **Proof of delivery**: recipient name, condition, signature, photo. *Say:* "One per trip, only after pickup; the
   signature is stored as strokes, not an image, so no file can carry script."
8. **Complete trip** with the ending odometer. *Say:* "Completion is refused without a proof of delivery; the order
   moves to completed in the same transaction."
9. **Coordinator on the web**: open the bell (Started, Picked up, Delivered, Completed), then try to send in the
   room. *Say:* "The room is now read-only; history stays, sending is refused."
10. **Customer** (`/customer/chat`, customer@): the room for the order, coordinator thread only. *Say:* "Customers only
    see their own orders and can only message the coordinator."

### If something fails

- **API errors or hangs:** stop it and run `dotnet run` again; the apps reconnect, and the chat hub reloads rooms on reconnect.
- **Shared Supabase database slow or unavailable:** switch to the local database: `docker compose up -d`, set the
  `ConnectionStrings:FleetSyncDatabase` user secret to the local `fleetsync_dev` connection string
  (`docs/runbooks/local-database.md`), apply migrations (`docs/runbooks/database-migrations.md`), restart the API; the
  seeders recreate the test accounts and data, then create the demo trip again.
- **No chat room on the phone:** the trip was not created on the web (sample trips have no room); create one as above.
- **Mobile can't reach the API:** check `EXPO_PUBLIC_API_BASE_URL` uses `10.0.2.2` on the emulator, then restart Expo
  with `-c` to clear the cache.
