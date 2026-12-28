import { test as base, expect, type Page } from '@playwright/test'
import { createChatRoom, deleteChatRoom, type ChatRoom } from './db.ts'
import { emailOf, password, type Role } from './env.ts'

const homes: Partial<Record<Role, RegExp>> = { coordinator: /\/coordinator$/, customer: /\/customer$/ }

/** Signs in through the real form and waits for the role's home page. */
export async function signIn(page: Page, role: Role) {
  await page.goto('/auth/login')
  await page.getByLabel('Email address').fill(emailOf(role))
  await page.getByLabel('Password').fill(password())
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(homes[role] ?? /\/$/)
}

/**
 * `chatRoom()` makes a fresh order room for this test only; every room a test made is deleted when it ends,
 * pass or fail, so tests never depend on each other or on the order they run in.
 */
export const test = base.extend<{ chatRoom: () => ChatRoom }>({
  // eslint-disable-next-line no-empty-pattern -- Playwright reads the fixtures a fixture needs from this pattern.
  chatRoom: async ({}, provide) => {
    const made: ChatRoom[] = []
    await provide(() => {
      const room = createChatRoom()
      made.push(room)
      return room
    })
    made.forEach(deleteChatRoom)
  },
})

export { expect }
