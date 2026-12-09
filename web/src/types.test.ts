import { describe, expect, it } from 'vitest'
import {
  ALL_PERMISSIONS,
  COLUMN_COLORS,
  DEFAULT_AGENT_MODEL,
  DEFAULT_AGENT_TEMPERATURE,
  DEFAULT_BOARD_COLUMNS,
  DEFAULT_MEMBER_PERMISSIONS,
  PERMISSION_BITS,
  RUN_COLOR,
  hasPerm,
  isActive,
  type Project,
} from './types'

/**
 * Testy kontraktów typów i stałych (types.ts) względem modeli domenowych backendu (Entities.cs).
 * Co testują: paletę 8 kolorów kolumn, zgodność przesunięć bitowych ProjectPermission z flagami C#,
 * domyślne kolumny/model/temperaturę agenta, mapowanie kolorów RunStatus oraz funkcje hasPerm i isActive.
 * Po co są: wykrywają natychmiast rozbieżność kontraktów między frontendem TypeScript a backendem .NET.
 */
describe('types & Entities.cs contracts', () => {
  // Sprawdza zgodność listy kolorów kolumn/ról z dozwolonymi wartościami w ColumnEndpoints i RoleEndpoints.
  it('keeps the 8 column colors synced with backend ColumnEndpoints/RoleEndpoints', () => {
    expect(COLUMN_COLORS).toEqual([
      'gray',
      'blue',
      'yellow',
      'teal',
      'violet',
      'red',
      'orange',
      'pink',
    ])
  })

  // Sprawdza unikalność przesunięć bitowych uprawnień (1<<0 .. 1<<10) oraz zgodność maski DefaultMember.
  it('matches ProjectPermission [Flags] bitmask shifts and DefaultMember mask in Entities.cs', () => {
    expect(PERMISSION_BITS.CreateTasks).toBe(1 << 0)
    expect(PERMISSION_BITS.ManageRoles).toBe(1 << 10)
    const uniqueBits = new Set(Object.values(PERMISSION_BITS))
    expect(uniqueBits.size).toBe(ALL_PERMISSIONS.length)

    const defaultMask = DEFAULT_MEMBER_PERMISSIONS.reduce((acc, p) => acc | PERMISSION_BITS[p], 0)
    expect(defaultMask).toBe((1 << 0) | (1 << 1) | (1 << 2) | (1 << 5))
  })

  it('mirrors BoardColumn.Defaults and Agent defaults from Entities.cs', () => {
    expect(DEFAULT_BOARD_COLUMNS).toEqual([
      { name: 'To Do', color: 'gray', position: 1, isReviewTarget: false },
      { name: 'In Progress', color: 'blue', position: 2, isReviewTarget: false },
      { name: 'In Review', color: 'yellow', position: 3, isReviewTarget: true },
      { name: 'Done', color: 'teal', position: 4, isReviewTarget: false },
    ])
    expect(DEFAULT_AGENT_MODEL).toBe('llama3.1')
    expect(DEFAULT_AGENT_TEMPERATURE).toBe(0.2)
  })

  it('defines badge colors for all string-converted RunStatus enum values', () => {
    expect(Object.keys(RUN_COLOR)).toEqual(['Queued', 'Running', 'Succeeded', 'Failed'])
  })

  // Testy pomocnika RBAC hasPerm (właściciel ma zawsze pełny dostęp, pozostali zgodnie z listą permissions).
  describe('hasPerm', () => {
    it('returns false when project is undefined', () => {
      expect(hasPerm(undefined, 'CreateTasks')).toBe(false)
    })

    it('grants all permissions to project owners', () => {
      const ownerProject: Project = {
        id: 'p1',
        name: 'Owned',
        hasGitHubToken: false,
        isOwner: true,
        permissions: [],
      }
      for (const perm of ALL_PERMISSIONS) {
        expect(hasPerm(ownerProject, perm)).toBe(true)
      }
    })

    it('checks exact permission membership for non-owners', () => {
      const memberProject: Project = {
        id: 'p2',
        name: 'Shared',
        hasGitHubToken: false,
        isOwner: false,
        permissions: ['CreateTasks', 'MoveTasks'],
      }
      expect(hasPerm(memberProject, 'CreateTasks')).toBe(true)
      expect(hasPerm(memberProject, 'MoveTasks')).toBe(true)
      expect(hasPerm(memberProject, 'DeleteTasks')).toBe(false)
      expect(hasPerm(memberProject, 'ManageRoles')).toBe(false)
    })
  })

  // Testy pomocnika isActive określającego, czy uruchomienie nadal trwa (Queued lub Running).
  describe('isActive', () => {
    it('returns true only for Queued and Running runs', () => {
      expect(isActive({ status: 'Queued' })).toBe(true)
      expect(isActive({ status: 'Running' })).toBe(true)
      expect(isActive({ status: 'Succeeded' })).toBe(false)
      expect(isActive({ status: 'Failed' })).toBe(false)
      expect(isActive(undefined)).toBe(false)
      expect(isActive(null)).toBe(false)
    })
  })
})
