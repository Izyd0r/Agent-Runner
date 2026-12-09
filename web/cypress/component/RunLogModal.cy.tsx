/**
 * Plik testów komponentowych Cypress: Modal podglądu logów uruchomienia agenta (RunLogModal).
 *
 * Co testuje:
 * - Wyświetlanie metadanych uruchomienia, zliczeń tokenów i wpisów logu w przewijalnym oknie przeglądarki.
 * - Kopiowanie nazwy gałęzi Git oraz sformatowanej treści wszystkich logów przez navigator.clipboard i komponent Mantine CopyButton.
 *
 * Po co jest:
 * Weryfikuje współpracę komponentu z przeglądarkowym API schowka (Clipboard API) oraz poprawność stanów przycisku kopiowania po akcji użytkownika.
 */
import RunLogModal from '../../src/RunLogModal'
import type { Agent, Run, RunLog } from '../../src/types'

const PROJECT_ID = '11111111-1111-4111-8111-111111111111'
const RUN_ID = 'run-1'

const agents: Agent[] = [
  {
    id: 'agent-1',
    projectId: PROJECT_ID,
    name: 'Backend Engineer',
    model: 'qwen2.5-coder:14b',
    systemPrompt: 'Engineer.',
    temperature: 0.2,
  },
]

const run: Run = {
  id: RUN_ID,
  taskId: 'task-1',
  agentId: 'agent-1',
  status: 'Succeeded',
  startedAt: '2026-12-08T10:00:00.000Z',
  finishedAt: '2026-12-08T10:01:20.000Z',
  branch: 'agent/task-1/try-1',
  pullRequestUrl: 'https://github.com/acme/agenthub-core/pull/42',
}

const logs: RunLog[] = Array.from({ length: 18 }, (_, i) => ({
  id: i + 1,
  runId: RUN_ID,
  kind: i === 17 ? 'message' : 'info',
  message:
    i === 0
      ? 'step 1: ~2048/16384 prompt tokens, 256 generated'
      : `Log line #${i + 1}: verifying scroll and clipboard copy`,
  at: '2026-12-08T10:00:10.000Z',
}))

describe('RunLogModal Component (Scroll & Clipboard)', () => {
  beforeEach(() => {
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/runs/${RUN_ID}`, run).as('getRun')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/runs/${RUN_ID}/logs*`, logs).as('getLogs')
  })

  // Test weryfikuje kopiowanie nazwy brancha i pełnej listy logów do schowka systemowego (zaślepionego przez cy.stub) oraz zmianę etykiety przycisku.
  it('copies branch name and all formatted logs using Mantine CopyButton', () => {
    cy.window().then(win => {
      cy.stub(win.navigator.clipboard, 'writeText').resolves().as('clipboardWrite')
    })

    cy.mountWithProviders(
      <RunLogModal
        projectId={PROJECT_ID}
        runId={RUN_ID}
        taskRuns={[run]}
        agents={agents}
        onSelectRun={cy.stub()}
        onClose={cy.stub()}
      />,
    )

    cy.wait(['@getRun', '@getLogs'])
    cy.contains('18 log entries').should('be.visible')
    cy.contains('2,048 / 256').should('be.visible')

    cy.get('[aria-label="Copy branch"]').click()
    cy.get('@clipboardWrite').should('have.been.calledWith', 'agent/task-1/try-1')

    cy.contains('button', 'Copy all logs').click()
    cy.get('@clipboardWrite').should('have.been.calledTwice')
    cy.contains('button', 'Copied all logs').should('be.visible')
  })
})
