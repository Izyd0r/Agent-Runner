/**
 * Testy End-to-End (Playwright): Członkowie projektu, niestandardowe role i egzekwowanie uprawnień RBAC w UI.
 *
 * Co testuje:
 * - Tworzenie nowej roli o wybranych uprawnieniach (np. `Sync GitHub repo`) oraz zapraszanie zarejestrowanego członka zespołu.
 * - Ukrywanie wszystkich kontrolek zapisu/edycji we wszystkich zakładkach projektu (Board, Agents, Members & Roles), gdy użytkownik ma uprawnienia tylko do odczytu.
 *
 * Po co jest:
 * Gwarantuje spójność polityki bezpieczeństwa RBAC na poziomie interfejsu użytkownika — brak uprawnień musi skutkować brakiem akcji modyfikujących.
 */
import { test, expect } from '@playwright/test'

test.describe('Members, Custom Roles & RBAC Enforcement E2E', () => {
  // Test weryfikuje utworzenie nowej roli z wybranymi uprawnieniami i dodanie istniejącego użytkownika do projektu po adresie e-mail.
  test('creates a custom role and invites a registered teammate', async ({ page }) => {
    await page.goto('/?autostart=1')
    await page.getByText('AgentHub Core').click()
    await page.getByRole('tab', { name: 'Members & Roles' }).click()

    await expect(page.getByText('Members (2)')).toBeVisible()

    // Create custom role
    await page.getByRole('button', { name: '+ New role' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel(/Role name/i).fill('Release Manager')
    await dialog.getByLabel('Sync GitHub repo').check()
    await dialog.getByRole('button', { name: 'Create role' }).click()

    // The role name appears in 3 places (role badge + role dropdown options),
    // so a plain getByText() violates Playwright's strict mode. The badge is first in the DOM.
    await expect(page.getByText('Release Manager').first()).toBeVisible()

    // Invite existing registered user
    await page.getByLabel('Invite by email').fill('sam@agenthub.dev')
    await page.getByRole('button', { name: 'Add', exact: true }).click()
    await expect(page.getByText('Sam Patel').first()).toBeVisible()
  })

  // Test przechwytuje warstwę fetch i degraduje uprawnienia użytkownika do pustej listy, sprawdzając ukrycie przycisków modyfikacji w całym projekcie.
  test('hides write controls across all tabs when user has read-only permissions', async ({ page }) => {
    const projectId = '11111111-1111-4111-8111-111111111111'

    // The app's mock API replaces window.fetch inside the page (src/mocks/browserFetch.ts),
    // so page.route() never sees those calls. Instead, wait until the mock is installed,
    // wrap window.fetch, and downgrade the permissions in the project response.
    await page.goto('/?autostart=1')
    await expect(page.getByText('AgentHub Core')).toBeVisible()

    await page.evaluate(id => {
      const mockedFetch = window.fetch.bind(window)
      window.fetch = async (input, init) => {
        const raw = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
        const url = new URL(raw, window.location.origin)
        const isProjectGet =
          new RegExp(`^/api/projects/${id}/?$`).test(url.pathname) &&
          (init?.method ?? 'GET').toUpperCase() === 'GET'

        const res = await mockedFetch(input, init)
        if (!isProjectGet || !res.ok) return res

        const data = await res.json()
        return new Response(JSON.stringify({ ...data, isOwner: false, permissions: [] }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        })
      }
    }, projectId)

    // Client-side navigation keeps the wrapped fetch (a full page load would reset it).
    await page.getByText('AgentHub Core').click()
    await expect(page.getByRole('heading', { name: 'AgentHub Core' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Edit project' })).toBeHidden()
    await expect(page.getByRole('button', { name: 'Delete project' })).toBeHidden()
    await expect(page.getByRole('button', { name: '+ New task' })).toBeHidden()

    await page.getByRole('tab', { name: 'Agents' }).click()
    await expect(page.getByText('New agent')).toBeHidden()

    await page.getByRole('tab', { name: 'Members & Roles' }).click()
    await expect(page.getByRole('button', { name: '+ New role' })).toBeHidden()
  })
})