import {
  ALL_PERMISSIONS,
  DEFAULT_BOARD_COLUMNS,
  DEFAULT_MEMBER_PERMISSIONS,
  type Agent,
  type BoardColumn,
  type Member,
  type ModelsResponse,
  type Project,
  type ProjectPermission,
  type ProjectRoleDto,
  type Run,
  type RunLog,
  type Task,
} from '../types'
import type { Me } from '../AccountModal'

export interface MockUser extends Me {
  password: string
}

export interface MockDb {
  users: MockUser[]
  activeUserId: string
  projects: Project[]
  columnsByProject: Record<string, BoardColumn[]>
  tasksByProject: Record<string, Task[]>
  agentsByProject: Record<string, Agent[]>
  membersByProject: Record<string, Member[]>
  rolesByProject: Record<string, ProjectRoleDto[]>
  runsByProject: Record<string, Run[]>
  logsByRun: Record<string, RunLog[]>
  modelsResponse: ModelsResponse
  nextLogId: number
  idCounter: number
}

export const DEMO_PROJECT_ID = '11111111-1111-4111-8111-111111111111'
export const SECOND_PROJECT_ID = '22222222-2222-4222-8222-222222222222'
export const COL_TODO_ID = 'aaaa1111-1111-4111-8111-111111111111'
export const COL_PROGRESS_ID = 'aaaa2222-2222-4222-8222-222222222222'
export const COL_REVIEW_ID = 'aaaa3333-3333-4333-8333-333333333333'
export const COL_DONE_ID = 'aaaa4444-4444-4444-8444-444444444444'
export const AGENT_BACKEND_ID = 'bbbb1111-1111-4111-8111-111111111111'
export const AGENT_QA_ID = 'bbbb2222-2222-4222-8222-222222222222'
export const TASK_AUTH_ID = 'cccc1111-1111-4111-8111-111111111111'
export const TASK_BOARD_ID = 'cccc2222-2222-4222-8222-222222222222'
export const TASK_DOCS_ID = 'cccc3333-3333-4333-8333-333333333333'
export const ROLE_MEMBER_ID = 'dddd1111-1111-4111-8111-111111111111'
export const ROLE_VIEWER_ID = 'dddd2222-2222-4222-8222-222222222222'
export const RUN_DONE_ID = 'eeee1111-1111-4111-8111-111111111111'
export const USER_JANE_ID = 'user-jane'
export const USER_ALEX_ID = 'user-alex'
export const USER_SAM_ID = 'user-sam'

export function createSeedDb(): MockDb {
  const now = Date.now()
  const startedAt = new Date(now - 95_000).toISOString()
  const finishedAt = new Date(now - 12_000).toISOString()

  return {
    activeUserId: USER_JANE_ID,
    nextLogId: 6,
    idCounter: 100,
    users: [
      {
        id: USER_JANE_ID,
        email: 'jane@agenthub.dev',
        password: 'password123',
        displayName: 'Jane Doe',
        gitHubUsername: 'janedoe',
        roleTitle: 'Staff Engineer',
      },
      {
        id: USER_ALEX_ID,
        email: 'alex@agenthub.dev',
        password: 'password123',
        displayName: 'Alex Rivera',
        gitHubUsername: 'arivera',
        roleTitle: 'QA Lead',
      },
      {
        id: USER_SAM_ID,
        email: 'sam@agenthub.dev',
        password: 'password123',
        displayName: 'Sam Patel',
        gitHubUsername: 'spatel',
        roleTitle: 'Frontend Engineer',
      },
    ],
    projects: [
      {
        id: DEMO_PROJECT_ID,
        name: 'AgentHub Core',
        description: 'Autonomous coding agent orchestrator with Kanban board and PR automation.',
        gitHubUrl: 'https://github.com/acme/agenthub-core',
        hasGitHubToken: true,
        isOwner: true,
        permissions: [...ALL_PERMISSIONS],
      },
      {
        id: SECOND_PROJECT_ID,
        name: 'Docs Portal',
        description: 'Public API documentation site.',
        gitHubUrl: 'https://github.com/acme/docs-portal',
        hasGitHubToken: false,
        isOwner: true,
        permissions: [...ALL_PERMISSIONS],
      },
    ],
    columnsByProject: {
      // Mirrors BoardColumn.Defaults(Guid projectId) in Entities.cs
      [DEMO_PROJECT_ID]: [
        { id: COL_TODO_ID, name: 'To Do', color: 'gray', position: 1, isReviewTarget: false },
        { id: COL_PROGRESS_ID, name: 'In Progress', color: 'blue', position: 2, isReviewTarget: false },
        { id: COL_REVIEW_ID, name: 'In Review', color: 'yellow', position: 3, isReviewTarget: true },
        { id: COL_DONE_ID, name: 'Done', color: 'teal', position: 4, isReviewTarget: false },
      ],
      [SECOND_PROJECT_ID]: [
        { id: 'aaaa9999-1111-4111-8111-111111111111', name: 'To Do', color: 'gray', position: 1, isReviewTarget: false },
      ],
    },
    tasksByProject: {
      [DEMO_PROJECT_ID]: [
        {
          id: TASK_AUTH_ID,
          projectId: DEMO_PROJECT_ID,
          columnId: COL_REVIEW_ID,
          position: 1,
          title: 'Add password reset endpoint',
          description: 'Implement forgot-password and reset-password flows without email enumeration.',
          assigneeUserId: null,
          assigneeAgentId: AGENT_BACKEND_ID,
          createdAt: new Date(now - 3 * 3600_000).toISOString(),
        },
        {
          id: TASK_BOARD_ID,
          projectId: DEMO_PROJECT_ID,
          columnId: COL_TODO_ID,
          position: 1,
          title: 'Add unit tests for telemetry parser',
          description: 'Cover token accumulation, tool calls, and malformed step lines.',
          assigneeUserId: null,
          assigneeAgentId: AGENT_QA_ID,
          createdAt: new Date(now - 2 * 3600_000).toISOString(),
        },
        {
          id: TASK_DOCS_ID,
          projectId: DEMO_PROJECT_ID,
          columnId: COL_PROGRESS_ID,
          position: 1,
          title: 'Audit RBAC role defaults',
          description: 'Verify newly invited members receive the default Member role.',
          assigneeUserId: USER_ALEX_ID,
          assigneeAgentId: null,
          createdAt: new Date(now - 3600_000).toISOString(),
        },
      ],
      [SECOND_PROJECT_ID]: [],
    },
    agentsByProject: {
      [DEMO_PROJECT_ID]: [
        {
          id: AGENT_BACKEND_ID,
          projectId: DEMO_PROJECT_ID,
          name: 'Backend Engineer',
          model: 'qwen2.5-coder:14b',
          systemPrompt: 'You are a careful ASP.NET Core engineer. Write minimal, tested changes.',
          temperature: 0.2,
        },
        {
          id: AGENT_QA_ID,
          projectId: DEMO_PROJECT_ID,
          name: 'QA Engineer',
          model: 'llama3.1:8b',
          systemPrompt: 'You write thorough Vitest, Cypress, and Playwright tests.',
          temperature: 0.1,
        },
      ],
      [SECOND_PROJECT_ID]: [],
    },
    rolesByProject: {
      [DEMO_PROJECT_ID]: [
        {
          id: ROLE_MEMBER_ID,
          name: 'Member',
          color: 'blue',
          isDefault: true,
          permissions: [...DEFAULT_MEMBER_PERMISSIONS],
        },
        {
          id: ROLE_VIEWER_ID,
          name: 'Viewer',
          color: 'gray',
          isDefault: false,
          permissions: [],
        },
      ],
      [SECOND_PROJECT_ID]: [],
    },
    membersByProject: {
      [DEMO_PROJECT_ID]: [
        {
          userId: USER_JANE_ID,
          email: 'jane@agenthub.dev',
          displayName: 'Jane Doe',
          isOwner: true,
          roleId: null,
          roleName: 'Owner',
          roleColor: 'teal',
        },
        {
          userId: USER_ALEX_ID,
          email: 'alex@agenthub.dev',
          displayName: 'Alex Rivera',
          isOwner: false,
          roleId: ROLE_MEMBER_ID,
          roleName: 'Member',
          roleColor: 'blue',
        },
      ],
      [SECOND_PROJECT_ID]: [
        {
          userId: USER_JANE_ID,
          email: 'jane@agenthub.dev',
          displayName: 'Jane Doe',
          isOwner: true,
          roleId: null,
          roleName: 'Owner',
          roleColor: 'teal',
        },
      ],
    },
    runsByProject: {
      [DEMO_PROJECT_ID]: [
        {
          id: RUN_DONE_ID,
          taskId: TASK_AUTH_ID,
          agentId: AGENT_BACKEND_ID,
          status: 'Succeeded',
          startedAt,
          finishedAt,
          branch: 'agent/cccc1111-add-password-reset/backend-engineer-try-1',
          pullRequestUrl: 'https://github.com/acme/agenthub-core/pull/42',
        },
      ],
      [SECOND_PROJECT_ID]: [],
    },
    logsByRun: {
      [RUN_DONE_ID]: [
        {
          id: 1,
          runId: RUN_DONE_ID,
          kind: 'info',
          message: 'Attempt #1 by Backend Engineer on branch agent/cccc1111-add-password-reset/backend-engineer-try-1 (from main)',
          at: new Date(now - 94_000).toISOString(),
        },
        {
          id: 2,
          runId: RUN_DONE_ID,
          kind: 'info',
          message: 'step 1: ~2450/16384 prompt tokens, 180 generated',
          at: new Date(now - 80_000).toISOString(),
        },
        {
          id: 3,
          runId: RUN_DONE_ID,
          kind: 'tool_call',
          message: 'read_file {"path":"AuthEndpoints.cs"}',
          at: new Date(now - 78_000).toISOString(),
        },
        {
          id: 4,
          runId: RUN_DONE_ID,
          kind: 'info',
          message: 'step 2: ~3120/16384 prompt tokens, 420 generated',
          at: new Date(now - 40_000).toISOString(),
        },
        {
          id: 5,
          runId: RUN_DONE_ID,
          kind: 'message',
          message: 'Implemented forgot-password and reset-password endpoints with unit tests.',
          at: finishedAt,
        },
      ],
    },
    modelsResponse: {
      available: true,
      models: [
        {
          name: 'qwen2.5-coder:14b',
          sizeBytes: Math.round(9.0 * 1024 ** 3),
          parameterSize: '14B',
          quantization: 'Q4_K_M',
        },
        {
          name: 'llama3.1:8b',
          sizeBytes: Math.round(4.7 * 1024 ** 3),
          parameterSize: '8B',
          quantization: 'Q4_0',
        },
      ],
    },
  }
}

export let mockDb: MockDb = createSeedDb()

export function resetMockDb(seed?: MockDb): MockDb {
  mockDb = seed ?? createSeedDb()
  return mockDb
}

export function nextGuid(prefix = '9999'): string {
  mockDb.idCounter += 1
  const n = String(mockDb.idCounter).padStart(12, '0')
  return `${prefix}0000-0000-4000-8000-${n}`
}

/** Mirrors ColumnEndpoints.EnsureColumns(db, projectId) using BoardColumn.Defaults. */
export function ensureProjectColumns(projectId: string): BoardColumn[] {
  const existing = mockDb.columnsByProject[projectId]
  if (existing && existing.length > 0) {
    return [...existing].sort((a, b) => a.position - b.position)
  }
  const seeded = DEFAULT_BOARD_COLUMNS.map((c, idx) => ({
    ...c,
    id: nextGuid(`a${idx + 1}0`),
  }))
  mockDb.columnsByProject[projectId] = seeded
  return [...seeded]
}

/** Mirrors AppDb cascade delete when a Project is removed. */
export function cascadeDeleteProject(projectId: string): void {
  const runs = mockDb.runsByProject[projectId] ?? []
  for (const r of runs) {
    delete mockDb.logsByRun[r.id]
  }
  delete mockDb.runsByProject[projectId]
  delete mockDb.tasksByProject[projectId]
  delete mockDb.columnsByProject[projectId]
  delete mockDb.agentsByProject[projectId]
  delete mockDb.membersByProject[projectId]
  delete mockDb.rolesByProject[projectId]
  mockDb.projects = mockDb.projects.filter(p => p.id !== projectId)
}

/** Mirrors AppDb DeleteBehavior.SetNull on TaskItem.AssigneeAgentId + cascade on AgentRun/RunLogs. */
export function cascadeDeleteAgent(projectId: string, agentId: string): void {
  mockDb.agentsByProject[projectId] = (mockDb.agentsByProject[projectId] ?? []).filter(
    a => a.id !== agentId,
  )
  for (const t of mockDb.tasksByProject[projectId] ?? []) {
    if (t.assigneeAgentId === agentId) t.assigneeAgentId = null
  }
  const removedRuns = (mockDb.runsByProject[projectId] ?? []).filter(r => r.agentId === agentId)
  for (const r of removedRuns) delete mockDb.logsByRun[r.id]
  mockDb.runsByProject[projectId] = (mockDb.runsByProject[projectId] ?? []).filter(
    r => r.agentId !== agentId,
  )
}

/** Mirrors AppDb cascade delete on AgentRun/AgentRunLog when a TaskItem is removed. */
export function cascadeDeleteTask(projectId: string, taskId: string): void {
  mockDb.tasksByProject[projectId] = (mockDb.tasksByProject[projectId] ?? []).filter(
    t => t.id !== taskId,
  )
  const removedRuns = (mockDb.runsByProject[projectId] ?? []).filter(r => r.taskId === taskId)
  for (const r of removedRuns) delete mockDb.logsByRun[r.id]
  mockDb.runsByProject[projectId] = (mockDb.runsByProject[projectId] ?? []).filter(
    r => r.taskId !== taskId,
  )
}

/** Mirrors AppDb DeleteBehavior.SetNull on ProjectMember.RoleId when a ProjectRole is deleted. */
export function deleteRoleWithSetNull(projectId: string, roleId: string): void {
  mockDb.rolesByProject[projectId] = (mockDb.rolesByProject[projectId] ?? []).filter(
    r => r.id !== roleId,
  )
  for (const m of mockDb.membersByProject[projectId] ?? []) {
    if (m.roleId === roleId) {
      m.roleId = null
      m.roleName = 'No Role'
      m.roleColor = 'gray'
    }
  }
}

export function makeProject(overrides: Partial<Project> = {}): Project {
  return {
    id: nextGuid('1000'),
    name: 'Sample Project',
    description: 'Project description',
    gitHubUrl: 'https://github.com/acme/sample',
    hasGitHubToken: false,
    isOwner: true,
    permissions: [...ALL_PERMISSIONS],
    ...overrides,
  }
}

export function makeTask(overrides: Partial<Task> = {}): Task {
  return {
    id: nextGuid('3000'),
    projectId: DEMO_PROJECT_ID,
    columnId: COL_TODO_ID,
    position: 1,
    title: 'Sample task',
    description: null,
    assigneeUserId: null,
    assigneeAgentId: null,
    createdAt: new Date().toISOString(),
    ...overrides,
  }
}

export function makeRole(overrides: Partial<ProjectRoleDto> = {}): ProjectRoleDto {
  return {
    id: nextGuid('4000'),
    name: 'Custom Role',
    color: 'violet',
    isDefault: false,
    permissions: ['CreateTasks'] as ProjectPermission[],
    ...overrides,
  }
}
