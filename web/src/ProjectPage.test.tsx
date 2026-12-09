import { describe, expect, it } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route, Routes } from 'react-router-dom'
import { http, HttpResponse } from 'msw'
import ProjectPage from './ProjectPage'
import { renderWithProviders } from './test/render'
import { DEMO_PROJECT_ID, mockDb } from './mocks/db'
import { server } from './mocks/server'

function renderProjectRoute() {
  return renderWithProviders(
    <Routes>
      <Route path="/" element={<div>Home Route</div>} />
      <Route path="/projects/:id" element={<ProjectPage />} />
    </Routes>,
    { route: `/projects/${DEMO_PROJECT_ID}`, authenticated: true },
  )
}

/**
 * Testy komponentowe głównego widoku projektu (ProjectPage) i przełączania zakładek.
 * Co testują: widoczność przycisków Edit/Delete zależną od uprawnień RBAC i własności projektu,
 * nawigację między zakładkami (Board, Agents, Members & Roles), obsługę błędów zapisu oraz powrót na "/" po usunięciu projektu.
 * Po co są: gwarantują poprawną kontrolę dostępu na poziomie całego widoku projektu i bezpieczne przekierowania.
 */
describe('ProjectPage workspace & RBAC gating', () => {
  // Sprawdza widoczność akcji administracyjnych dla właściciela oraz przełączanie zakładek Agents i Members & Roles.
  it('shows Edit and Delete buttons for project owner and switches tabs', async () => {
    const user = userEvent.setup()
    renderProjectRoute()

    expect(await screen.findByRole('heading', { name: 'AgentHub Core' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Edit project' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Delete project' })).toBeInTheDocument()

    await user.click(screen.getByRole('tab', { name: 'Agents' }))
    expect((await screen.findAllByText('Backend Engineer')).length).toBeGreaterThanOrEqual(1)

    await user.click(screen.getByRole('tab', { name: 'Members & Roles' }))
    expect(await screen.findByText(/Members \(2\)/)).toBeInTheDocument()
  })

  // Sprawdza ukrycie przycisków edycji i usuwania dla zwykłego członka bez uprawnień.
  it('hides Edit and Delete buttons for read-only non-owner members', async () => {
    mockDb.projects[0].isOwner = false
    mockDb.projects[0].permissions = []
    renderProjectRoute()

    expect(await screen.findByRole('heading', { name: 'AgentHub Core' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Edit project' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete project' })).not.toBeInTheDocument()
  })

  // Sprawdza wyświetlenie czytelnego komunikatu błędu w modalu, gdy żądanie PUT /projects/:id zawiedzie (500).
  it('shows inline error if saving project edits fails', async () => {
    server.use(
      http.put(`/api/projects/${DEMO_PROJECT_ID}`, () => new HttpResponse('Server error', { status: 500 })),
    )
    const user = userEvent.setup()
    renderProjectRoute()

    await user.click(await screen.findByRole('button', { name: 'Edit project' }))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

    expect(await within(dialog).findByText(/Couldn’t save changes/i)).toBeInTheDocument()
  })

  // Sprawdza przekierowanie na pulpit główny "/" po pomyślnym usunięciu projektu przez właściciela.
  it('navigates back to / after owner deletes the project', async () => {
    const user = userEvent.setup()
    renderProjectRoute()

    await user.click(await screen.findByRole('button', { name: 'Delete project' }))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: 'Delete project' }))

    await waitFor(() => {
      expect(screen.getByText('Home Route')).toBeInTheDocument()
    })
  })
})
