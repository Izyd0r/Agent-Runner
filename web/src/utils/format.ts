import type { OllamaModel, RunLog } from '../types'

/**
 * Formats remaining session time in milliseconds as zero-padded MM:SS.
 * Negative values are clamped to 00:00.
 */
export function formatRemaining(ms: number): string {
  const totalSec = Math.max(0, Math.ceil(ms / 1000))
  const mins = Math.floor(totalSec / 60)
  const secs = totalSec % 60
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
}

/**
 * Formats an elapsed run duration between startIso and endIso (or nowMs).
 * Returns '—' when startIso is missing, and clamps clock skew to '0s'.
 */
export function formatDuration(
  startIso?: string,
  endIso?: string | null,
  nowMs: number = Date.now(),
): string {
  if (!startIso) return '—'
  const start = new Date(startIso).getTime()
  const end = endIso ? new Date(endIso).getTime() : nowMs
  const totalSec = Math.max(0, Math.round((end - start) / 1000))
  const mins = Math.floor(totalSec / 60)
  const secs = totalSec % 60
  return mins > 0 ? `${mins}m ${secs}s` : `${secs}s`
}

/**
 * Formats Ollama model byte size as MB or 1-decimal GB.
 * Returns empty string for 0 or falsy values.
 */
export function formatBytes(bytes: number): string {
  if (!bytes || bytes <= 0) return ''
  const gb = bytes / 1024 ** 3
  return gb >= 1 ? `${gb.toFixed(1)} GB` : `${Math.round(bytes / 1024 ** 2)} MB`
}

/**
 * Splits prefixed assignee selector value ('a:<id>' or 'u:<id>') into mutually
 * exclusive assignee fields matching TaskEndpoints.cs validation.
 */
export function parseAssignee(value: string): {
  assigneeUserId: string | null
  assigneeAgentId: string | null
} {
  return {
    assigneeUserId: value.startsWith('u:') && value.length > 2 ? value.slice(2) : null,
    assigneeAgentId: value.startsWith('a:') && value.length > 2 ? value.slice(2) : null,
  }
}

export interface RunTelemetry {
  steps: number
  promptTokens: number
  generatedTokens: number
  toolCalls: number
}

const STEP_LOG_REGEX = /^step (\d+): ~(\d+)\/\d+ prompt tokens, (\d+) generated/

/**
 * Extracts step count, accumulated token counts, and tool-call count from
 * AgentRunner.cs formatted log entries.
 */
export function parseRunTelemetry(logs: Pick<RunLog, 'kind' | 'message'>[]): RunTelemetry {
  let steps = 0
  let promptTokens = 0
  let generatedTokens = 0
  let toolCalls = 0
  for (const l of logs) {
    if (l.kind === 'tool_call') toolCalls++
    const m = l.message.match(STEP_LOG_REGEX)
    if (m) {
      steps = Math.max(steps, Number(m[1]))
      promptTokens += Number(m[2])
      generatedTokens += Number(m[3])
    }
  }
  return { steps, promptTokens, generatedTokens, toolCalls }
}

/**
 * Builds Mantine Select options for local Ollama models, prepending a fallback
 * label when an existing agent references a model that is not pulled locally.
 */
export function buildModelSelectOptions(
  models: OllamaModel[],
  currentValue?: string,
): { value: string; label: string }[] {
  const items = models.map(m => {
    const meta = [m.parameterSize, formatBytes(m.sizeBytes)].filter(Boolean).join(' · ')
    return {
      value: m.name,
      label: meta ? `${m.name} (${meta})` : m.name,
    }
  })
  if (currentValue && !items.some(i => i.value === currentValue)) {
    items.unshift({ value: currentValue, label: `${currentValue} (not found locally)` })
  }
  return items
}
