import { describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import RunLogModal from './RunLogModal'
import { renderWithProviders } from './test/render'
import {
  AGENT_BACKEND_ID,
  DEMO_PROJECT_ID,
  RUN_DONE_ID,
  TASK_AUTH_ID,
  mockDb,
} from './mocks/db'
import { server } from './mocks/server'
import type { Run } from './types'

/**
 * Testy komponentowe modalu podglądu logów uruchomienia agenta (RunLogModal).
 * Co testują: prezentację telemetrii (kroki, tokeny wejścia/wyjścia, liczba wywołań narzędzi), link do PR,
 * przełącznik kolejnych prób (attempts), stan oczekiwania bez logów oraz przyrostowe odpytywanie ?after=<lastId>.
 * Po co są: weryfikują kluczowy mechanizm obserwacji pracy agenta na żywo bez duplikowania wpisów logów.
 */
describe('RunLogModal & incremental log polling', () => {
  // Sprawdza poprawne obliczenie sum tokenów, liczby kroków/narzędzi, nazwę gałęzi i link do Pull Requesta.
  it('renders telemetry totals, branch code, PR link, and log entries for a completed run', async () => {
    const agents = mockDb.agentsByProject[DEMO_PROJECT_ID]
    const taskRuns = mockDb.runsByProject[DEMO_PROJECT_ID]

    renderWithProviders(
      <RunLogModal
        projectId={DEMO_PROJECT_ID}
        runId={RUN_DONE_ID}
        taskRuns={taskRuns}
        agents={agents}
        onSelectRun={vi.fn()}
        onClose={vi.fn()}
      />,
      { authenticated: true },
    )

    expect(await screen.findByText('Succeeded')).toBeInTheDocument()
    expect(await screen.findByText('5 log entries')).toBeInTheDocument()
    expect(screen.getByText('2 steps · 1 tools')).toBeInTheDocument()
    expect(screen.getByText('5,570 / 600')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Open PR ↗' })).toHaveAttribute(
      'href',
      'https://github.com/acme/agenthub-core/pull/42',
    )
    expect(screen.queryByLabelText('Select run attempt')).not.toBeInTheDocument()
  })

  // Sprawdza pojawienie się selektora prób (attempt switcher) wyłącznie przy wielu uruchomieniach tego samego zadania.
  it('shows attempt switcher only when taskRuns has multiple attempts', async () => {
    const agents = mockDb.agentsByProject[DEMO_PROJECT_ID]
    const secondRun: Run = {
      id: 'eeee2222-2222-4222-8222-222222222222',
      taskId: TASK_AUTH_ID,
      agentId: AGENT_BACKEND_ID,
      status: 'Failed',
      startedAt: new Date(Date.now() - 200_000).toISOString(),
      finishedAt: new Date(Date.now() - 150_000).toISOString(),
      branch: 'agent/cccc1111/try-1',
      pullRequestUrl: null,
    }
    const taskRuns = [...mockDb.runsByProject[DEMO_PROJECT_ID], secondRun]

    renderWithProviders(
      <RunLogModal
        projectId={DEMO_PROJECT_ID}
        runId={RUN_DONE_ID}
        taskRuns={taskRuns}
        agents={agents}
        onSelectRun={vi.fn()}
        onClose={vi.fn()}
      />,
      { authenticated: true },
    )

    expect(await screen.findByRole('combobox', { name: 'Select run attempt' })).toBeInTheDocument()
  })

  // Sprawdza komunikat "Waiting for output…" zanim agent zapisze pierwszy wpis w logach.
  it('shows empty waiting state when a run has no logs yet', async () => {
    const emptyRunId = 'eeee3333-3333-4333-8333-333333333333'
    mockDb.runsByProject[DEMO_PROJECT_ID].push({
      id: emptyRunId,
      taskId: TASK_AUTH_ID,
      agentId: AGENT_BACKEND_ID,
      status: 'Queued',
      startedAt: new Date().toISOString(),
      finishedAt: null,
    })
    mockDb.logsByRun[emptyRunId] = []

    renderWithProviders(
      <RunLogModal
        projectId={DEMO_PROJECT_ID}
        runId={emptyRunId}
        taskRuns={[]}
        agents={mockDb.agentsByProject[DEMO_PROJECT_ID]}
        onSelectRun={vi.fn()}
        onClose={vi.fn()}
      />,
      { authenticated: true },
    )

    expect(await screen.findByText('Waiting for output…')).toBeInTheDocument()
  })

  // Sprawdza, czy kolejne odpytania używają kursora ?after=<lastId> i dopisują nowe logi bez duplikatów.
  it('appends incremental logs using ?after=<lastId> without duplicating entries', async () => {
    const liveRunId = 'eeee4444-4444-4444-8444-444444444444'
    const seenAfter: number[] = []
    let pollCount = 0

    server.use(
      http.get(`/api/projects/${DEMO_PROJECT_ID}/runs/${liveRunId}`, () => {
        pollCount += 1
        return HttpResponse.json({
          id: liveRunId,
          taskId: TASK_AUTH_ID,
          agentId: AGENT_BACKEND_ID,
          status: pollCount >= 2 ? 'Succeeded' : 'Running',
          startedAt: new Date().toISOString(),
          finishedAt: pollCount >= 2 ? new Date().toISOString() : null,
          branch: 'agent/live/try-1',
        })
      }),
      http.get(`/api/projects/${DEMO_PROJECT_ID}/runs/${liveRunId}/logs`, ({ request }) => {
        const after = Number(new URL(request.url).searchParams.get('after') ?? 0)
        seenAfter.push(after)
        const all = [
          { id: 10, runId: liveRunId, kind: 'info', message: 'First batch log', at: new Date().toISOString() },
          { id: 11, runId: liveRunId, kind: 'message', message: 'Final batch log', at: new Date().toISOString() },
        ]
        if (after === 0) return HttpResponse.json([all[0]])
        return HttpResponse.json(all.filter(l => l.id > after))
      }),
    )

    renderWithProviders(
      <RunLogModal
        projectId={DEMO_PROJECT_ID}
        runId={liveRunId}
        taskRuns={[]}
        agents={mockDb.agentsByProject[DEMO_PROJECT_ID]}
        onSelectRun={vi.fn()}
        onClose={vi.fn()}
      />,
      { authenticated: true },
    )

    expect(await screen.findByText('First batch log')).toBeInTheDocument()

    await waitFor(
      () => {
        expect(screen.getByText('Final batch log')).toBeInTheDocument()
      },
      { timeout: 5000 },
    )

    expect(screen.getAllByText('First batch log')).toHaveLength(1)
    expect(seenAfter).toContain(0)
    expect(seenAfter).toContain(10)
  })
})
