/**
 * Plik testów komponentowych Cypress: AgentsTab (przeglądarkowy DOM + Mantine Portal).
 *
 * Co testuje:
 * - Wyszukiwalny komponent Select firmy Mantine renderowany w portalu DOM dla listy modeli Ollama.
 * - Przełączanie na ręczne wpisywanie nazwy modelu przy niedostępnej usłudze Ollama i ponowne pobranie po odświeżeniu.
 *
 * Po co jest:
 * W środowisku jsdom (Vitest) portale Mantine i interakcje myszy/klawiatury na polach Select działają w uproszczony sposób.
 * Ten zestaw weryfikuje zachowanie komponentu w prawdziwej przeglądarce z przechwytywaniem sieci przez cy.intercept().
 */
import AgentsTab from '../../src/AgentsTab'
import { ALL_PERMISSIONS, type Project } from '../../src/types'

const PROJECT_ID = '11111111-1111-4111-8111-111111111111'

const project: Project = {
  id: PROJECT_ID,
  name: 'AgentHub Core',
  hasGitHubToken: true,
  isOwner: true,
  permissions: [...ALL_PERMISSIONS],
}

describe('AgentsTab Component (Searchable Ollama Select & Offline Fallback)', () => {
  // Test sprawdza filtrowanie lokalnych modeli Ollama w rozwijanej liście Mantine i poprawność wyboru opcji.
  it('filters local Ollama models inside the Mantine searchable portal dropdown', () => {
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/agents`, []).as('getAgents')
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/agents/models`, {
      available: true,
      models: [
        { name: 'qwen2.5-coder:14b', sizeBytes: 9 * 1024 ** 3, parameterSize: '14B' },
        { name: 'deepseek-r1:8b', sizeBytes: 5 * 1024 ** 3, parameterSize: '8B' },
      ],
    }).as('getModels')

    cy.mountWithProviders(<AgentsTab projectId={PROJECT_ID} project={project} />)
    cy.wait(['@getAgents', '@getModels'])

    cy.contains('2 local').should('be.visible')

    // Mantine puts aria-label="Ollama model" on both the <input> and the dropdown listbox,
    // so a bare [aria-label] selector matches 2 elements. Target the input explicitly.
    const modelInput = 'input[aria-label="Ollama model"]'
    cy.get(modelInput).click()
    cy.get(modelInput).clear()
    cy.get(modelInput).type('deepseek')

    cy.contains('[role="option"]', 'deepseek-r1:8b (8B · 5.0 GB)').click()
    cy.get(modelInput).should('have.value', 'deepseek-r1:8b (8B · 5.0 GB)')
  })

  // Test weryfikuje degradację łagodną (graceful degradation), gdy Ollama zwraca błąd połączenia, oraz odzyskanie listy po kliknięciu Odśwież.
  it('switches to manual input when Ollama is unreachable and retries on refresh', () => {
    let calls = 0
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/agents`, [])
    cy.intercept('GET', `/api/projects/${PROJECT_ID}/agents/models`, req => {
      calls += 1
      if (calls === 1) {
        req.reply({ available: false, error: 'ECONNREFUSED', models: [] })
      } else {
        req.reply({
          available: true,
          models: [{ name: 'llama3.1:8b', sizeBytes: 4.7 * 1024 ** 3, parameterSize: '8B' }],
        })
      }
    }).as('getModels')

    cy.mountWithProviders(<AgentsTab projectId={PROJECT_ID} project={project} />)
    cy.wait('@getModels')
    cy.contains('Ollama offline').should('be.visible')

    cy.get('[aria-label="Refresh local models"]').click()
    cy.wait('@getModels')
    cy.contains('1 local').should('be.visible')
  })
})