import { describe, expect, it } from 'vitest'
import { api } from '../api'
import {
  AGENT_BACKEND_ID,
  COL_TODO_ID,
  DEMO_PROJECT_ID,
  ROLE_VIEWER_ID,
  RUN_DONE_ID,
  TASK_AUTH_ID,
  mockDb,
} from './db'
import type { BoardColumn } from '../types'

/**
 * Testy spójności referencyjnej wbudowanej bazy mockującej (mocks/db.ts i handlers.ts).
 * Co testują: zgodność zachowania mock API z relacjami i regułami usuwania zdefiniowanymi w backendowym AppDb.cs:
 * leniwe tworzenie BoardColumn.Defaults, blokadę usuwania niepustej kolumny bez moveTo (NoAction),
 * kaskadowe usuwanie runów i logów przy usunięciu agenta/zadania/projektu oraz unikalny indeks nazw ról.
 * Po co są: gwarantują, że testy frontendowe i tryb demo zachowują się wiernie tak samo jak prawdziwy backend C#.
 */
describe('AppDb.cs referential integrity & Entities.cs contracts', () => {
  // Sprawdza leniwe utworzenie 4 domyślnych kolumn dopiero przy pierwszym pobraniu /columns nowego projektu.
  it('lazily seeds BoardColumn.Defaults when a new project loads /columns', async () => {
    const created = await api<{ id: string }>('/projects', {
      method: 'POST',
      body: JSON.stringify({ name: 'Fresh Repo' }),
    })

    expect(mockDb.columnsByProject[created.id]).toBeUndefined()
    const cols = await api<BoardColumn[]>(`/projects/${created.id}/columns`)
    expect(cols.map(c => c.name)).toEqual(['To Do', 'In Progress', 'In Review', 'Done'])
    expect(cols.find(c => c.isReviewTarget)?.name).toBe('In Review')
  })

  // Sprawdza odrzucenie usunięcia kolumny z zadaniami bez podania docelowej kolumny moveTo (DeleteBehavior.NoAction).
  it('rejects deleting a populated column without moveTo (DeleteBehavior.NoAction)', async () => {
    await expect(
      api(`/projects/${DEMO_PROJECT_ID}/columns/${COL_TODO_ID}`, { method: 'DELETE' }),
    ).rejects.toThrow('moveTo is required when the column has tasks')
  })

  // Sprawdza kaskadowe usunięcie runów/logów oraz ustawienie AssigneeAgentId=null po usunięciu agenta.
  it('cascades AgentRun and AgentRunLog deletion when deleting an Agent and nulls TaskItem.AssigneeAgentId', async () => {
    expect(mockDb.runsByProject[DEMO_PROJECT_ID].some(r => r.id === RUN_DONE_ID)).toBe(true)
    expect(mockDb.logsByRun[RUN_DONE_ID]?.length).toBeGreaterThan(0)

    await api(`/projects/${DEMO_PROJECT_ID}/agents/${AGENT_BACKEND_ID}`, { method: 'DELETE' })

    const authTask = mockDb.tasksByProject[DEMO_PROJECT_ID].find(t => t.id === TASK_AUTH_ID)
    expect(authTask?.assigneeAgentId).toBeNull()
    expect(mockDb.runsByProject[DEMO_PROJECT_ID].some(r => r.id === RUN_DONE_ID)).toBe(false)
    expect(mockDb.logsByRun[RUN_DONE_ID]).toBeUndefined()
  })

  it('cascades AgentRun and AgentRunLog deletion when deleting a TaskItem', async () => {
    await api(`/projects/${DEMO_PROJECT_ID}/tasks/${TASK_AUTH_ID}`, { method: 'DELETE' })
    expect(mockDb.runsByProject[DEMO_PROJECT_ID].some(r => r.id === RUN_DONE_ID)).toBe(false)
    expect(mockDb.logsByRun[RUN_DONE_ID]).toBeUndefined()
  })

  it('cascades all child records when deleting a Project', async () => {
    await api(`/projects/${DEMO_PROJECT_ID}`, { method: 'DELETE' })
    expect(mockDb.columnsByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.tasksByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.agentsByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.membersByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.rolesByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.runsByProject[DEMO_PROJECT_ID]).toBeUndefined()
    expect(mockDb.logsByRun[RUN_DONE_ID]).toBeUndefined()
  })

  // Sprawdza egzekwowanie unikalnego indeksu (ProjectId, Name) podczas aktualizacji roli.
  it('enforces unique (ProjectId, Name) index on PUT /roles/:roleId', async () => {
    await expect(
      api(`/projects/${DEMO_PROJECT_ID}/roles/${ROLE_VIEWER_ID}`, {
        method: 'PUT',
        body: JSON.stringify({
          name: 'Member',
          color: 'gray',
          permissions: [],
          isDefault: false,
        }),
      }),
    ).rejects.toThrow('A role with this name already exists.')
  })
})
