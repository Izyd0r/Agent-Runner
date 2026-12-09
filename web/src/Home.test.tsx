import { describe, expect, it } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import Home from './Home'
import { renderWithProviders } from './test/render'
import { mockDb } from './mocks/db'

/**
 * Testy komponentowe pulpitu projektów (Home).
 * Co testują: stan pustej listy projektów, renderowanie kart z plakietkami statusu tokena GitHub PAT,
 * tworzenie projektu z walidacją nazwy, edycję z opcją usunięcia zapisanego PAT oraz potwierdzane usuwanie projektu.
 * Po co są: weryfikują podstawowy CRUD projektów oraz bezpieczną obsługę pól wrażliwych (PAT) w interfejsie.
 */
describe('Home projects dashboard', () => {
  // Sprawdza czytelny komunikat pustego stanu, gdy użytkownik nie ma jeszcze projektów.
  it('renders empty state when there are no projects', async () => {
    mockDb.projects = []
    renderWithProviders(<Home />, { authenticated: true })
    expect(await screen.findByText('No projects yet.')).toBeInTheDocument()
  })

  it('renders seeded projects with token badges only when GitHub URL is set', async () => {
    renderWithProviders(<Home />, { authenticated: true })

    expect(await screen.findByText('AgentHub Core')).toBeInTheDocument()
    expect(screen.getByText('Token configured')).toBeInTheDocument()
    expect(screen.getByText('Docs Portal')).toBeInTheDocument()
    expect(screen.getByText('No token')).toBeInTheDocument()
  })

  it('validates required name and creates a new project', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Home />, { authenticated: true })

    await user.click(await screen.findByRole('button', { name: 'New project' }))
    const dialog = await screen.findByRole('dialog')

    await user.click(within(dialog).getByRole('button', { name: 'Create' }))
    expect(await within(dialog).findByText('Required')).toBeInTheDocument()

    await user.type(within(dialog).getByLabelText('Name'), 'Billing Service')
    await user.type(within(dialog).getByLabelText('Description'), 'Handles Stripe invoices')
    await user.type(within(dialog).getByLabelText('GitHub URL'), 'https://github.com/acme/billing')
    await user.type(within(dialog).getByLabelText(/Fine-Grained GitHub PAT/i), 'github_pat_123')
    await user.click(within(dialog).getByRole('button', { name: 'Create' }))

    expect(await screen.findByText('Billing Service')).toBeInTheDocument()
    expect(screen.getByText('Handles Stripe invoices')).toBeInTheDocument()
  })

  // Sprawdza wyłączenie pola tekstowego PAT po zaznaczeniu opcji usunięcia tokena oraz wysłanie clearGitHubToken.
  it('allows clearing a saved GitHub PAT during edit and disables PAT input', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Home />, { authenticated: true })

    await user.click(await screen.findByRole('button', { name: 'Actions for AgentHub Core' }))
    await user.click(await screen.findByRole('menuitem', { name: 'Edit project' }))

    const dialog = await screen.findByRole('dialog')
    const patInput = within(dialog).getByLabelText(/Fine-Grained GitHub PAT/i)
    const clearCheckbox = within(dialog).getByLabelText('Remove saved GitHub token')

    expect(patInput).not.toBeDisabled()
    await user.click(clearCheckbox)
    expect(patInput).toBeDisabled()

    await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

    await waitFor(() => {
      expect(mockDb.projects.find(p => p.name === 'AgentHub Core')?.hasGitHubToken).toBe(false)
    })
  })

  // Sprawdza okno potwierdzenia i poprawne usunięcie projektu z listy.
  it('confirms and deletes a project', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Home />, { authenticated: true })

    await user.click(await screen.findByRole('button', { name: 'Actions for Docs Portal' }))
    await user.click(await screen.findByRole('menuitem', { name: 'Delete project' }))

    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: 'Delete project' }))

    await waitFor(() => {
      expect(screen.queryByText('Docs Portal')).not.toBeInTheDocument()
    })
  })
})
