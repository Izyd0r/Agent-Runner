/**
 * Pomocniczy moduł renderowania komponentów React w testach Vitest + Testing Library.
 * Co robi: otacza testowane komponenty wszystkimi wymaganymi dostawcami kontekstu
 * (MantineProvider, Notifications, QueryClientProvider, MemoryRouter) oraz udostępnia
 * funkcję `seedAuthSession()` do inicjalizacji sesji testowej.
 */
import React from 'react'
import { render, type RenderOptions } from '@testing-library/react'
import { MantineProvider, createTheme } from '@mantine/core'
import { Notifications, notifications } from '@mantine/notifications'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, type MemoryRouterProps } from 'react-router-dom'
import { setSession } from '../api'

export const testTheme = createTheme({
  primaryColor: 'teal',
  defaultRadius: 'xs',
  headings: { fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace' },
})

export function createTestQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity },
      mutations: { retry: false },
    },
  })
}

export function seedAuthSession(ttlSeconds = 3600) {
  setSession({
    accessToken: 'mock-token-user-jane',
    refreshToken: 'mock-refresh-user-jane',
    expiresIn: ttlSeconds,
  })
}

interface CustomRenderOptions extends Omit<RenderOptions, 'wrapper'> {
  route?: string
  routerProps?: MemoryRouterProps
  queryClient?: QueryClient
  authenticated?: boolean
}

export function renderWithProviders(
  ui: React.ReactElement,
  {
    route = '/',
    routerProps,
    queryClient = createTestQueryClient(),
    authenticated = false,
    ...options
  }: CustomRenderOptions = {},
) {
  notifications.clean()
  if (authenticated) {
    seedAuthSession()
  }

  function Wrapper({ children }: { children: React.ReactNode }) {
    return (
      <MantineProvider theme={testTheme} defaultColorScheme="dark" env="test">
        <Notifications />
        <QueryClientProvider client={queryClient}>
          <MemoryRouter initialEntries={[route]} {...routerProps}>
            {children}
          </MemoryRouter>
        </QueryClientProvider>
      </MantineProvider>
    )
  }

  return {
    queryClient,
    ...render(ui, { wrapper: Wrapper, ...options }),
  }
}
