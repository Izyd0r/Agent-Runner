/**
 * Testy End-to-End (Playwright): Tablica Kanban i wykonywanie zadań przez agenta AI.
 *
 * Co testuje:
 * - Wejście do projektu w trybie szybkiej sesji demonstracyjnej (`?autostart=1`).
 * - Tworzenie niestandardowej kolumny tablicy oraz szybkie dodawanie nowego zadania w kolumnie domyślnej.
 * - Uruchomienie agenta z poziomu szuflady zadania (`Run prompt`) i obserwację strumieniowego odświeżania logów aż do otwarcia Pull Requesta.
 *
 * Po co jest:
 * Weryfikuje główną wartość biznesową aplikacji end-to-end: od zarządzania zadaniem na tablicy po asynchroniczny podgląd wykonania agenta.
 */
import { test, expect } from '@playwright/test'

test.describe('Kanban Board & Agent Run Execution E2E', () => {
  // Scenariusz sprawdza pełną ścieżkę pracy użytkownika na tablicy: dodanie kolumny i zadania, start agenta i odbiór końcowego linku do PR.
  test('creates a task, edits in drawer, dispatches agent run, and streams live logs to completion', async ({ page }) => {
    await page.goto('/?autostart=1')
    await page.getByText('AgentHub Core').click()

    await expect(page.getByRole('heading', { name: 'AgentHub Core' })).toBeVisible()
    await expect(page.getByText('Add password reset endpoint')).toBeVisible()

    // Create a custom column
    await page.getByRole('button', { name: '+ Add column' }).click()
    await page.getByPlaceholder('Column name').fill('QA Ready')
    await page.keyboard.press('Enter')
    await expect(page.getByText('QA Ready')).toBeVisible()

    // Quick-add a task in To Do (BoardColumn.Defaults)
    const todo = page.locator('[data-column-name="To Do"]')
    await todo.getByRole('button', { name: '+ Add task' }).click()
    await todo.getByPlaceholder('Task title…').fill('Verify token refresh')
    await page.keyboard.press('Enter')
    await expect(todo.getByText('Verify token refresh')).toBeVisible()

    // Open an agent-assigned task in drawer and dispatch a run
    await page.getByText('Add unit tests for telemetry parser').click()
    const drawer = page.getByRole('dialog')
    await drawer.getByRole('button', { name: /Run prompt/i }).click()

    // Watch RunLogModal stream logs and finish
    await expect(page.getByText('Run log')).toBeVisible()
    await expect(page.getByText('All checks passed and PR opened.')).toBeVisible({ timeout: 8000 })
    await expect(page.getByRole('link', { name: 'Open PR ↗' })).toBeVisible()
  })
})
