/**
 * Testy End-to-End (Playwright): Zarządzanie projektami i tokenem GitHub PAT.
 *
 * Co testuje:
 * - Tworzenie nowego projektu z adresem repozytorium GitHub.
 * - Bezpieczne dopisanie tokena GitHub PAT w edycji projektu, a następnie jego usunięcie (weryfikacja zablokowania pola przy zaznaczonym czyszczeniu).
 * - Trwałe usunięcie projektu z potwierdzeniem w oknie modalnym.
 *
 * Po co jest:
 * Potwierdza kompletny cykl CRUD projektu oraz obsługę wrażliwego pola tokena GitHub PAT z poziomu interfejsu użytkownika.
 */
import { test, expect } from '@playwright/test'

test.describe('Projects & GitHub PAT Lifecycle E2E', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/?autostart=1')
    await expect(page.getByRole('heading', { name: 'Projects' })).toBeVisible()
  })

  // Scenariusz CRUD: utworzenie projektu, zapis i wyczyszczenie tokena PAT w modalu edycji oraz usunięcie projektu z listy.
  test('creates a project, adds and clears a GitHub PAT, then deletes the project', async ({ page }) => {
    await page.getByRole('button', { name: 'New project' }).click()
    const createDialog = page.getByRole('dialog')
    await createDialog.getByLabel('Name').fill('Payments API')
    await createDialog.getByLabel('Description').fill('Checkout microservice')
    await createDialog.getByLabel('GitHub URL').fill('https://github.com/acme/payments')
    await createDialog.getByRole('button', { name: 'Create' }).click()

    await expect(page.getByText('Payments API')).toBeVisible()

    // Edit to add PAT
    await page.getByRole('button', { name: 'Actions for Payments API' }).click()
    await page.getByRole('menuitem', { name: 'Edit project' }).click()
    const editDialog = page.getByRole('dialog')
    await editDialog.getByLabel(/Fine-Grained GitHub PAT/i).fill('github_pat_e2e_secret')
    await editDialog.getByRole('button', { name: 'Save changes' }).click()

    // Edit to remove PAT
    await page.getByRole('button', { name: 'Actions for Payments API' }).click()
    await page.getByRole('menuitem', { name: 'Edit project' }).click()
    const clearDialog = page.getByRole('dialog')
    await clearDialog.getByLabel('Remove saved GitHub token').check()
    await expect(clearDialog.getByLabel(/Fine-Grained GitHub PAT/i)).toBeDisabled()
    await clearDialog.getByRole('button', { name: 'Save changes' }).click()

    // Delete project
    await page.getByRole('button', { name: 'Actions for Payments API' }).click()
    await page.getByRole('menuitem', { name: 'Delete project' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete project' }).click()
    await expect(page.getByText('Payments API')).toBeHidden()
  })
})
