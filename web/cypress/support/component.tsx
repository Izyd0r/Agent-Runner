/**
 * Konfiguracja wsparcia testów komponentowych Cypress (`cy.mountWithProviders`).
 * Co robi: rejestruje niestandardową komendę montującą komponenty React wewnątrz rzeczywistej przeglądarki
 * z dostawcami MantineProvider, Notifications, TanStack Query oraz MemoryRouter.
 */
import React from 'react'
import { mount, type MountOptions, type MountReturn } from 'cypress/react'
import { MantineProvider, createTheme } from '@mantine/core'
import { Notifications } from '@mantine/notifications'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import '@mantine/core/styles.css'
import '@mantine/notifications/styles.css'

const theme = createTheme({
  primaryColor: 'teal',
  defaultRadius: 'xs',
  headings: { fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace' },
})

declare global {
  namespace Cypress {
    interface Chainable {
      mountWithProviders(
        component: React.ReactNode,
        options?: MountOptions & { route?: string },
      ): Cypress.Chainable<MountReturn>
    }
  }
}

Cypress.Commands.add('mountWithProviders', (component, options = {}) => {
  const { route = '/', ...mountOptions } = options
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return mount(
    <MantineProvider theme={theme} defaultColorScheme="dark">
      <Notifications />
      <QueryClientProvider client={queryClient}>
        <MemoryRouter initialEntries={[route]}>{component}</MemoryRouter>
      </QueryClientProvider>
    </MantineProvider>,
    mountOptions,
  )
})
