# Notifications module — API contract and plan

Status: **Draft for team review** · Author: Welihena (Notifications owner, M09) · KAN-395 · 2026-12-04

In-app notifications for every role and push notifications to the mobile app (drivers and mechanics). It serves the
screens that already run on mock data: `apps/web/src/features/notifications` (the bell) and
`apps/mobile/src/features/notifications` (push taps, Profile switches).

**Email is not sent here.** Email Management is Arawindi's module (KAN-92). Notifications accepts an email channel
from other modules and hands it to her module (§6); the decision is listed for her in §10.

The request and response records are in
`apps/api/src/Modules/Notifications/FleetSync.Modules.Notifications/Application/` (contracts only — no endpoints or
database yet).

## 1. Module layout

```
apps/api/src/Modules/Notifications/FleetSync.Modules.Notifications/
├── Domain/            Notification, DevicePushToken, NotificationPreference, enums
├── Application/
│   ├── Inbox/         list, mark read
│   ├── Devices/       register / remove a phone
│   └── Preferences/   trip updates / chat messages switches
├── Infrastructure/    NotificationsDbContext (schema "notifications"), Expo push client
├── Endpoints/         Minimal API routes under /api/notifications
└── NotificationsModule.cs
```

Schema **`notifications`**. Error codes `notifications.*`. A `FleetSync.Modules.Notifications.Contracts` project
(§6) is added when the module is implemented.

## 2. Data (DI-20, DI-34)

| Entity | Fields |
|---|---|
| Notification | Id, RecipientUserId, Type, Title, Body, Data (JSON: ids below), CreatedAt, ReadAt? |
| DevicePushToken | Id, UserId, Token (unique), Platform (`ios`, `android`), CreatedAt, LastSeenAt, IsActive (false once Expo reports the token as no longer registered; registering again turns it back on) |
| NotificationPreference | UserId (PK), TripUpdates, ChatMessages (both default true) |

Push tokens are secrets of the device: never logged, never put in a URL.

## 3. Types (DI-34)

Kebab-case strings, as every API enum. The module that raises each one:

| Type | Raised by | Mobile | Web |
|---|---|---|---|
| `trip-assigned`, `trip-updated`, `trip-cancelled` | Trips | driver, mechanic | — |
| `trip-started` | Trips | — | coordinator, customer |
| `chat-message` | Chat | driver, mechanic | all four web roles |
| `vehicle-issue` | Maintenance | mechanic | coordinator |
| `new-order`, `quotation` | Orders | — | coordinator, customer |
| `payment`, `payment-received`, `payment-overdue` | Payments | — | coordinator, customer, owner |
| `account-application`, `profile-change`, `security` | Auth | — | administrator |
| `licence-expiring`, `document-uploaded` | Documents | — | administrator |
| `service-overdue` | Maintenance | mechanic | administrator |
| `mail` | Mail | — | coordinator, administrator |
| `utilisation` | Reports | — | owner |

Renames for the clients (integration PRs): mobile `trip_assigned` → `trip-assigned` (snake → kebab); web `message`
→ `chat-message`, `trip-update` → `trip-updated`.

**The server never sends a web route.** It sends `type` and `data`; each app builds its own link and its own
`timeLabel` / "Today, Earlier" grouping from `createdAt`.

## 4. Endpoints

| Method | Route | Who | Request | Response |
|---|---|---|---|---|
| GET | `/api/notifications?unreadOnly=&page=&pageSize=` | any signed-in user | — | 200 `NotificationPage`, newest first |
| POST | `/api/notifications/read` | any signed-in user | `MarkNotificationsReadRequest { ids, all }`: 1–100 ids, or `all: true` | 204. Ids that are not the user's are ignored, so nothing leaks |
| POST | `/api/notifications/devices` | driver, mechanic | `RegisterDeviceRequest { pushToken, platform }` | 201 `RegisterDeviceResponse { id }`; 200 when the token was already registered (it moves to this user and is active again) |
| DELETE | `/api/notifications/devices/{id}` | owner of that registration | — | 204; another user's id → 404 |
| GET | `/api/notifications/preferences` | driver, mechanic | — | 200 `NotificationPreferences` |
| PUT | `/api/notifications/preferences` | driver, mechanic | `NotificationPreferences { tripUpdates, chatMessages }` | 200 `NotificationPreferences` |

Lists: `pageSize` default 20, max 100. Every notification belongs to one user; the query filters by the token's
`sub`, so no user can read another's.

The mobile app registers its token after sign-in and deletes the registration on sign-out (by the `id` it got back).

### Response shapes

**NotificationResponse**: `{ id, type, title, body, data, createdAt, readAt? }`.

**NotificationData** (all optional): `{ tripId, tripNumber, orderId, orderNumber, threadId, participantId }`.
`participantId` is set for `chat-message`: the sender, so a tap opens their thread.

**NotificationPage**: `{ items, page, pageSize, totalCount, unreadCount }` — `unreadCount` feeds the bell badge.

## 5. Push (mobile)

Sent through the Expo push service (needs the development build, KAN-349). The push carries the same ids so the app's
tap handling keeps working:

```json
{
  "title": "New trip assigned · TRP-2208",
  "body": "Colombo Pharma → City Hospital store, Negombo. Pickup 09:30 with WP LB-7702. Tap to open the trip.",
  "data": { "notificationId": "…", "type": "trip-assigned", "userId": "…", "tripId": "…", "tripNumber": "TRP-2208", "orderNumber": "ORD-1053" }
}
```

- `userId` lets the app ignore a tap after a different user signed in on the phone.
- The switches decide whether the user gets the notification at all (changed on KAN-349; was "push only"):
  `tripUpdates` covers `trip-*`, `chatMessages` covers `chat-message`. A switched-off type is neither pushed nor
  stored in the in-app list. Other types have no switch and are always delivered.
- A token Expo reports as no longer registered (`DeviceNotRegistered`) is marked inactive and gets no pushes until
  the phone registers it again. Both the push ticket (at send time) and the receipt are checked (KAN-350): each
  accepted ticket id is kept in memory and ~15 minutes later `POST /--/api/v2/push/getReceipts` is asked (at most
  1,000 ids per request). Tickets still waiting when the API restarts are not checked (no table: the next push to that
  phone reports it again); move them to a table if the API runs on more than one instance. `Push:Enabled = false`
  also stops the receipt calls.
- Delivery never blocks the request: after the notification is saved it is queued in memory and a background worker
  sends it (at most 100 messages per Expo request). Pushes still queued when the API restarts are lost; the in-app
  notification is kept. An outbox table replaces the queue if that becomes a problem.
- `Push:Enabled` (false in Development and tests) stops the Expo HTTP calls only; `Push:ExpoAccessToken` is a secret
  (user-secrets locally, never in appsettings).
- Chat pushes go out even when the app is open; the mobile app hides one for the thread on screen.

Web gets no live push in this version: the bell reloads when opened and every minute (proposed).

## 6. `INotificationSender` — for other modules

Published in `FleetSync.Modules.Notifications.Contracts` when implemented. Other modules call it instead of writing
notifications themselves (ADR-0002).

```csharp
public interface INotificationSender
{
    Task SendAsync(NotificationRequest request, CancellationToken cancellationToken = default);
}

public sealed record NotificationRequest(
    IReadOnlyList<Guid> RecipientUserIds,
    NotificationType Type,
    string Title,
    string Body,
    NotificationData Data,
    NotificationChannels Channels,      // InApp | Push | Email (flags)
    EmailContent? Email = null);        // only with Channels.Email
```

- **InApp** — a Notification row per recipient.
- **Push** — to the recipient's registered phones, if their switch allows it.
- **Email** — handed over to Email Management (Arawindi, KAN-92), which owns templates, the email sender and delivery.
  Notifications does not render or send email. The shape of `EmailContent` (template id + values, or subject + body)
  is Arawindi's decision.

Sending must not fail the caller's business action: a push or email error is logged (without tokens or addresses)
and the trip, order or message is still saved.

## 7. Errors

| `errorCode` | Status | When |
|---|---|---|
| `validation_failed` | 400 | No ids or more than 100; empty token; unknown platform |
| `notifications.device_not_found` | 404 | Deleting a registration that is not the user's |

## 8. Cross-module dependencies

| Need | From | Assumption |
|---|---|---|
| Sending email | Email Management — Arawindi (KAN-92) | Her module publishes an email contract; Notifications forwards the Email channel to it |
| Shared policies (driver, mechanic) | Auth — Prasad | In the host (Orders plan §5) |
| Events to notify about | Trips, Orders — Thamod; Chat — Welihena; Maintenance, Documents — Arawindi; Payments — Dissanayake | Each calls `INotificationSender` |

## 9. Tests (when implemented)

- Unit: preference filtering per type, mark-read ignores other users' ids.
- Integration: a user only lists their own notifications; deleting another user's device → 404; the same token
  registered twice keeps one row.

## 10. Decisions needed

| # | Question | Who | Default if no answer |
|---|---|---|---|
| 1 | Does Notifications forward email to Email Management, or do modules call her email contract directly? | Arawindi | Forward through Notifications (one call for all channels) |
| 2 | `EmailContent` shape: template id + values, or ready subject + body | Arawindi | Template id + values |
| 3 | Where the Auth module's internal `IEmailSender` moves (Orders plan decision #6) | Arawindi, Prasad | Into Email Management |
| 4 | Server-side switches table (DI-34) | Welihena | Added |
| 5 | Shared policies for driver and mechanic | Prasad | Added with the other shared policies |
