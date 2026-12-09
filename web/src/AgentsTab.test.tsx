import { describe, expect, it } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import AgentsTab from './AgentsTab'
import { renderWithProviders } from './test/render'
import { DEMO_PROJECT_ID, mockDb } from './mocks/db'

const ownerProject = mockDb.projects[0]

/**
 * Testy komponentowe zakładki AgentsTab w Vitest + RTL + MSW.
 * Co testują: wykrywanie lokalnych modeli Ollama, tryby awaryjne (Ollama offline / brak pobranych modeli),
 * tworzenie i usuwanie agentów (z zerowaniem przypisania w zadaniach), podgląd historii uruchomień oraz bramkowanie RBAC.
 * Po co są: zapewniają, że UI agentów działa niezawodnie niezależnie od dostępności lokalnego serwera Ollama.
 */
describe('AgentsTab & Ollama model discovery', () => {
  // Sprawdza pobranie listy modeli z backendu, plakietkę "2 local" i automatyczny wybór pierwszego modelu.
  it('displays local Ollama models badge and auto-selects first model', async () => {
    renderWithProviders(<AgentsTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Backend Engineer')).toBeInTheDocument()
    expect(await screen.findByText('2 local')).toBeInTheDocument()

    const modelInput = screen.getByRole('combobox', { name: 'Ollama model' }) as HTMLInputElement
    await waitFor(() => {
      expect(modelInput.value).toContain('qwen2.5-coder:14b')
    })
  })

  // Sprawdza przejście w tryb ręcznego wpisywania nazwy modelu, gdy Ollama nie odpowiada (Connection refused).
  it('renders manual input fallback when Ollama is offline', async () => {
    mockDb.modelsResponse = { available: false, error: 'Connection refused', models: [] }
    renderWithProviders(<AgentsTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Ollama offline')).toBeInTheDocument()
    expect(screen.getByText(/Could not reach Ollama/i)).toBeInTheDocument()
  })

  // Sprawdza komunikat z instrukcją pobrania modelu (ollama pull), gdy usługa działa, ale ma 0 modeli.
  it('renders pull instructions when Ollama is online with zero models', async () => {
    mockDb.modelsResponse = { available: true, models: [] }
    renderWithProviders(<AgentsTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('0 local')).toBeInTheDocument()
    expect(screen.getByText(/No models pulled yet/i)).toBeInTheDocument()
  })

  // Sprawdza tworzenie nowego agenta oraz usunięcie istniejącego wraz z wyzerowaniem AssigneeAgentId w zadaniach.
  it('creates a new agent and deletes an existing agent', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AgentsTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await screen.findByText('2 local')
    await user.type(screen.getByLabelText('Name'), 'Security Reviewer')
    await user.click(screen.getByRole('button', { name: 'Create agent' }))

    expect(await screen.findByText('Security Reviewer')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Actions for QA Engineer' }))
    await user.click(await screen.findByRole('menuitem', { name: 'Delete agent' }))

    await waitFor(() => {
      expect(screen.queryByText('QA Engineer')).not.toBeInTheDocument()
    })
    // Mirrors AppDb DeleteBehavior.SetNull on TaskItem.AssigneeAgentId
    const qaTask = mockDb.tasksByProject[DEMO_PROJECT_ID].find(
      t => t.title === 'Add unit tests for telemetry parser',
    )
    expect(qaTask?.assigneeAgentId).toBeNull()
  })

  // Sprawdza otwarcie modalu historii uruchomień agenta i przejście z niego do szczegółów logów (RunLogModal).
  it('opens Run History modal for an agent and launches RunLogModal', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AgentsTab projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await screen.findByText('Backend Engineer')
    const runButtons = screen.getAllByRole('button', { name: 'Runs & logs' })
    await user.click(runButtons[0])

    const historyDialog = await screen.findByRole('dialog')
    expect(await within(historyDialog).findByText('Add password reset endpoint')).toBeInTheDocument()

    await user.click(within(historyDialog).getByRole('button', { name: 'View logs' }))
    expect(await screen.findByText('Run log')).toBeInTheDocument()
  })

  // Sprawdza ukrycie formularza tworzenia i przycisków edycji dla użytkownika bez uprawnienia ManageAgents.
  it('hides agent management controls when ManageAgents permission is missing', async () => {
    renderWithProviders(
      <AgentsTab
        projectId={DEMO_PROJECT_ID}
        project={{ ...ownerProject, isOwner: false, permissions: [] }}
      />,
      { authenticated: true },
    )

    expect(await screen.findByText('Backend Engineer')).toBeInTheDocument()
    expect(screen.queryByText('New agent')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument()
  })
})
