import { randomUUID } from 'node:crypto'
import { expect, type APIRequestContext } from '@playwright/test'
import { apiUrl, emailOf, password, type Role } from './env.ts'

/** Signs in over the API (for setup steps that aren't what the test is checking). */
export async function apiToken(request: APIRequestContext, role: Role): Promise<string> {
  const response = await request.post(`${apiUrl}/api/auth/login`, { data: { email: emailOf(role), password: password() } })
  expect(response.ok(), `API sign-in as ${role} (${response.status()})`).toBeTruthy()
  return ((await response.json()) as { accessToken: string }).accessToken
}

/** Sends a chat message as `from` to `toUserId` in the order's room. */
export async function sendMessage(request: APIRequestContext, from: Role, orderNumber: string, toUserId: string, text: string) {
  const token = await apiToken(request, from)
  const response = await request.post(`${apiUrl}/api/chat/rooms/${orderNumber}/threads/${toUserId}/messages`, {
    headers: { authorization: `Bearer ${token}` },
    data: { clientMessageId: randomUUID(), text },
  })
  expect(response.status(), `send as ${from}`).toBe(201)
}
