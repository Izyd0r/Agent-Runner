import { describe, expect, it } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import AppRoutes from './AppRoutes'
import { renderWithProviders } from './test/render'
import { getToken } from './api'

/**
 * Testy integracyjne widoku uwierzytelniania (AuthPage) i ochrony tras (Protected w AppRoutes).
 * Co testują: przekierowanie niezalogowanych użytkowników na /auth, walidację logowania i rejestracji,
 * obsługę błędów API oraz wszystkie tryby resetowania hasła (forgot -> sent -> reset z parametrów URL).
 * Po co są: weryfikują krytyczną ścieżkę wejścia użytkownika do aplikacji i poprawność zapisu sesji w localStorage.
 */
describe('AuthPage & Protected routing', () => {
  // Sprawdza, czy wejście na "/" bez tokena przekierowuje użytkownika na ekran logowania.
  it('redirects unauthenticated users from / to /auth', async () => {
    renderWithProviders(<AppRoutes />, { route: '/' })
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  it('validates invalid email and short password on login', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, { route: '/auth' })

    await user.type(screen.getByLabelText(/Email/i), 'not-an-email')
    await user.type(screen.getByLabelText(/^Password/i), '123')
    await user.click(screen.getByRole('button', { name: 'Log in' }))

    expect(await screen.findByText('Invalid email')).toBeInTheDocument()
    expect(screen.getByText('Min 6 characters')).toBeInTheDocument()
  })

  // Sprawdza poprawne logowanie, zapis tokena w localStorage i przejście na listę projektów.
  it('logs in with valid credentials and navigates to Projects dashboard', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, { route: '/auth' })

    await user.type(screen.getByLabelText(/Email/i), 'jane@agenthub.dev')
    await user.type(screen.getByLabelText(/^Password/i), 'password123')
    await user.click(screen.getByRole('button', { name: 'Log in' }))

    expect(await screen.findByRole('heading', { name: 'Projects' })).toBeInTheDocument()
    expect(getToken()).toBe('mock-token-user-jane')
  })

  it('shows an error notification on failed login', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, { route: '/auth' })

    await user.type(screen.getByLabelText(/Email/i), 'jane@agenthub.dev')
    await user.type(screen.getByLabelText(/^Password/i), 'wrongpass')
    await user.click(screen.getByRole('button', { name: 'Log in' }))

    expect(await screen.findByText('Invalid email or password.')).toBeInTheDocument()
  })

  // Sprawdza walidację pól rejestracji (DisplayName, zgodność haseł) oraz automatyczne zalogowanie po signup.
  it('validates registration fields and auto-logs in after signup', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, { route: '/auth' })

    await user.click(screen.getByRole('button', { name: 'Need an account?' }))
    expect(screen.getByRole('heading', { name: 'Create account' })).toBeInTheDocument()

    await user.type(screen.getByLabelText(/Email/i), 'newdev@agenthub.dev')
    await user.type(screen.getByLabelText(/^Password/i), 'secret123')
    await user.type(screen.getByLabelText(/Confirm password/i), 'mismatch')
    await user.click(screen.getByRole('button', { name: 'Create account' }))

    expect(await screen.findByText('Display name is required')).toBeInTheDocument()
    expect(screen.getByText('Passwords do not match')).toBeInTheDocument()

    await user.type(screen.getByLabelText(/Display name/i), 'New Dev')
    await user.clear(screen.getByLabelText(/Confirm password/i))
    await user.type(screen.getByLabelText(/Confirm password/i), 'secret123')
    await user.click(screen.getByRole('button', { name: 'Create account' }))

    expect(await screen.findByRole('heading', { name: 'Projects' })).toBeInTheDocument()
  })

  it('transitions forgot-password mode into sent confirmation screen', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, { route: '/auth' })

    await user.click(screen.getByRole('button', { name: 'Forgot password?' }))
    await user.type(screen.getByLabelText(/Email/i), 'jane@agenthub.dev')
    await user.click(screen.getByRole('button', { name: 'Send reset link' }))

    expect(await screen.findByRole('heading', { name: 'Check your email' })).toBeInTheDocument()
    expect(screen.getByText('jane@agenthub.dev')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Back to log in' }))
    expect(screen.getByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  // Sprawdza wejście z linku z e-maila (?mode=reset&email=...&code=...) oraz walidację braku kodu resetu.
  it('supports deep-linked password reset mode via query params', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, {
      route: '/auth?mode=reset&email=jane%40agenthub.dev&code=valid-reset-code',
    })

    expect(screen.getByRole('heading', { name: 'Set new password' })).toBeInTheDocument()
    await user.type(screen.getByLabelText(/New password/i), 'newpass123')
    await user.type(screen.getByLabelText(/Confirm password/i), 'newpass123')
    await user.click(screen.getByRole('button', { name: 'Reset password' }))

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Log in' })).toBeInTheDocument()
    })
  })

  it('shows error toast when reset mode is missing reset code', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AppRoutes />, {
      route: '/auth?mode=reset&email=jane%40agenthub.dev',
    })

    await user.type(screen.getByLabelText(/New password/i), 'newpass123')
    await user.type(screen.getByLabelText(/Confirm password/i), 'newpass123')
    await user.click(screen.getByRole('button', { name: 'Reset password' }))

    expect(await screen.findByText(/Invalid or missing reset link/i)).toBeInTheDocument()
  })
})
