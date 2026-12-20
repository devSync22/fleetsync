# Chat module — API contract and plan

Status: **Draft for team review** · Author: Welihena (Chat owner) · KAN-395 · 2026-12-04

Order-scoped chat between the people on an order: coordinator, customer, driver and mechanic. It serves the chat
screens that already run on mock data: `apps/web/src/features/chat` (coordinator, customer) and
`apps/mobile/src/features/chat` (driver, mechanic). Chat is in scope by team decision (DI-21).

The request and response records are in
`apps/api/src/Modules/Chat/FleetSync.Modules.Chat/Application/` (contracts only — no endpoints, database or hub yet).

## 1. Module layout

```
apps/api/src/Modules/Chat/FleetSync.Modules.Chat/
├── Domain/            ChatConversation, ChatParticipant, ChatMessage, enums, the pair rules
├── Application/
│   ├── Rooms/         room list, one room, participants
│   ├── Messages/      thread history, send, mark seen
│   └── Realtime/      hub event payloads
├── Infrastructure/    ChatDbContext (schema "chat"), migrations
├── Endpoints/         Minimal API routes under /api/chat, SignalR hub at /api/chat/hub
└── ChatModule.cs      AddChatModule() / MapChatEndpoints()
```

Schema **`chat`** (not Supabase-reserved). Tables PascalCase. Error codes `chat.*`.

## 2. Rooms and threads (DI-33)

- **A room is an order.** One room per order, addressed by the order number (`ORD-1053`). The room itself is not
  stored: it is the set of the signed-in user's conversations about that order.
- **A thread is 1-to-1.** Inside a room each user has a separate thread with each person they may message. A thread
  is one CHAT_CONVERSATION *About* the order that stores its two users as columns, sorted (`UserLowId`, `UserHighId`),
  with a unique index on (order, low, high): one thread per pair per order, even if both send their first message at
  once (DI-37, replacing CHAT_PARTICIPANT). It is created on the first message.
- Nobody sees threads they are not in. A coordinator does not see the driver ↔ mechanic thread.

### Who is in an order's room

| Member | Comes from | When |
|---|---|---|
| Customer | the order's `CustomerUserId` | From when the order is placed |
| Coordinator | the order's `ReviewedByUserId` | Once a coordinator has reviewed the order |
| Driver, mechanic | the trip's current assignment | Once a trip exists and they are assigned |

**Read contracts now available (DI-45, issue #73):** `IOrdersForChat` (`FindAsync`, `ListForCustomerAsync`: customer,
company, `ReviewedByUserId`, pickup and destination city, status), `ITripsForChat` (`FindByOrderAsync`,
`ListForUserAsync`: trip, status, coordinator, current driver and mechanic) and `OrderStatusChanged` (Orders.Contracts,
for changes without a trip: placed, quoted, accepted, declined, expired). The room's coordinator is the order's
`ReviewedByUserId` until a trip exists, then the trip's coordinator (the latest assignment's). Switching Chat to them and
dropping the copy below is the next Chat step.

**Where rooms come from today (DI-45, KAN-342):** no Orders or Trips contract can be asked who is on an order, so Chat
keeps its own `chat."ChatRooms"` row per order. Trip events fill it (`TripAssigned`, `TripUpdated`: coordinator, driver,
mechanic, trip `assigned`; `TripStarted`, `CargoPickedUp`, `TripDelivered`: `in-progress`; `TripCompleted`: `completed`;
`TripCancelled`: `cancelled`), with the customer, company and order status read from `IOrdersForTrips.GetOrderFactsAsync`
and names and phones from `IStaffDirectory.FindUsersAsync`. So a room exists from the trip's first event, not from order
placement; a trip assigned before Chat listened gets its room at its next step, without a coordinator until it is
reassigned. The room's `route` is empty and the driver's `detail` is just "Driver" until a contract gives the cities and
plate. Mechanics are included: the trip events carry them.

**Before a coordinator is assigned** the room is listed for the customer but has no participants, and sending returns
`chat.no_coordinator` (409) — to confirm with Thamod. If a driver or mechanic is reassigned, the person removed loses
access to the room (404); their messages stay for the others.

### Who may message whom (DI-21, enforced on the server)

| Sender | May message |
|---|---|
| Coordinator | customer, driver, mechanic |
| Customer | coordinator only |
| Driver | coordinator, mechanic |
| Mechanic | coordinator, driver |

### Read-only rooms

A room becomes read-only when the order is `completed`, `cancelled`, `declined` or `quotation-expired` (Orders plan
§3), or its trip is `completed` or `cancelled`. History stays readable; sending returns `chat.room_closed` (409).

## 3. Messages

| Field | Notes |
|---|---|
| `kind` | `text` (a person wrote it) or `event` (a trip event shown as a centred notice, e.g. "Issue reported 10:15 · Tyres"; `senderId` is null) |
| `text` | Trimmed, 1–1,000 characters, plain text. Clients render it as text, never as HTML |
| `status` | `sent` or `seen` (set when the recipient opens the thread). Stored as one `SeenAt` time per message: a thread has two people, so each message has one recipient (DI-37). `sending` and `failed` are client-only states |
| `clientMessageId` | GUID made by the client. Sending the same one again returns the stored message instead of a duplicate, so "Tap to retry" is safe |

Event messages are written by the Chat module when Trips or Maintenance publish an event (`TripStarted`,
`CargoPickedUp`, `TripDelivered`, `IssueReported`, …), into the staff threads of that order's room (not the
customer's).

## 4. Endpoints

All routes require one of the roles `coordinator`, `customer`, `driver`, `mechanic` (a shared "chat user" policy;
`owner` and `fleet-administrator` get 403). Membership is checked in the query: an order the user is not on returns
404 `chat.room_not_found`.

| Method | Route | Request | Response |
|---|---|---|---|
| GET | `/api/chat/rooms?search=&page=&pageSize=` | `search` matches order number, trip number, customer name, route | 200 `ChatRoomPage`, latest activity first |
| GET | `/api/chat/rooms/{orderNumber}` | — | 200 `ChatRoomResponse` (opening a room from a notification) |
| GET | `/api/chat/rooms/{orderNumber}/participants` | — | 200 `ChatParticipantResponse[]` — only people the user may message |
| GET | `/api/chat/rooms/{orderNumber}/threads/{participantId}/messages?before=&pageSize=` | `before` = a message id; older messages are loaded page by page | 200 `ChatMessagePage`, oldest first |
| POST | `/api/chat/rooms/{orderNumber}/threads/{participantId}/messages` | `SendChatMessageRequest { clientMessageId, text }` | 201 `ChatMessageResponse` (200 with the stored message when `clientMessageId` was already used) |
| POST | `/api/chat/rooms/{orderNumber}/threads/{participantId}/seen` | — | 204. Marks the participant's messages to the user as seen |

Rooms are real orders only. The development sample rooms (`POST /api/chat/dev/join`, `ORD-DEV-100x`) were removed with
the real participant resolver (KAN-342).

Lists: `pageSize` default 20, max 100. Sending is rate-limited per user (proposed 30 messages a minute).

### Response shapes

**ChatRoomResponse**

| Field | Type | Notes |
|---|---|---|
| `orderId`, `orderNumber` | GUID, string | `orderNumber` is the room id (the mobile `roomId`) |
| `tripId`, `tripNumber` | GUID?, string? | Null until a trip exists |
| `customerName` | string | Company, from the order |
| `route` | string | `"Colombo 10 → Negombo"` (pickup city → destination city) |
| `orderStatus` | string | Orders values (`pending-review`, `quoted`, …) |
| `tripStatus` | string? | Trips values (`assigned`, `in-progress`, …) |
| `isReadOnly` | bool | §2 |
| `unreadCount` | int | Across the user's threads in this room |
| `threadUnread` | object | Unread per thread, keyed by participant id |
| `lastMessage` | object? | `{ participantId, senderId, senderName, text, sentAt }` — latest in any of the user's threads |
| `participants` | array | `{ userId, name, role }` — the people the user may message (same set as `/participants`, without `detail` and `phone`), so clients don't load participants per room (KAN-350) |

**ChatParticipantResponse**: `{ userId, name, role, detail, phone? }`. `detail` is the line under the name
("Customer · Kandy Builders", "Driver · CP LF-2210", "Mechanic · MEC-009", "Coordinator"). `phone` is only sent to a
coordinator, for customers and drivers.

**ChatMessageResponse**: `{ id, clientMessageId?, orderNumber, threadId, senderId?, kind, text, sentAt, status }`.

**ChatMessagePage**: `{ items, hasMore }`.

## 5. Real-time (SignalR)

ADR-0003 rules out Supabase Realtime, so live updates use ASP.NET Core SignalR inside the API.

- **Hub:** `/api/chat/hub`. Sign-in with the same JWT; browsers can't set headers on WebSockets, so the token is
  accepted from the `access_token` query string **on this path only** (and never logged).
- Events are sent per user (the JWT `sub`), so every device of that user receives them.
- **The client sends nothing over the hub.** Sending and "seen" use the REST endpoints above. The hub only pushes.
- After a reconnect the client reloads the room list and the open thread; events are not replayed.

| Server → client event | Payload | Sent to |
|---|---|---|
| `MessageReceived` | `{ orderNumber, threadId, participantId, message: ChatMessageResponse }` — `participantId` is the *other* person from the receiver's point of view | Both people in the thread |
| `MessagesSeen` | `{ orderNumber, threadId, readerId, messageIds[], seenAt }` | The sender of those messages |
| `RoomUpdated` | `{ orderNumber, orderStatus, tripStatus?, isReadOnly }` — also sent when the room's members change; the client reloads participants | Everyone in the room |

A new message also creates a `chat-message` notification for the recipient (in-app + push, see the notifications
plan): title "New message from <sender>", body the text cut to 100 characters, data `orderNumber` + `participantId`
(the sender). Only for a newly stored message, never for a `clientMessageId` retry; a failure is logged and never fails
the send. The mobile app skips showing it while that thread is on screen.

`RoomUpdated` is sent after the room's status or members are saved: when a trip event (§7) changes the room. A person
taken off the trip (reassignment) gets it too; their reload then drops the room.

## 6. Errors

| `errorCode` | Status | When |
|---|---|---|
| `validation_failed` | 400 | Empty or too-long text, missing `clientMessageId` |
| `chat.room_not_found` | 404 | Unknown order, or the user is not on it |
| `chat.participant_not_allowed` | 403 | The person is not in the room, or the pair is not allowed (§2) |
| `chat.no_coordinator` | 409 | No coordinator has been assigned to the order yet |
| `chat.room_closed` | 409 | The room is read-only (§2) |
| *(none)* | 429 | Too many messages — the host rate limiter's plain 429, as in the Auth module |

## 7. Cross-module dependencies

| Need | From | Assumption |
|---|---|---|
| Order number, customer, `ReviewedByUserId`, pickup/destination city, order status | Orders — Thamod | An Orders contract lookup by order number and "orders for user"; an `OrderStatusChanged` event |
| Trip number, assignment (driver, mechanic), trip status | Trips — Thamod | A Trips contract lookup; trip events (trips-driver plan §7) |
| Names, roles, company, phone, staff numbers | Auth — Prasad | An Auth contract lookup by user ids |
| Shared role policies | Auth — Prasad | In the host (Orders plan §5) |
| Message notifications | Notifications — Welihena | `INotificationSender` (notifications plan §6) |
| Vehicle issue event messages | Maintenance — Arawindi | An `IssueReported` event |

## 8. Changes for the frontends (integration PR, not this one)

- Web: `orderId` → `orderNumber`; `unread` → `unreadCount`; `lastMessage.withId` → `participantId`; send and mark
  seen through REST instead of `hub.invoke`; listen to `MessageReceived`, `MessagesSeen`, `RoomUpdated`.
- Mobile: `roomId` = `orderNumber`; `tripStatus` uses the Trips values (DI-31); a generated `clientMessageId` GUID.

## 9. Tests (when implemented)

- Unit: the pair rules, read-only rule, text validation.
- Integration: 404 for a room the user is not on; 403 for a customer messaging a driver; 409 before a coordinator is
  assigned and after completion; duplicate `clientMessageId` returns the same message; 403 for `owner`.

## 10. Decisions needed

| # | Question | Who | Default if no answer |
|---|---|---|---|
| 1 | Room coordinator = the order's `ReviewedByUserId`; empty room and `chat.no_coordinator` until then (DI-33) | Thamod | As proposed |
| 2 | Can another contact of the same customer company see the order's room? | Thamod, Prasad | No — only the customer who placed it |
| 3 | Orders and Trips publish status-change events Chat can listen to | Thamod | Yes, in-process domain events |
| 4 | A shared policy for "any chat user" (coordinator, customer, driver, mechanic) | Prasad | Added with the other shared policies |

## 11. Follow-ups (not in part 1, KAN-341 / KAN-342)

Part 1 is the REST API with an in-memory participant resolver. Still to do:

| Follow-up | Why it waits |
|---|---|
| SignalR hub (`/api/chat/hub`, §5) | Part 2 |
| Rate limit on sending (30 messages a minute per user, §4) | Proposed only; added with the hub |
| Event messages from trip and issue events (§3) | Needs the Trips and Maintenance events |
| Read rooms from Orders/Trips contracts instead of the `ChatRooms` copy (§2, DI-45) | The contracts exist (issue #73); Chat still reads its copy until it switches |
| The shared "chat user" policy (§10 #4) | Owned by Auth; the module has its own policy until then |
