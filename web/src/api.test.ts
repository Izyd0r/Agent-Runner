import { describe, expect, it, vi } from 'vitest'
import { http, HttpResponse } from 'msw'
import { server } from './mocks/server'
import {
  api,
  getExpiresAt,
  getToken,
  login,
  logout,
  refreshSession,
  resetRefreshThrottle,
  setSession,
} from './api'

describe('api client', () => {
  it('stores token, emits auth-changed on login, and clears on logout', async () => {
    const listener = vi.fn()
    window.addEventListener('auth-changed', listener)

    await login('jane@agenthub.dev', 'password123')
    expect(getToken()).toBe('mock-token-user-jane')
    expect(getExpiresAt()).toBeGreaterThan(Date.now())
    expect(listener).toHaveBeenCalledTimes(1)

    logout()
    expect(getToken()).toBeNull()
    expect(getExpiresAt()).toBeNull()
    expect(listener).toHaveBeenCalledTimes(2)

    window.removeEventListener('auth-changed', listener)
  })

  it('attaches Authorization Bearer header when token is set', async () => {
    let seenAuth: string | null = null
    server.use(
      http.get('/api/check-auth', ({ request }) => {
        seenAuth = request.headers.get('authorization')
        return HttpResponse.json({ ok: true })
      }),
    )

    setSession({ accessToken: 'secret-jwt', expiresIn: 3600 })
    const res = await api<{ ok: boolean }>('/check-auth')
    expect(res).toEqual({ ok: true })
    expect(seenAuth).toBe('Bearer secret-jwt')
  })

  it('logs out automatically on 401 from protected endpoints', async () => {
    server.use(
      http.get('/api/projects', () => new HttpResponse('Token expired', { status: 401 })),
    )

    setSession({ accessToken: 'expired-jwt', expiresIn: 3600 })
    await expect(api('/projects')).rejects.toThrow('Token expired')
    expect(getToken()).toBeNull()
  })

  it('parses ProblemDetails JSON titles and plain text errors', async () => {
    server.use(
      http.get('/api/problem', () => HttpResponse.json({ detail: 'Git sync failed' }, { status: 502 })),
      http.get('/api/plain', () => new HttpResponse('Name is required', { status: 400 })),
    )

    await expect(api('/problem')).rejects.toThrow('Git sync failed')
    await expect(api('/plain')).rejects.toThrow('Name is required')
  })

  it('returns undefined on 204 No Content responses', async () => {
    server.use(http.delete('/api/item', () => new HttpResponse(null, { status: 204 })))
    const result = await api('/item', { method: 'DELETE' })
    expect(result).toBeUndefined()
  })

  it('throttles refreshSession calls based on minIntervalMs', async () => {
    let calls = 0
    server.use(
      http.post('/api/auth/refresh', () => {
        calls += 1
        return HttpResponse.json({
          accessToken: `refreshed-${calls}`,
          refreshToken: 'mock-refresh',
          expiresIn: 3600,
        })
      }),
    )

    setSession({ accessToken: 'init', refreshToken: 'mock-refresh', expiresIn: 3600 })

    // Immediately throttled because setSession just updated lastRefreshAt
    expect(await refreshSession(15_000)).toBe(false)
    expect(calls).toBe(0)

    // Forced refresh with minIntervalMs = 0 bypasses throttle
    expect(await refreshSession(0)).toBe(true)
    expect(calls).toBe(1)
    expect(getToken()).toBe('refreshed-1')

    // After resetting throttle, 15s refresh succeeds
    resetRefreshThrottle()
    expect(await refreshSession(15_000)).toBe(true)
    expect(calls).toBe(2)
  })
})
