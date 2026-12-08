import ReactDOM from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MantineProvider, createTheme } from '@mantine/core'
import { Notifications } from '@mantine/notifications'
import '@mantine/core/styles.css'
import '@mantine/notifications/styles.css'
import AppRoutes from './AppRoutes'
import { getToken, setSession } from './api'
import { installStandaloneMockFetch } from './mocks/browserFetch'

if (import.meta.env.VITE_USE_MOCK_API !== 'false') {
  installStandaloneMockFetch()
}

// Seed a demo session automatically when opened with ?autostart=1
const params = new URLSearchParams(window.location.search)
if (params.get('autostart') === '1' && !getToken()) {
  setSession({
    accessToken: 'mock-token-user-jane',
    refreshToken: 'mock-refresh-user-jane',
    expiresIn: 3600,
  })
}

const theme = createTheme({
  primaryColor: 'teal',
  defaultRadius: 'xs',
  headings: { fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace' },
})

ReactDOM.createRoot(document.getElementById('root')!).render(
  <MantineProvider theme={theme} defaultColorScheme="dark">
    <Notifications />
    <QueryClientProvider client={new QueryClient()}>
      <BrowserRouter>
        <AppRoutes />
      </BrowserRouter>
    </QueryClientProvider>
  </MantineProvider>,
)
