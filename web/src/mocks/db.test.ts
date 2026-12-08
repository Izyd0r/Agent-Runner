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

describe('AppDb.cs referential integrity & Entities.cs contracts', () => {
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

  it('rejects deleting a populated column without moveTo (DeleteBehavior.NoAction)', async () => {
    await expect(
      api(`/projects/${DEMO_PROJECT_ID}/columns/${COL_TODO_ID}`, { method: 'DELETE' }),
    ).rejects.toThrow('moveTo is required when the column has tasks')
  })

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
