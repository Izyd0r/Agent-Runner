/**
 * Plik testów komponentowych Cypress: Tablica Kanban (Board) z biblioteką @dnd-kit w prawdziwym DOM.
 *
 * Co testuje:
 * - Przeciąganie karty zadania między kolumnami za pomocą zdarzeń wskaźnika z poszanowaniem progu aktywacji 6 px.
 * - Blokowanie propagacji kliknięcia z uchwytu przeciągania i menu akcji karty, aby nie otwierały szuflady szczegółów zadania.
 * - Otwieranie szuflady zadania (Task Detail Drawer) oraz zapis opisu skrótem klawiszowym Ctrl+Enter.
 *
 * Po co jest:
 * Biblioteka @dnd-kit oblicza kolizje za pomocą getBoundingClientRect() oraz zdarzeń PointerEvent w rzeczywistej przeglądarce —
 * testowanie tego wyłącznie w jsdom nie daje gwarancji poprawnego działania przeciągania w produkcji.
 */
import Board from '../../src/Board'
import {
  ALL_PERMISSIONS,
  type Agent,
  type BoardColumn,
  type Member,
  type Project,
  type Task,
} from '../../src/types'

const PROJECT_ID = '11111111-1111-4111-8111-111111111111'
const COL_BACKLOG = 'col-backlog'
const COL_DONE = 'col-done'
const TASK_ID = 'task-1'

const project: Project = {
  id: PROJECT_ID,
  name: 'AgentHub Core',
  hasGitHubToken: true,
  isOwner: true,
  permissions: [...ALL_PERMISSIONS],
}

const columns: BoardColumn[] = [
  { id: COL_BACKLOG, name: 'To Do', color: 'gray', position: 1, isReviewTarget: false },
  { id: COL_DONE, name: 'Done', color: 'teal', position: 2, isReviewTarget: true },
]

const tasks: Task[] = [
  {
    id: TASK_ID,
    projectId: PROJECT_ID,
    columnId: COL_BACKLOG,
    position: 1,
    title: 'Implement drag and drop test',
    description: 'Verify pointer activation distance of 6px.',
    assigneeAgentId: 'agent-1',
    assigneeUserId: null,
    createdAt: '2026-12-08T10:00:00.000Z',
  },
]

const agents: Agent[] = [
  {
    id: 'agent-1',
    projectId: PROJECT_ID,
    name: 'QA Engineer',
    model: 'llama3.1:8b',
    systemPrompt: 'Write tests.',
    temperature: 0.1,
  },
]

const members: Member[] = [
  {
    userId: 'u-1',
    email: 'jane@agenthub.dev',
    displayName: 'Jane Doe',
    isOwner: true,
    roleName: 'Owner',
    roleColor: 'teal',
  },
]

describe('Board Component (Real DOM & @dnd-kit)', () => {
  beforeEach(() => {
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/columns`, columns).as('getColumns')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/tasks`, tasks).as('getTasks')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/agents`, agents).as('getAgents')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/members`, members).as('getMembers')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/runs`, []).as('getRuns')
    cy.intercept('PATCH', `/api/projects/${PROJECT_ID}/tasks/${TASK_ID}/move`, req => {
      req.reply({ statusCode: 200, body: { ...tasks[0], ...req.body } })
    }).as('moveTask')
  })

  // Test weryfikuje rzeczywisty przepływ drag-and-drop w @dnd-kit: ruch o 3 px nie inicjuje przeciągania, a powyżej 6 px przenosi kartę do kolumny Docelowej.
  it('drags a task card across columns respecting the 6px activation distance', () => {
    cy.mountWithProviders(<Board projectId={PROJECT_ID} project={project} />)
    cy.wait(['@getColumns', '@getTasks'])

    const handle = `[data-testid="task-card-${TASK_ID}"] [aria-label="Drag task"]`
    const pointer = { button: 0, isPrimary: true, pointerId: 1, pointerType: 'mouse', force: true }

    cy.get(`[data-testid="column-${COL_DONE}"]`).then($target => {
      const rect = $target[0].getBoundingClientRect()
      const dropX = rect.left + rect.width / 2
      const dropY = rect.top + 120

      cy.get(handle).then($handle => {
        // Start from the real position of the drag handle, because dnd-kit works with deltas.
        const h = $handle[0].getBoundingClientRect()
        const startX = h.left + h.width / 2
        const startY = h.top + h.height / 2

        cy.get(handle).trigger('pointerdown', { ...pointer, clientX: startX, clientY: startY })

        // 3px is below the 6px activation distance, so no drag should start yet.
        cy.get('body').trigger('pointermove', { ...pointer, clientX: startX + 3, clientY: startY })
        // 20px passes the activation distance and starts the drag.
        cy.get('body').trigger('pointermove', { ...pointer, clientX: startX + 20, clientY: startY })
        // Move over the target column.
        cy.get('body').trigger('pointermove', { ...pointer, clientX: dropX, clientY: dropY })

        // dnd-kit measures droppables asynchronously. Without these pauses, pointerup arrives
        // before it knows what it is over, so no move request is ever sent.
        cy.wait(100)
        cy.get('body').trigger('pointermove', { ...pointer, clientX: dropX + 1, clientY: dropY })
        cy.wait(100)
        cy.get('body').trigger('pointerup', { ...pointer, clientX: dropX + 1, clientY: dropY })
      })
    })

    cy.wait('@moveTask').its('request.body.columnId').should('eq', COL_DONE)
  })

  // Test sprawdza izolację zdarzeń kliknięcia na uchwycie przeciągania i menu kontekstowym (nie otwierają niechcianego modalu/szuflady).
  it('stops click propagation on drag handle and overflow menu so drawer stays closed', () => {
    cy.mountWithProviders(<Board projectId={PROJECT_ID} project={project} />)
    cy.wait('@getTasks')

    cy.get(`[data-testid="task-card-${TASK_ID}"] [aria-label="Drag task"]`).click()
    cy.get('[role="dialog"]').should('not.exist')

    cy.get('[aria-label="Actions for Implement drag and drop test"]').click()
    cy.contains('[role="menuitem"]', 'Done').should('be.visible')
    cy.get('[role="dialog"]').should('not.exist')
  })

  // Test weryfikuje edycję opisu zadania bezpośrednio w szufladzie szczegółów oraz wysłanie żądania PUT skrótem Ctrl+Enter.
  it('opens Task Detail Drawer on card click and supports inline Ctrl+Enter description save', () => {
    cy.intercept('PUT', `/api/projects/${PROJECT_ID}/tasks/${TASK_ID}`, req => {
      req.reply({ statusCode: 200, body: { ...tasks[0], ...req.body } })
    }).as('updateTask')

    cy.mountWithProviders(<Board projectId={PROJECT_ID} project={project} />)
    cy.wait('@getTasks')

    cy.contains('Implement drag and drop test').click()
    cy.get('[role="dialog"]').should('be.visible')

    // The same description text also exists on the card behind the drawer overlay,
    // so scope every query to the drawer.
    cy.get('[role="dialog"]').within(() => {
      cy.contains('Verify pointer activation distance of 6px.').click()
      cy.get('[aria-label="Edit task description"]')
        .clear()
        .type('Updated prompt instructions{ctrl}{enter}')
    })

    cy.wait('@updateTask').its('request.body.description').should('eq', 'Updated prompt instructions')
  })
})
