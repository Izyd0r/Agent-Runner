/**
 * Globalna konfiguracja środowiska testowego Vitest (`setupFiles`).
 * Co robi: rejestruje asercje `@testing-library/jest-dom`, dodaje polyfille API przeglądarkowych
 * brakujących w `jsdom` (`matchMedia`, `ResizeObserver`, `scrollTo`, `document.fonts`)
 * oraz uruchamia serwer MSW (Mock Service Worker) z czyszczeniem stanu bazy mocka i `localStorage` po każdym teście.
 */
import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterAll, afterEach, beforeAll, vi } from 'vitest'
import { server } from '../mocks/server'
import { resetMockDb } from '../mocks/db'
import { resetRefreshThrottle } from '../api'

// Mantine browser API polyfills for jsdom
Object.defineProperty(window, 'matchMedia', {
  writable: true,
  value: vi.fn().mockImplementation((query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: vi.fn(),
    removeListener: vi.fn(),
    addEventListener: vi.fn(),
    removeEventListener: vi.fn(),
    dispatchEvent: vi.fn(),
  })),
})

class ResizeObserverMock {
  observe() {}
  unobserve() {}
  disconnect() {}
}
window.ResizeObserver = ResizeObserverMock
globalThis.ResizeObserver = ResizeObserverMock

// ScrollArea viewport scrollTo polyfill
if (!Element.prototype.scrollTo) {
  Element.prototype.scrollTo = vi.fn()
}

// Mantine 9 Textarea Autosize listens to document.fonts loadingdone events
if (!('fonts' in document) || !document.fonts) {
  Object.defineProperty(document, 'fonts', {
    writable: true,
    value: {
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      ready: Promise.resolve(),
    },
  })
}

beforeAll(() => {
  server.listen()
})

afterEach(() => {
  cleanup()
  server.resetHandlers()
  resetMockDb()
  localStorage.clear()
  resetRefreshThrottle()
})

afterAll(() => {
  server.close()
})
