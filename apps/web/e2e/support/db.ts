import { execFileSync } from 'node:child_process'
import { createHash, randomUUID } from 'node:crypto'
import path from 'node:path'
import type { Role } from './env.ts'
import { emailOf } from './env.ts'

/*
 * Test data straight in the local fleetsync_dev database. psql runs inside the compose `postgres` container,
 * so these helpers can only ever reach the local database, never a hosted one.
 * Chat rooms are normally created when a coordinator assigns a trip to a paid order; customers can't pay
 * through the API yet, so each test inserts its own room instead.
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

export type ChatRoom ={ orderId: string; orderNumber: string; tripNumber: string; customerName: string }

/** An open order room with the customer and coordinator test accounts in it. */
export function createChatRoom(): ChatRoom {
  const suffix = randomUUID().slice(0, 8).toUpperCase()
  const room = { orderId: randomUUID(), orderNumber: `ORD-E2E-${suffix}`, tripNumber: `TRP-E2E-${suffix}`, customerName: `E2E Test Co ${suffix}` }
  psql(`insert into chat."ChatRooms"
    ("OrderId", "OrderNumber", "TripId", "TripNumber", "CustomerUserId", "CustomerName", "OrderStatus", "TripStatus", "CoordinatorUserId", "UpdatedAt")
    values ('${room.orderId}', '${room.orderNumber}', '${randomUUID()}', '${room.tripNumber}', '${userId('customer')}', '${room.customerName}',
            'in-progress', 'in-progress', '${userId('coordinator')}', now())`)
  return room
}

/** What the Trips event does when the driver completes the trip: the room turns read-only. */
export function completeTrip(room: ChatRoom) {
  psql(`update chat."ChatRooms" set "OrderStatus" = 'completed', "TripStatus" = 'completed', "UpdatedAt" = now() where "OrderId" = '${room.orderId}'`)
}

/** Removes the room, its messages and the notifications they caused. */
export function deleteChatRoom(room: ChatRoom) {
  psql(`
    delete from chat."ChatMessages" where "ConversationId" in (select "Id" from chat."ChatConversations" where "OrderId" = '${room.orderId}');
    delete from chat."ChatConversations" where "OrderId" = '${room.orderId}';
    delete from chat."ChatRooms" where "OrderId" = '${room.orderId}';
    delete from notifications."Notifications" where "Data"->>'orderNumber' = '${room.orderNumber}';`)
}
