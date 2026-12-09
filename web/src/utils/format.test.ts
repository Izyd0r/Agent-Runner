import { describe, expect, it } from 'vitest'
import {
  buildModelSelectOptions,
  formatBytes,
  formatDuration,
  formatRemaining,
  parseAssignee,
  parseRunTelemetry,
} from './format'

/**
 * Testy jednostkowe czystych funkcji formatujących i parsujących (utils/format.ts).
 * Co testują: odliczanie pozostałego czasu sesji (formatRemaining), czas trwania runów (formatDuration),
 * formatowanie rozmiaru modeli (formatBytes), parsowanie przypisania u:/a: (parseAssignee),
 * agregację telemetrii z logów AgentRunnera (parseRunTelemetry) oraz budowanie opcji wyboru modelu Ollama.
 * Po co są: weryfikują poprawność obliczeń, przypadków brzegowych (np. ujemny czas, brak modelu lokalnie) i logiki UI.
 */
describe('formatRemaining', () => {
  it('pads single-digit minutes and seconds', () => {
    expect(formatRemaining(65_000)).toBe('01:05')
    expect(formatRemaining(9_000)).toBe('00:09')
  })

  it('rounds fractional seconds up with Math.ceil', () => {
    expect(formatRemaining(1_001)).toBe('00:02')
    expect(formatRemaining(59_100)).toBe('01:00')
  })

  it('clamps zero and negative values to 00:00', () => {
    expect(formatRemaining(0)).toBe('00:00')
    expect(formatRemaining(-15_000)).toBe('00:00')
  })

  it('formats full 60-minute session accurately', () => {
    expect(formatRemaining(60 * 60 * 1000)).toBe('60:00')
  })
})

// Testy formatowania czasu trwania uruchomienia agenta w sekundach oraz minutach i sekundach.
describe('formatDuration', () => {
  it('returns an em dash when startIso is missing', () => {
    expect(formatDuration(undefined)).toBe('—')
  })

  it('formats sub-minute durations in seconds', () => {
    const start = '2026-12-08T10:00:00.000Z'
    const end = '2026-12-08T10:00:42.000Z'
    expect(formatDuration(start, end)).toBe('42s')
  })

  it('formats durations of 60s or more with minutes and seconds', () => {
    const start = '2026-12-08T10:00:00.000Z'
    const end = '2026-12-08T10:02:05.000Z'
    expect(formatDuration(start, end)).toBe('2m 5s')
  })

  it('uses injected nowMs for active runs without finishedAt', () => {
    const start = '2026-12-08T10:00:00.000Z'
    const now = new Date('2026-12-08T10:01:30.000Z').getTime()
    expect(formatDuration(start, null, now)).toBe('1m 30s')
  })

  it('clamps negative clock skew to 0s', () => {
    const start = '2026-12-08T10:05:00.000Z'
    const end = '2026-12-08T10:04:50.000Z'
    expect(formatDuration(start, end)).toBe('0s')
  })
})

// Testy konwersji rozmiaru modeli LLM z bajtów na czytelne jednostki MB / GB.
describe('formatBytes', () => {
  it('returns empty string for zero or negative bytes', () => {
    expect(formatBytes(0)).toBe('')
    expect(formatBytes(-500)).toBe('')
  })

  it('formats sizes below 1 GB in rounded MB', () => {
    expect(formatBytes(512 * 1024 ** 2)).toBe('512 MB')
  })

  it('formats sizes at or above 1 GB with one decimal place', () => {
    expect(formatBytes(1024 ** 3)).toBe('1.0 GB')
    expect(formatBytes(Math.round(4.7 * 1024 ** 3))).toBe('4.7 GB')
  })
})

// Testy rozdzielania prefiksów przypisania zadania: 'a:<agentId>' vs 'u:<userId>' (wykluczających się wzajemnie).
describe('parseAssignee', () => {
  it('parses agent prefix exclusively', () => {
    expect(parseAssignee('a:agent-123')).toEqual({
      assigneeUserId: null,
      assigneeAgentId: 'agent-123',
    })
  })

  it('parses user prefix exclusively', () => {
    expect(parseAssignee('u:user-456')).toEqual({
      assigneeUserId: 'user-456',
      assigneeAgentId: null,
    })
  })

  it('returns both null for empty or unknown values', () => {
    expect(parseAssignee('')).toEqual({ assigneeUserId: null, assigneeAgentId: null })
    expect(parseAssignee('a:')).toEqual({ assigneeUserId: null, assigneeAgentId: null })
    expect(parseAssignee('x:999')).toEqual({ assigneeUserId: null, assigneeAgentId: null })
  })
})

// Testy parsera telemetrii z logów AgentRunnera (liczba kroków, suma tokenów prompt/generated, wywołania narzędzi).
describe('parseRunTelemetry', () => {
  it('accumulates max step, total prompt/generated tokens, and tool call count', () => {
    const telemetry = parseRunTelemetry([
      { kind: 'info', message: 'Attempt #1 started' },
      { kind: 'info', message: 'step 1: ~2000/16384 prompt tokens, 150 generated' },
      { kind: 'tool_call', message: 'list_files {"path":"."}' },
      { kind: 'tool_result', message: 'src/\npackage.json' },
      { kind: 'tool_call', message: 'read_file {"path":"package.json"}' },
      { kind: 'info', message: 'step 2: ~3400/16384 prompt tokens, 275 generated' },
      { kind: 'message', message: 'Done.' },
    ])

    expect(telemetry).toEqual({
      steps: 2,
      promptTokens: 5400,
      generatedTokens: 425,
      toolCalls: 2,
    })
  })

  it('returns zeroes for empty or unrecognized logs', () => {
    expect(parseRunTelemetry([])).toEqual({
      steps: 0,
      promptTokens: 0,
      generatedTokens: 0,
      toolCalls: 0,
    })
    expect(parseRunTelemetry([{ kind: 'error', message: 'step nope' }])).toEqual({
      steps: 0,
      promptTokens: 0,
      generatedTokens: 0,
      toolCalls: 0,
    })
  })
})

// Testy budowania listy opcji Select dla modeli Ollama wraz z oznaczeniem modelu brakującego lokalnie.
describe('buildModelSelectOptions', () => {
  it('formats parameter size and byte size metadata', () => {
    const opts = buildModelSelectOptions([
      { name: 'qwen2.5-coder:14b', sizeBytes: 9 * 1024 ** 3, parameterSize: '14B' },
      { name: 'tiny-model', sizeBytes: 0, parameterSize: null },
    ])
    expect(opts).toEqual([
      { value: 'qwen2.5-coder:14b', label: 'qwen2.5-coder:14b (14B · 9.0 GB)' },
      { value: 'tiny-model', label: 'tiny-model' },
    ])
  })

  it('prepends fallback option when currentValue is missing locally', () => {
    const opts = buildModelSelectOptions(
      [{ name: 'llama3.1:8b', sizeBytes: 4 * 1024 ** 3, parameterSize: '8B' }],
      'deepseek-r1:32b',
    )
    expect(opts[0]).toEqual({
      value: 'deepseek-r1:32b',
      label: 'deepseek-r1:32b (not found locally)',
    })
    expect(opts).toHaveLength(2)
  })
})
