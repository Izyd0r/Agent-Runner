import { describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import Board from './Board'
import { renderWithProviders } from './test/render'
import {
  COL_DONE_ID,
  COL_REVIEW_ID,
  COL_TODO_ID,
  DEMO_PROJECT_ID,
  TASK_BOARD_ID,
  USER_ALEX_ID,
  mockDb,
} from './mocks/db'
import { server } from './mocks/server'
import type { Project } from './types'

const ownerProject: Project = mockDb.projects[0]

const readOnlyProject: Project = {
  ...ownerProject,
  isOwner: false,
  permissions: [],
}

/**
 * Testy komponentowe tablicy Kanban (Board) oraz szuflady szczegółów zadania (Task Detail Drawer).
 * Co testują: renderowanie domyślnych kolumn z badge'em PR, ukrywanie akcji zapisu dla ról tylko-do-odczytu (RBAC),
 * szybkie dodawanie zadań, optymistyczne przenoszenie kart z wycofaniem (rollback) przy błędzie 500,
 * edycję tytułu w szufladzie, zarządzanie kolumnami oraz uruchamianie agenta z otwarciem RunLogModal.
 * Po co są: Board jest głównym obszarem roboczym aplikacji — testy chronią przed regresją logiki biznesowej i RBAC.
 */
describe('Board Kanban & Task Detail Drawer', () => {
  // Sprawdza sortowanie domyślnych kolumn, licznik zadań oraz oznaczenie kolumny docelowej PR (IsReviewTarget).
  it('renders BoardColumn.Defaults sorted by position with task counts and PR review badge', async () => {
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Add password reset endpoint')).toBeInTheDocument()
    const todo = screen.getByTestId(`column-${COL_TODO_ID}`)
    const review = screen.getByTestId(`column-${COL_REVIEW_ID}`)
    expect(within(todo).getByText('To Do')).toBeInTheDocument()
    expect(within(review).getByText('PR')).toBeInTheDocument()
    expect(screen.getByText(/3 tasks/)).toBeInTheDocument()
  })

  // Sprawdza ukrycie wszystkich przycisków edycji/przeciągania/uruchamiania dla użytkownika bez uprawnień.
  it('hides write actions across all 6 RBAC permissions for read-only members', async () => {
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={readOnlyProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Add password reset endpoint')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ New task' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ Add column' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+ Add task' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '▶ Run' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Drag task' })).not.toBeInTheDocument()
    expect(screen.getByText('No tasks')).toBeInTheDocument()
  })

  it('supports inline quick-add with Enter and remembers lastAssignee in localStorage', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    const todo = await screen.findByTestId(`column-${COL_TODO_ID}`)
    await user.click(within(todo).getByRole('button', { name: '+ Add task' }))

    const titleInput = within(todo).getByPlaceholderText('Task title…')
    await user.type(titleInput, 'Write Cypress DnD spec{Enter}')

    expect(await within(todo).findByText('Write Cypress DnD spec')).toBeInTheDocument()
    expect(localStorage.getItem(`lastAssignee:${DEMO_PROJECT_ID}`)).toBe('')
  })

  // Sprawdza optymistyczne przeniesienie karty do innej kolumny i automatyczny rollback wraz z powiadomieniem przy błędzie PATCH.
  it('moves a task optimistically and rolls back with error toast if PATCH fails', async () => {
    server.use(
      http.patch(`/api/projects/${DEMO_PROJECT_ID}/tasks/${TASK_BOARD_ID}/move`, () =>
        new HttpResponse('Move rejected', { status: 500 }),
      ),
    )

    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await screen.findByText('Add unit tests for telemetry parser')
    await user.click(
      screen.getByRole('button', { name: 'Actions for Add unit tests for telemetry parser' }),
    )
    await user.click(await screen.findByRole('menuitem', { name: 'Done' }))

    expect(await screen.findByText('Move rejected')).toBeInTheDocument()
    const todo = screen.getByTestId(`column-${COL_TODO_ID}`)
    const done = screen.getByTestId(`column-${COL_DONE_ID}`)
    await waitFor(() => {
      expect(within(todo).getByText('Add unit tests for telemetry parser')).toBeInTheDocument()
      expect(within(done).queryByText('Add unit tests for telemetry parser')).not.toBeInTheDocument()
    })
  })

  it('opens Task Detail Drawer with CreatedAt timestamp and edits title inline with Enter', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByText('Add unit tests for telemetry parser'))
    const drawer = await screen.findByRole('dialog')
    expect(within(drawer).getByText(/Created /)).toBeInTheDocument()

    await user.click(within(drawer).getByRole('heading', { name: 'Add unit tests for telemetry parser' }))
    const input = within(drawer).getByLabelText('Edit task title')
    await user.clear(input)
    await user.type(input, 'Updated telemetry test task{Enter}')

    const matches = await screen.findAllByText('Updated telemetry test task')
    expect(matches.length).toBeGreaterThanOrEqual(2)
  })

  it('falls back to "User" badge when an assigned member was removed (no FK on AssigneeUserId)', async () => {
    mockDb.membersByProject[DEMO_PROJECT_ID] = mockDb.membersByProject[DEMO_PROJECT_ID].filter(
      m => m.userId !== USER_ALEX_ID,
    )
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    expect(await screen.findByText('Audit RBAC role defaults')).toBeInTheDocument()
    expect(screen.getByText('User')).toBeInTheDocument()
  })

  // Sprawdza dodawanie kolumny i potwierdzenie przeniesienia zadań podczas usuwania kolumny niepustej.
  it('adds a new column and prompts confirmation when deleting a populated column', async () => {
    const confirmSpy = vi.spyOn(window, 'confirm').mockReturnValue(true)
    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await screen.findByText('To Do')
    await user.click(screen.getByRole('button', { name: '+ Add column' }))
    await user.type(screen.getByPlaceholderText('Column name'), 'QA Staging{Enter}')
    expect(await screen.findByText('QA Staging')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Actions for column To Do' }))
    await user.click(await screen.findByRole('menuitem', { name: 'Delete column' }))

    expect(confirmSpy).toHaveBeenCalledWith(expect.stringContaining('Move 1 task(s)'))
    await waitFor(() => {
      expect(screen.queryByTestId(`column-${COL_TODO_ID}`)).not.toBeInTheDocument()
    })
  })

  it('blocks deleting the last remaining column', async () => {
    mockDb.columnsByProject[DEMO_PROJECT_ID] = [mockDb.columnsByProject[DEMO_PROJECT_ID][0]]
    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    await user.click(await screen.findByRole('button', { name: 'Actions for column To Do' }))
    await user.click(await screen.findByRole('menuitem', { name: 'Delete column' }))

    expect(await screen.findByText('A board needs at least one column.')).toBeInTheDocument()
  })

  // Sprawdza wysłanie żądania uruchomienia agenta (status Queued) i natychmiastowe otwarcie RunLogModal.
  it('dispatches an agent run in Queued status (Entities.cs default) and opens RunLogModal', async () => {
    const user = userEvent.setup()
    renderWithProviders(<Board projectId={DEMO_PROJECT_ID} project={ownerProject} />, {
      authenticated: true,
    })

    const card = await screen.findByTestId(`task-card-${TASK_BOARD_ID}`)
    await user.click(within(card).getByRole('button', { name: '▶ Run' }))

    expect(await screen.findByText('Run log')).toBeInTheDocument()
    expect((await screen.findAllByText('Queued')).length).toBeGreaterThanOrEqual(1)
    expect(await screen.findByText(/Attempt #1 queued/)).toBeInTheDocument()
  })
})
