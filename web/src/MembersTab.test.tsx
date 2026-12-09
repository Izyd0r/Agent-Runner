import { describe, expect, it } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import MembersTab from './MembersTab'
import { renderWithProviders } from './test/render'
import { DEMO_PROJECT_ID, mockDb } from './mocks/db'

const ownerProject = mockDb.projects[0]

/**
 * Testy komponentowe zakładki MembersTab oraz zarządzania niestandardowymi rolami RBAC.
 * Co testują: listę członków (z ochroną właściciela przed usunięciem), zapraszanie nowych osób (obsługa 404/409/204),
 * usuwanie członków, tworzenie ról z pogrupowanymi uprawnieniami, blokadę duplikatów nazw oraz zachowanie SetNull po usunięciu roli.
 * Po co są: zapewniają spójność UI zarządzania zespołem i uprawnieniami z regułami integralności bazy AppDb.
 */
describe('MembersTab & Custom Roles', () => {
  // Sprawdza widoczność plakietki Owner bez przycisku usunięcia oraz wyświetlanie domyślnych ról projektu.
  it('displays owner badge without remove action and shows seeded roles', async () => {
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Jane Doe')).toBeInTheDocument()
    expect(screen.getByText('Owner')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Remove jane@agenthub.dev' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Remove alex@agenthub.dev' })).toBeInTheDocument()
    expect(screen.getByText('Read-only (no write permissions)')).toBeInTheDocument()
  })

  // Sprawdza obsługę wszystkich ścieżek zapraszania: nieznany użytkownik (404), duplikat (409) i sukces (204).
  it('invites a registered user and surfaces 404/409 errors', async () => {
    const user = userEvent.setup()
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    const emailInput = await screen.findByLabelText('Invite by email')

    // 404 unregistered
    await user.type(emailInput, 'ghost@agenthub.dev')
    await user.click(screen.getByRole('button', { name: 'Add' }))
    expect(await screen.findByText('User must register first')).toBeInTheDocument()

    // 409 already a member
    await user.clear(emailInput)
    await user.type(emailInput, 'alex@agenthub.dev')
    await user.click(screen.getByRole('button', { name: 'Add' }))
    expect(await screen.findByText('Already a member')).toBeInTheDocument()

    // 204 success
    await user.clear(emailInput)
    await user.type(emailInput, 'sam@agenthub.dev')
    await user.click(screen.getByRole('button', { name: 'Add' }))
    expect(await screen.findByText('Member added')).toBeInTheDocument()
    expect(await screen.findByText('Sam Patel')).toBeInTheDocument()
  })

  it('removes a non-owner member', async () => {
    const user = userEvent.setup()
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByRole('button', { name: 'Remove alex@agenthub.dev' }))
    await waitFor(() => {
      expect(screen.queryByText('Alex Rivera')).not.toBeInTheDocument()
    })
  })

  // Sprawdza formularz nowej roli (grupy uprawnień, blokada pustego submita) oraz usunięcie utworzonej roli.
  it('creates and deletes a custom role with grouped permission checkboxes', async () => {
    const user = userEvent.setup()
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByRole('button', { name: '+ New role' }))
    const dialog = await screen.findByRole('dialog')

    expect(within(dialog).getByText('Board & Tasks')).toBeInTheDocument()
    expect(within(dialog).getByText('Agents & Runs')).toBeInTheDocument()
    expect(within(dialog).getByText('Project Admin')).toBeInTheDocument()

    const submitBtn = within(dialog).getByRole('button', { name: 'Create role' })
    expect(submitBtn).toBeDisabled()

    await user.type(within(dialog).getByLabelText(/Role name/i), 'Maintainer')
    await user.click(within(dialog).getByLabelText('Manage agents'))
    await user.click(submitBtn)

    expect(await screen.findByText('Role created')).toBeInTheDocument()
    expect((await screen.findAllByText('Maintainer')).length).toBeGreaterThanOrEqual(1)

    await user.click(screen.getByRole('button', { name: 'Delete role Maintainer' }))
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Delete role Maintainer' })).not.toBeInTheDocument()
    })
  })

  // Sprawdza obsługę błędu 409 przy próbie utworzenia roli o istniejącej już nazwie w projekcie.
  it('rejects duplicate role names per AppDb unique index (ProjectId, Name)', async () => {
    const user = userEvent.setup()
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByRole('button', { name: '+ New role' }))
    const dialog = await screen.findByRole('dialog')
    await user.type(within(dialog).getByLabelText(/Role name/i), 'Member')
    await user.click(within(dialog).getByRole('button', { name: 'Create role' }))

    expect(await screen.findByText('A role with this name already exists.')).toBeInTheDocument()
  })

  // Sprawdza, czy usunięcie roli ustawia członkowi roleId = null ("No Role"), zgodnie z DeleteBehavior.SetNull.
  it('sets assigned member roleId to null (No Role) when deleting their role (DeleteBehavior.SetNull)', async () => {
    const user = userEvent.setup()
    renderWithProviders(<MembersTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByRole('button', { name: 'Delete role Member' }))

    await waitFor(() => {
      const alex = mockDb.membersByProject[DEMO_PROJECT_ID].find(
        m => m.email === 'alex@agenthub.dev',
      )
      expect(alex?.roleId).toBeNull()
      expect(alex?.roleName).toBe('No Role')
      expect(alex?.roleColor).toBe('gray')
    })
  })
})
