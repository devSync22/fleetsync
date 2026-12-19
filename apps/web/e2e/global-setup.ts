import { request } from '@playwright/test'
import { apiToken } from './support/api.ts'
import { createChatRoom, deleteChatRoom } from './support/db.ts'
import { apiUrl, password } from './support/env.ts'

/**
 * Runs once before any test. Stops the run unless the API reads the local fleetsync_dev database:
 * a room written to the local database must be visible through the API. An API on any other database
 * (a hosted one included) can't see it, so no test ever touches that data.
 */
export default async function globalSetup() {
  password()
  const room = createChatRoom()
  const api = await request.newContext()
  try {
    const token = await apiToken(api, 'coordinator')
    const response = await api.get(`${apiUrl}/api/chat/rooms/${room.orderNumber}`, { headers: { authorization: `Bearer ${token}` } })
    if (!response.ok()) {
      throw new Error(`The API at ${apiUrl} can't see the local fleetsync_dev data (${response.status()}). Start it against the local database.`)
    }
  } finally {
    deleteChatRoom(room)
    await api.dispose()
  }
}
