import { describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen } from '@testing-library/react'
import { Route, Routes } from 'react-router-dom'
import Layout from './Layout'
import { renderWithProviders, seedAuthSession } from './test/render'
import { getToken } from './api'

/**
 * Testy komponentowe powłoki aplikacji (Layout) i cyklu życia sesji użytkownika.
 * Co testują: wyświetlanie danych konta w nagłówku, zmianę kolorów licznika sesji przy progach 5 min (warning)
 * i 1 min (critical), automatyczne wylogowanie po wygaśnięciu tokena oraz przedłużenie sesji przy aktywności.
 * Po co są: używają sztucznego zegara (vi.useFakeTimers), aby niezawodnie przetestować logikę wygasania sesji bez czekania 60 minut.
 */
describe('Layout shell & session lifecycle', () => {
  // Sprawdza wyświetlenie nazwy użytkownika, inicjałów w awatarze oraz normalnego stanu timera sesji.
  it('renders user display name, initials, and normal session countdown badge', async () => {
    renderWithProviders(
      <Layout>
        <div>Dashboard Content</div>
      </Layout>,
      { authenticated: true },
    )

    expect(await screen.findByText('Jane Doe')).toBeInTheDocument()
    expect(screen.getByText('JA')).toBeInTheDocument()
    expect(screen.getByText('Dashboard Content')).toBeInTheDocument()

    const timer = screen.getByTestId('session-timer')
    expect(timer).toHaveAttribute('data-severity', 'normal')
  })

  // Sprawdza progi wizualne licznika czasu sesji: normal -> warning (<=5m) -> critical (<=1m).
  it('switches countdown badge severity at warning (<=5m) and critical (<=1m) thresholds', () => {
    vi.useFakeTimers()
    try {
      seedAuthSession(6 * 60) // 6 minutes
      renderWithProviders(
        <Routes>
          <Route path="/" element={<Layout><div>Body</div></Layout>} />
          <Route path="/auth" element={<div>Login Screen</div>} />
        </Routes>,
        { route: '/' },
      )

      expect(screen.getByTestId('session-timer')).toHaveAttribute('data-severity', 'normal')

      act(() => {
        vi.advanceTimersByTime(61_000) // ~4m59s left
      })
      expect(screen.getByTestId('session-timer')).toHaveAttribute('data-severity', 'warning')

      act(() => {
        vi.advanceTimersByTime(4 * 60_000) // ~59s left
      })
      expect(screen.getByTestId('session-timer')).toHaveAttribute('data-severity', 'critical')
    } finally {
      vi.useRealTimers()
    }
  })

  // Sprawdza wyczyszczenie tokena i przekierowanie do /auth natychmiast po upływie czasu wygaśnięcia.
  it('logs out automatically and redirects to /auth when session expires', () => {
    vi.useFakeTimers()
    try {
      seedAuthSession(2) // 2 seconds left
      renderWithProviders(
        <Routes>
          <Route path="/" element={<Layout><div>Protected</div></Layout>} />
          <Route path="/auth" element={<div>Login Redirected</div>} />
        </Routes>,
        { route: '/' },
      )

      expect(getToken()).not.toBeNull()

      act(() => {
        vi.advanceTimersByTime(3_000)
      })

      expect(getToken()).toBeNull()
      expect(screen.getByText('Login Redirected')).toBeInTheDocument()
    } finally {
      vi.useRealTimers()
    }
  })

  // Sprawdza resetowanie wizualnego odliczania sesji do 60:00 po zdarzeniu aktywności użytkownika (pointerdown).
  it('extends visual session timer on pointerdown activity', () => {
    vi.useFakeTimers()
    try {
      seedAuthSession(120) // 2m left (warning)
      renderWithProviders(
        <Layout>
          <div>Body</div>
        </Layout>,
      )

      expect(screen.getByTestId('session-timer')).toHaveAttribute('data-severity', 'warning')

      act(() => {
        fireEvent.pointerDown(window)
      })

      expect(screen.getByTestId('session-timer')).toHaveAttribute('data-severity', 'normal')
      expect(screen.getByTestId('session-timer')).toHaveTextContent('60:00')
    } finally {
      vi.useRealTimers()
    }
  })
})
