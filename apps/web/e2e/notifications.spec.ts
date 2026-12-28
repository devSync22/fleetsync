import type { Page } from '@playwright/test'
import { sendMessage } from './support/api.ts'
import { userId } from './support/db.ts'
import { uniqueText } from './support/env.ts'
import { expect, signIn, test } from './support/fixtures.ts'

const bell = (page: Page) => page.getByRole('button', { name: /^Notifications/ })

/** The count in the bell's label ("Notifications, 3 unread"); 0 when it says just "Notifications". */
async function unreadCount(page: Page): Promise<number> {
  const label = (await bell(page).getAttribute('aria-label')) ?? ''
  return Number(/(\d+) unread/.exec(label)?.[1] ?? 0)
}

test('a new chat message raises the coordinator’s bell count and can be marked read', async ({ page, request, chatRoom }) => {
  const room = chatRoom()
  await signIn(page, 'coordinator')
  await expect(bell(page)).toBeVisible()
  // Other tests running at the same time may add notifications too, so compare, don't expect an exact number.
  const before = await unreadCount(page)

  const text = uniqueText('Is the truck on its way?')
  await sendMessage(request, 'customer', room.orderNumber, userId('coordinator'), text)

  // The bell reloads when it is opened.
  await bell(page).click()
  const panel = page.getByRole('dialog', { name: 'Notifications' })
  const item = panel.getByRole('button', { name: text })
  await expect(item).toContainText('Unread')
  await expect.poll(() => unreadCount(page)).toBeGreaterThan(before)

  // Opening it marks it read and goes to the conversation.
  await item.click()
  await expect(page).toHaveURL(new RegExp(`/coordinator/chat/${room.orderNumber}`))
  await expect(page.getByText(text).last()).toBeVisible()

  await bell(page).click()
  await expect(panel.getByRole('button', { name: text })).not.toContainText('Unread')
})
