import type { Page } from '@playwright/test'
import { sendMessage } from './support/api.ts'
import { completeTrip, userId } from './support/db.ts'
import { uniqueText } from './support/env.ts'
import { expect, signIn, test } from './support/fixtures.ts'

const composer = (page: Page) => page.getByPlaceholder(/^Write a message to/)

async function send(page: Page, text: string) {
  await composer(page).fill(text)
  await page.getByRole('button', { name: 'Send' }).click()
}

test('coordinator opens an order room from the list and sends a message', async ({ page, chatRoom }) => {
  const room = chatRoom()
  await signIn(page, 'coordinator')
  await page.goto('/coordinator/chat')

  const roomButton = page.getByRole('list', { name: 'Order rooms' }).getByRole('button', { name: new RegExp(room.orderNumber) })
  await expect(roomButton).toBeVisible()
  await roomButton.click()
  await expect(page).toHaveURL(new RegExp(`/coordinator/chat/${room.orderNumber}`))

  const text = uniqueText('Hello from the coordinator')
  await send(page, text)
  await expect(page.getByText(text, { exact: true })).toBeVisible()
  // "Sending…" turns into the time once the server has saved it.
  await expect(page.getByText('Sending…')).toHaveCount(0)

  // Saved on the server, not only shown on screen.
  await page.reload()
  await expect(page.getByText(text, { exact: true })).toBeVisible()
})

test('customer sends to the coordinator and it arrives live, without a reload', async ({ browser, chatRoom }) => {
  const room = chatRoom()
  // Two browser contexts are two separate users, each with their own cookies and session.
  const coordinatorContext = await browser.newContext()
  const customerContext = await browser.newContext()
  const coordinator = await coordinatorContext.newPage()
  const customer = await customerContext.newPage()

  await signIn(coordinator, 'coordinator')
  await coordinator.goto(`/coordinator/chat/${room.orderNumber}`)
  await expect(composer(coordinator)).toBeEnabled()

  await signIn(customer, 'customer')
  await customer.goto(`/customer/chat/${room.orderNumber}`)
  const text = uniqueText('Hello from the customer')
  await send(customer, text)
  await expect(customer.getByText(text, { exact: true })).toBeVisible()

  // The coordinator page was never reloaded: the message came over the chat hub.
  await expect(coordinator.getByText(text, { exact: true })).toBeVisible()

  await coordinatorContext.close()
  await customerContext.close()
})

test('a completed trip’s room keeps its history readable', async ({ page, request, chatRoom }) => {
  const room = chatRoom()
  const earlier = uniqueText('Before the trip finished')
  await sendMessage(request, 'customer', room.orderNumber, userId('coordinator'), earlier)
  completeTrip(room)

  await signIn(page, 'coordinator')
  await page.goto(`/coordinator/chat/${room.orderNumber}`)

  const roomButton = page.getByRole('list', { name: 'Order rooms' }).getByRole('button', { name: new RegExp(room.orderNumber) })
  await expect(roomButton).toContainText('Completed')
  await expect(page.getByText(earlier).last()).toBeVisible()
})

test('sending in a read-only room shows the server’s reason', async ({ page, chatRoom }) => {
  const room = chatRoom()
  completeTrip(room)
  await signIn(page, 'coordinator')
  await page.goto(`/coordinator/chat/${room.orderNumber}`)

  await send(page, uniqueText('Too late'))

  await expect(page.getByText('Message not sent')).toBeVisible()
  await expect(page.getByText('This order is finished, so the chat is read-only.')).toBeVisible()
  await expect(page.getByText(/Not sent/)).toBeVisible()
})
