import { emailOf } from './support/env.ts'
import { expect, signIn, test } from './support/fixtures.ts'

test('wrong password shows an error and stays on sign-in', async ({ page }) => {
  await page.goto('/auth/login')
  await page.getByLabel('Email address').fill(emailOf('customer'))
  await page.getByLabel('Password').fill('not-the-password-e2e')
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page.getByText('Incorrect email or password')).toBeVisible()
  await expect(page).toHaveURL(/\/auth\/login$/)
})

test('a signed-out visitor is sent to sign in', async ({ page }) => {
  await page.goto('/coordinator/chat')

  await expect(page).toHaveURL(/\/auth\/login$/)
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
})

test('a customer cannot open coordinator-only pages', async ({ page }) => {
  await signIn(page, 'customer')
  await page.goto('/coordinator/orders')

  // RequireAuth sends them back to their own area.
  await expect(page).toHaveURL(/\/customer$/)
})

test('with the API down, sign-in shows a friendly error instead of a blank page', async ({ page }) => {
  await page.route('**/api/**', (route) => route.abort('connectionrefused'))
  await page.goto('/auth/login')
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()

  await page.getByLabel('Email address').fill(emailOf('customer'))
  await page.getByLabel('Password').fill('any-password')
  await page.getByRole('button', { name: 'Sign in' }).click()

  await expect(page.getByText('Can’t reach FleetSync')).toBeVisible()
  await expect(page.getByText('Check your internet connection and try again.')).toBeVisible()
})
