import { test, expect } from '@playwright/test'

test.describe('Authentication & Password Reset E2E', () => {
  test('redirects unauthenticated root traffic to /auth and supports full register -> logout -> reset flow', async ({ page }) => {
    await page.goto('/')
    await expect(page).toHaveURL(/\/auth/)
    await expect(page.getByRole('heading', { name: 'Log in' })).toBeVisible()

    // Register a new user
    await page.getByRole('button', { name: 'Need an account?' }).click()
    await page.getByLabel(/Display name/i).fill('Elena Vance')
    await page.getByLabel(/Email/i).fill('elena@agenthub.dev')
    await page.getByLabel(/^Password/i).fill('strongpass1')
    await page.getByLabel(/Confirm password/i).fill('strongpass1')
    await page.getByRole('button', { name: 'Create account' }).click()

    // Auto-logged in to Projects dashboard
    await expect(page.getByRole('heading', { name: 'Projects' })).toBeVisible()
    await expect(page.getByText('Elena Vance')).toBeVisible()

    // Log out via header menu
    await page.getByRole('button', { name: 'Account menu' }).click()
    await page.getByRole('menuitem', { name: 'Log out' }).click()
    await expect(page).toHaveURL(/\/auth/)

    // Forgot password -> sent state
    await page.getByRole('button', { name: 'Forgot password?' }).click()
    await page.getByLabel(/Email/i).fill('jane@agenthub.dev')
    await page.getByRole('button', { name: 'Send reset link' }).click()
    await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()

    // Deep-linked reset password URL
    await page.goto('/auth?mode=reset&email=jane%40agenthub.dev&code=demo-reset-token')
    await expect(page.getByRole('heading', { name: 'Set new password' })).toBeVisible()
    await page.getByLabel(/New password/i).fill('updatedpass1')
    await page.getByLabel(/Confirm password/i).fill('updatedpass1')
    await page.getByRole('button', { name: 'Reset password' }).click()

    await expect(page.getByRole('heading', { name: 'Log in' })).toBeVisible()
  })
})
