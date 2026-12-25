import { execFileSync } from 'node:child_process'
import { createHash, randomUUID } from 'node:crypto'
import path from 'node:path'
import type { Role } from './env.ts'
import { emailOf } from './env.ts'

/*
 * Test data straight in the local fleetsync_dev database. psql runs inside the compose `postgres` container,
 * so these helpers can only ever reach the local database, never a hosted one.
 * A chat room is an order and its trip (chat reads both, it stores no rooms), so each test inserts its own pair:
 * making them through the API would need a quotation and a PayHere payment.
 */
const repoRoot = path.resolve(import.meta.dirname, '../../../..')

function psql(sql: string): string {
  return execFileSync(
    'docker',
    ['compose', 'exec', '-T', 'postgres', 'psql', '-U', 'fleetsync', '-d', 'fleetsync_dev', '-v', 'ON_ERROR_STOP=1', '-Atc', sql],
    { cwd: repoRoot, encoding: 'utf8' },
  ).trim()
}

const userIds = new Map<Role, string>()

export function userId(role: Role): string {
  let id = userIds.get(role)
  if (!id) {
    id = psql(`select "Id" from identity."Users" where "Email" = '${emailOf(role)}'`)
    if (!id) throw new Error(`No ${emailOf(role)} in fleetsync_dev: start the API once in Development so it seeds the test accounts.`)
    userIds.set(role, id)
  }
  return id
}

/**
 * A password-reset token that only the local database knows (valid 2 minutes). Looking it up through the API is
 * anonymous and read-only, so it tells which database the API reads without signing in or writing anywhere.
 */
export function createProbeToken(): { raw: string; remove: () => void } {
  const raw = randomUUID()
  const id = randomUUID()
  psql(`insert into identity."OneTimeTokens" ("Id", "UserId", "Purpose", "TokenHash", "CreatedAt", "ExpiresAt")
    values ('${id}', '${userId('customer')}', 'PasswordReset', '${createHash('sha256').update(raw).digest('hex')}', now(), now() + interval '2 minutes')`)
  return { raw, remove: () => psql(`delete from identity."OneTimeTokens" where "Id" = '${id}'`) }
}

export type ChatRoom = { orderId: string; tripId: string; orderNumber: string; tripNumber: string; customerName: string }

/** An open order room with the customer and coordinator test accounts in it. */
export function createChatRoom(): ChatRoom {
  const suffix = randomUUID().slice(0, 8).toUpperCase()
  const room = { orderId: randomUUID(), tripId: randomUUID(), orderNumber: `ORD-E2E-${suffix}`, tripNumber: `TRP-E2E-${suffix}`, customerName: `E2E Test Co ${suffix}` }
  psql(`
    insert into orders."TransportOrders"
      ("Id", "OrderNumber", "CustomerUserId", "Customer_CompanyName", "Customer_ContactName", "Customer_ContactEmail",
       "Pickup_Address", "Pickup_City", "Destination_Address", "Destination_City", "PickupAt",
       "Cargo_Type", "Cargo_Description", "Cargo_WeightKg", "Cargo_UnitsCount",
       "Status", "PaymentStatus", "ReviewedByUserId", "TripId", "TripNumber", "CreatedAt", "UpdatedAt")
      values ('${room.orderId}', '${room.orderNumber}', '${userId('customer')}', '${room.customerName}', 'E2E Customer', '${emailOf('customer')}',
       'E2E warehouse', 'Colombo 10', 'E2E store', 'Negombo', now(),
       'Cartons', 'E2E cargo', 500, 10,
       'InProgress', 'Paid', '${userId('coordinator')}', '${room.tripId}', '${room.tripNumber}', now(), now());
    insert into trips."Trips"
      ("Id", "TripNumber", "OrderId", "OrderNumber", "CustomerName",
       "Pickup_Address", "Pickup_City", "Destination_Address", "Destination_City",
       "Cargo_Type", "Cargo_Description", "Cargo_WeightKg", "Cargo_UnitsCount", "RequiredVehicleType",
       "Status", "PlannedStart", "PlannedEnd", "StartedAt", "CreatedByUserId", "CreatedAt", "UpdatedAt")
      values ('${room.tripId}', '${room.tripNumber}', '${room.orderId}', '${room.orderNumber}', '${room.customerName}',
       'E2E warehouse', 'Colombo 10', 'E2E store', 'Negombo',
       'cartons', 'E2E cargo', 500, 10, 'Light5t',
       'InProgress', now(), now() + interval '1 hour', now(), '${userId('coordinator')}', now(), now());`)
  return room
}

/** What completing the trip does to the order and the trip: the room turns read-only. */
export function completeTrip(room: ChatRoom) {
  psql(`
    update orders."TransportOrders" set "Status" = 'Completed', "ClosedAt" = now(), "UpdatedAt" = now() where "Id" = '${room.orderId}';
    update trips."Trips" set "Status" = 'Completed', "CompletedAt" = now(), "UpdatedAt" = now() where "Id" = '${room.tripId}';`)
}

/** Removes the order, its trip, its messages and the notifications they caused. */
export function deleteChatRoom(room: ChatRoom) {
  psql(`
    delete from chat."ChatMessages" where "ConversationId" in (select "Id" from chat."ChatConversations" where "OrderId" = '${room.orderId}');
    delete from chat."ChatConversations" where "OrderId" = '${room.orderId}';
    delete from trips."Trips" where "Id" = '${room.tripId}';
    delete from orders."TransportOrders" where "Id" = '${room.orderId}';
    delete from notifications."Notifications" where "Data"->>'orderNumber' = '${room.orderNumber}';`)
}
