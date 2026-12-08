import { http, HttpResponse } from 'msw'
import {
  ALL_PERMISSIONS,
  COLUMN_COLORS,
  DEFAULT_MEMBER_PERMISSIONS,
  type ProjectPermission,
} from '../types'
import {
  cascadeDeleteAgent,
  cascadeDeleteProject,
  cascadeDeleteTask,
  deleteRoleWithSetNull,
  ensureProjectColumns,
  mockDb,
  nextGuid,
} from './db'

const VALID_COLORS = new Set<string>(COLUMN_COLORS)

function toMeDto(u: (typeof mockDb.users)[number]) {
  return {
    id: u.id,
    email: u.email,
    displayName: u.displayName ?? null,
    gitHubUsername: u.gitHubUsername ?? null,
    roleTitle: u.roleTitle ?? null,
  }
}

function activeUser() {
  return mockDb.users.find(u => u.id === mockDb.activeUserId) ?? mockDb.users[0]
}

export const handlers = [
  // --- Auth ---
  http.post('/api/auth/signup', async ({ request }) => {
    const body = (await request.json()) as {
      email?: string
      password?: string
      displayName?: string
      gitHubUsername?: string
      roleTitle?: string
    }
    const email = body.email?.trim()
    if (!email || !body.password) {
      return new HttpResponse('Email and password are required.', { status: 400 })
    }
    if (!body.displayName?.trim()) {
      return new HttpResponse('Display name is required.', { status: 400 })
    }
    if (mockDb.users.some(u => u.email.toLowerCase() === email.toLowerCase())) {
      return new HttpResponse('Email is already registered.', { status: 400 })
    }
    const user = {
      id: nextGuid('u000'),
      email,
      password: body.password,
      displayName: body.displayName.trim(),
      gitHubUsername: body.gitHubUsername?.trim().replace(/^@/, '') || null,
      roleTitle: body.roleTitle?.trim() || null,
    }
    mockDb.users.push(user)
    return HttpResponse.json({ id: user.id, email: user.email, displayName: user.displayName })
  }),

  http.post('/api/auth/login', async ({ request }) => {
    const body = (await request.json()) as { email?: string; password?: string }
    const user = mockDb.users.find(
      u => u.email.toLowerCase() === body.email?.trim().toLowerCase() && u.password === body.password,
    )
    if (!user) {
      return HttpResponse.json({ title: 'Invalid email or password.' }, { status: 401 })
    }
    mockDb.activeUserId = user.id
    return HttpResponse.json({
      accessToken: `mock-token-${user.id}`,
      refreshToken: `mock-refresh-${user.id}`,
      expiresIn: 3600,
    })
  }),

  http.post('/api/auth/refresh', async () => {
    const u = activeUser()
    return HttpResponse.json({
      accessToken: `mock-token-${u.id}-refreshed`,
      refreshToken: `mock-refresh-${u.id}`,
      expiresIn: 3600,
    })
  }),

  http.post('/api/auth/forgot-password', async ({ request }) => {
    const body = (await request.json()) as { email?: string }
    if (!body.email?.trim()) {
      return new HttpResponse('Email is required.', { status: 400 })
    }
    return new HttpResponse(null, { status: 200 })
  }),

  http.post('/api/auth/reset-password', async ({ request }) => {
    const body = (await request.json()) as { email?: string; resetCode?: string; newPassword?: string }
    if (!body.email?.trim() || !body.resetCode?.trim() || !body.newPassword) {
      return new HttpResponse('Email, reset code, and new password are required.', { status: 400 })
    }
    const user = mockDb.users.find(u => u.email.toLowerCase() === body.email!.trim().toLowerCase())
    if (!user || body.resetCode === 'invalid-code') {
      return new HttpResponse('Invalid reset token.', { status: 400 })
    }
    user.password = body.newPassword
    return new HttpResponse(null, { status: 200 })
  }),

  // --- Me / Account ---
  http.get('/api/me', () => HttpResponse.json(toMeDto(activeUser()))),

  http.put('/api/me', async ({ request }) => {
    const body = (await request.json()) as {
      displayName?: string
      gitHubUsername?: string | null
      roleTitle?: string | null
    }
    if (!body.displayName?.trim()) {
      return new HttpResponse('Display name is required.', { status: 400 })
    }
    const u = activeUser()
    u.displayName = body.displayName.trim()
    u.gitHubUsername = body.gitHubUsername?.trim().replace(/^@/, '') || null
    u.roleTitle = body.roleTitle?.trim() || null
    return HttpResponse.json(toMeDto(u))
  }),

  http.post('/api/me/email', async ({ request }) => {
    const body = (await request.json()) as { newEmail?: string; currentPassword?: string }
    const u = activeUser()
    const nextEmail = body.newEmail?.trim()
    if (!nextEmail || !body.currentPassword) {
      return new HttpResponse('New email and current password are required.', { status: 400 })
    }
    if (body.currentPassword !== u.password) {
      return new HttpResponse('Current password is incorrect.', { status: 400 })
    }
    if (nextEmail.toLowerCase() === u.email.toLowerCase()) {
      return new HttpResponse('New email must be different from your current email.', { status: 400 })
    }
    if (mockDb.users.some(x => x.id !== u.id && x.email.toLowerCase() === nextEmail.toLowerCase())) {
      return new HttpResponse('That email address is already in use.', { status: 409 })
    }
    u.email = nextEmail
    return HttpResponse.json(toMeDto(u))
  }),

  http.post('/api/me/password', async ({ request }) => {
    const body = (await request.json()) as { currentPassword?: string; newPassword?: string }
    const u = activeUser()
    if (body.currentPassword !== u.password) {
      return new HttpResponse('Incorrect password.', { status: 400 })
    }
    if (!body.newPassword || body.newPassword.length < 6) {
      return new HttpResponse('Password must be at least 6 characters.', { status: 400 })
    }
    u.password = body.newPassword
    return new HttpResponse(null, { status: 204 })
  }),

  // --- Projects ---
  http.get('/api/projects', () =>
    HttpResponse.json(
      mockDb.projects.map(p => ({
        id: p.id,
        name: p.name,
        description: p.description ?? null,
        gitHubUrl: p.gitHubUrl ?? null,
        hasGitHubToken: p.hasGitHubToken,
      })),
    ),
  ),

  http.post('/api/projects', async ({ request }) => {
    const body = (await request.json()) as {
      name?: string
      description?: string | null
      gitHubUrl?: string | null
      gitHubToken?: string | null
    }
    if (!body.name?.trim()) return new HttpResponse('Name is required', { status: 400 })
    const id = nextGuid('1000')
    const u = activeUser()
    const proj = {
      id,
      name: body.name.trim(),
      description: body.description ?? null,
      gitHubUrl: body.gitHubUrl ?? null,
      hasGitHubToken: Boolean(body.gitHubToken?.trim()),
      isOwner: true,
      permissions: [...ALL_PERMISSIONS],
    }
    mockDb.projects.unshift(proj)
    // Columns seeded lazily by ensureProjectColumns (matches ColumnEndpoints.EnsureColumns)
    mockDb.tasksByProject[id] = []
    mockDb.agentsByProject[id] = []
    mockDb.runsByProject[id] = []
    mockDb.rolesByProject[id] = [
      {
        id: nextGuid('d100'),
        name: 'Member',
        color: 'blue',
        isDefault: true,
        permissions: [...DEFAULT_MEMBER_PERMISSIONS],
      },
    ]
    mockDb.membersByProject[id] = [
      {
        userId: u.id,
        email: u.email,
        displayName: u.displayName ?? null,
        isOwner: true,
        roleId: null,
        roleName: 'Owner',
        roleColor: 'teal',
      },
    ]
    return HttpResponse.json({ id }, { status: 201 })
  }),

  http.get('/api/projects/:projectId', ({ params }) => {
    const p = mockDb.projects.find(x => x.id === params.projectId)
    if (!p) return new HttpResponse(null, { status: 404 })
    return HttpResponse.json(p)
  }),

  http.put('/api/projects/:projectId', async ({ params, request }) => {
    const p = mockDb.projects.find(x => x.id === params.projectId)
    if (!p) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as {
      name?: string
      description?: string | null
      gitHubUrl?: string | null
      gitHubToken?: string | null
      clearGitHubToken?: boolean
    }
    if (!body.name?.trim()) return new HttpResponse('Name is required', { status: 400 })
    p.name = body.name.trim()
    p.description = body.description ?? null
    p.gitHubUrl = body.gitHubUrl ?? null
    if (body.clearGitHubToken) p.hasGitHubToken = false
    else if (body.gitHubToken?.trim()) p.hasGitHubToken = true
    return new HttpResponse(null, { status: 204 })
  }),

  http.delete('/api/projects/:projectId', ({ params }) => {
    const pid = params.projectId as string
    if (!mockDb.projects.some(x => x.id === pid)) return new HttpResponse(null, { status: 404 })
    cascadeDeleteProject(pid)
    return new HttpResponse(null, { status: 204 })
  }),

  // --- Columns ---
  http.get('/api/projects/:projectId/columns', ({ params }) =>
    HttpResponse.json(ensureProjectColumns(params.projectId as string)),
  ),

  http.post('/api/projects/:projectId/columns', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as { name?: string; color?: string }
    const name = body.name?.trim()
    if (!name) return new HttpResponse('Name is required', { status: 400 })
    if (name.length > 40) return new HttpResponse('Name is too long (max 40)', { status: 400 })
    const color = body.color ?? 'gray'
    if (!VALID_COLORS.has(color)) return new HttpResponse('Unknown color', { status: 400 })

    ensureProjectColumns(pid)
    const cols = mockDb.columnsByProject[pid]
    const maxPos = Math.max(0, ...cols.map(c => c.position))
    const col = {
      id: nextGuid('a000'),
      name,
      color,
      position: maxPos + 1,
      isReviewTarget: false,
    }
    cols.push(col)
    return HttpResponse.json(col, { status: 201 })
  }),

  http.put('/api/projects/:projectId/columns/reorder', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as { ids?: string[] }
    const cols = mockDb.columnsByProject[pid] ?? []
    const ids = body.ids ?? []
    if (
      ids.length !== cols.length ||
      new Set(ids).size !== ids.length ||
      !ids.every(id => cols.some(c => c.id === id))
    ) {
      return new HttpResponse('ids must list every column of this project exactly once', {
        status: 400,
      })
    }
    ids.forEach((id, i) => {
      const c = cols.find(x => x.id === id)
      if (c) c.position = i + 1
    })
    return HttpResponse.json([...cols].sort((a, b) => a.position - b.position))
  }),

  http.put('/api/projects/:projectId/columns/:id', async ({ params, request }) => {
    const pid = params.projectId as string
    const cols = mockDb.columnsByProject[pid] ?? []
    const col = cols.find(c => c.id === params.id)
    if (!col) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as { name: string; color: string; isReviewTarget: boolean }
    const name = body.name?.trim()
    if (!name) return new HttpResponse('Name is required', { status: 400 })
    if (name.length > 40) return new HttpResponse('Name is too long (max 40)', { status: 400 })
    if (!VALID_COLORS.has(body.color)) return new HttpResponse('Unknown color', { status: 400 })
    if (body.isReviewTarget) {
      cols.forEach(c => {
        if (c.id !== col.id) c.isReviewTarget = false
      })
    }
    col.name = name
    col.color = body.color
    col.isReviewTarget = body.isReviewTarget
    return HttpResponse.json(col)
  }),

  // Enforces AppDb DeleteBehavior.NoAction on TaskItem -> BoardColumn
  http.delete('/api/projects/:projectId/columns/:id', ({ params, request }) => {
    const pid = params.projectId as string
    const cid = params.id as string
    const cols = mockDb.columnsByProject[pid] ?? []
    if (!cols.some(c => c.id === cid)) return new HttpResponse(null, { status: 404 })
    if (cols.length <= 1) return new HttpResponse('A board needs at least one column', { status: 400 })
    const url = new URL(request.url)
    const moveTo = url.searchParams.get('moveTo')
    const tasks = mockDb.tasksByProject[pid] ?? []
    const colTasks = tasks.filter(t => t.columnId === cid)
    if (colTasks.length > 0) {
      if (!moveTo || moveTo === cid) {
        return new HttpResponse('moveTo is required when the column has tasks', { status: 400 })
      }
      if (!cols.some(c => c.id === moveTo)) {
        return new HttpResponse('moveTo column not found in this project', { status: 400 })
      }
      let maxPos = Math.max(0, ...tasks.filter(t => t.columnId === moveTo).map(t => t.position))
      colTasks.forEach(t => {
        t.columnId = moveTo
        t.position = ++maxPos
      })
    }
    mockDb.columnsByProject[pid] = cols.filter(c => c.id !== cid)
    return new HttpResponse(null, { status: 204 })
  }),

  // --- Tasks ---
  http.get('/api/projects/:projectId/tasks', ({ params }) => {
    const tasks = mockDb.tasksByProject[params.projectId as string] ?? []
    return HttpResponse.json([...tasks].sort((a, b) => a.position - b.position))
  }),

  http.post('/api/projects/:projectId/tasks', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as {
      title?: string
      description?: string | null
      assigneeUserId?: string | null
      assigneeAgentId?: string | null
      columnId?: string | null
    }
    if (!body.title?.trim()) return new HttpResponse('Title is required', { status: 400 })
    if (body.assigneeUserId && body.assigneeAgentId) {
      return new HttpResponse('Assign to a human OR an agent, not both', { status: 400 })
    }
    const cols = ensureProjectColumns(pid)
    const col = body.columnId ? cols.find(c => c.id === body.columnId) : cols[0]
    if (!col) return new HttpResponse('Column not found in this project', { status: 400 })
    const tasks = (mockDb.tasksByProject[pid] ??= [])
    const maxPos = Math.max(0, ...tasks.filter(t => t.columnId === col.id).map(t => t.position))
    const task = {
      id: nextGuid('c000'),
      projectId: pid,
      columnId: col.id,
      position: maxPos + 1,
      title: body.title.trim(),
      description: body.description ?? null,
      assigneeUserId: body.assigneeUserId ?? null,
      assigneeAgentId: body.assigneeAgentId ?? null,
      createdAt: new Date().toISOString(),
    }
    tasks.push(task)
    return HttpResponse.json(task, { status: 201 })
  }),

  http.put('/api/projects/:projectId/tasks/:id', async ({ params, request }) => {
    const tasks = mockDb.tasksByProject[params.projectId as string] ?? []
    const task = tasks.find(t => t.id === params.id)
    if (!task) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as {
      title: string
      description?: string | null
      assigneeUserId?: string | null
      assigneeAgentId?: string | null
    }
    if (!body.title?.trim()) return new HttpResponse('Title is required', { status: 400 })
    if (body.assigneeUserId && body.assigneeAgentId) {
      return new HttpResponse('Assign to a human OR an agent, not both', { status: 400 })
    }
    task.title = body.title
    task.description = body.description ?? null
    task.assigneeUserId = body.assigneeUserId ?? null
    task.assigneeAgentId = body.assigneeAgentId ?? null
    return HttpResponse.json(task)
  }),

  http.patch('/api/projects/:projectId/tasks/:id/move', async ({ params, request }) => {
    const pid = params.projectId as string
    const tasks = mockDb.tasksByProject[pid] ?? []
    const task = tasks.find(t => t.id === params.id)
    if (!task) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as { columnId: string; position: number }
    if (!(mockDb.columnsByProject[pid] ?? []).some(c => c.id === body.columnId)) {
      return new HttpResponse('Column not found in this project', { status: 400 })
    }
    task.columnId = body.columnId
    task.position = body.position
    return HttpResponse.json(task)
  }),

  http.delete('/api/projects/:projectId/tasks/:id', ({ params }) => {
    const pid = params.projectId as string
    const tid = params.id as string
    if (!(mockDb.tasksByProject[pid] ?? []).some(t => t.id === tid)) {
      return new HttpResponse(null, { status: 404 })
    }
    cascadeDeleteTask(pid, tid)
    return new HttpResponse(null, { status: 204 })
  }),

  // --- Agents ---
  http.get('/api/projects/:projectId/agents', ({ params }) =>
    HttpResponse.json(mockDb.agentsByProject[params.projectId as string] ?? []),
  ),

  http.get('/api/projects/:projectId/agents/models', () =>
    HttpResponse.json(mockDb.modelsResponse),
  ),

  http.post('/api/projects/:projectId/agents', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as {
      name?: string
      model?: string
      systemPrompt: string
      temperature: number
    }
    if (!body.name?.trim() || !body.model?.trim()) {
      return new HttpResponse('Name and Model are required.', { status: 400 })
    }
    const agent = {
      id: nextGuid('b000'),
      projectId: pid,
      name: body.name.trim(),
      model: body.model.trim(),
      systemPrompt: body.systemPrompt,
      temperature: body.temperature,
    }
    ;(mockDb.agentsByProject[pid] ??= []).push(agent)
    return HttpResponse.json(agent, { status: 201 })
  }),

  http.put('/api/projects/:projectId/agents/:id', async ({ params, request }) => {
    const agents = mockDb.agentsByProject[params.projectId as string] ?? []
    const agent = agents.find(a => a.id === params.id)
    if (!agent) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as {
      name: string
      model: string
      systemPrompt: string
      temperature: number
    }
    agent.name = body.name.trim()
    agent.model = body.model.trim()
    agent.systemPrompt = body.systemPrompt
    agent.temperature = body.temperature
    return HttpResponse.json(agent)
  }),

  // Enforces AppDb DeleteBehavior.SetNull on TaskItem.AssigneeAgentId + cascade on AgentRun
  http.delete('/api/projects/:projectId/agents/:id', ({ params }) => {
    const pid = params.projectId as string
    const aid = params.id as string
    if (!(mockDb.agentsByProject[pid] ?? []).some(a => a.id === aid)) {
      return new HttpResponse(null, { status: 404 })
    }
    cascadeDeleteAgent(pid, aid)
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('/api/projects/:projectId/agents/:id/runs', ({ params }) => {
    const pid = params.projectId as string
    const runs = (mockDb.runsByProject[pid] ?? []).filter(r => r.agentId === params.id)
    const tasks = mockDb.tasksByProject[pid] ?? []
    return HttpResponse.json(
      runs.map(r => ({
        ...r,
        taskTitle: tasks.find(t => t.id === r.taskId)?.title ?? 'Task',
        logCount: (mockDb.logsByRun[r.id] ?? []).length,
      })),
    )
  }),

  // --- Runs & Logs ---
  http.get('/api/projects/:projectId/runs', ({ params }) =>
    HttpResponse.json(mockDb.runsByProject[params.projectId as string] ?? []),
  ),

  // AgentRun initializes with Status = RunStatus.Queued per Entities.cs
  http.post('/api/projects/:projectId/tasks/:taskId/run', ({ params }) => {
    const pid = params.projectId as string
    const task = (mockDb.tasksByProject[pid] ?? []).find(t => t.id === params.taskId)
    if (!task) return new HttpResponse(null, { status: 404 })
    if (!task.assigneeAgentId) return new HttpResponse('Task has no agent assigned', { status: 400 })
    const runs = (mockDb.runsByProject[pid] ??= [])
    if (runs.some(r => r.taskId === task.id && (r.status === 'Queued' || r.status === 'Running'))) {
      return new HttpResponse('This task already has an active run', { status: 409 })
    }
    const attempt = runs.filter(r => r.taskId === task.id).length + 1
    const run = {
      id: nextGuid('e000'),
      taskId: task.id,
      agentId: task.assigneeAgentId,
      status: 'Queued' as const,
      startedAt: new Date().toISOString(),
      finishedAt: null,
      branch: `agent/${task.id.slice(0, 8)}/try-${attempt}`,
      pullRequestUrl: null,
    }
    runs.unshift(run)
    mockDb.logsByRun[run.id] = [
      {
        id: mockDb.nextLogId++,
        runId: run.id,
        kind: 'info',
        message: `Attempt #${attempt} queued on branch ${run.branch}`,
        at: new Date().toISOString(),
      },
      {
        id: mockDb.nextLogId++,
        runId: run.id,
        kind: 'info',
        message: 'step 1: ~1200/16384 prompt tokens, 95 generated',
        at: new Date().toISOString(),
      },
    ]
    return HttpResponse.json(run, { status: 202 })
  }),

  http.get('/api/projects/:projectId/runs/:runId', ({ params }) => {
    const run = (mockDb.runsByProject[params.projectId as string] ?? []).find(
      r => r.id === params.runId,
    )
    return run ? HttpResponse.json(run) : new HttpResponse(null, { status: 404 })
  }),

  http.get('/api/projects/:projectId/runs/:runId/logs', ({ params, request }) => {
    const after = Number(new URL(request.url).searchParams.get('after') ?? 0)
    const logs = (mockDb.logsByRun[params.runId as string] ?? []).filter(l => l.id > after)
    return HttpResponse.json(logs)
  }),

  // --- Members & Roles ---
  http.get('/api/projects/:projectId/permissions', () => HttpResponse.json(ALL_PERMISSIONS)),

  http.get('/api/projects/:projectId/members', ({ params }) =>
    HttpResponse.json(mockDb.membersByProject[params.projectId as string] ?? []),
  ),

  http.post('/api/projects/:projectId/members', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as { email?: string; roleId?: string | null }
    const email = body.email?.trim()
    if (!email) return new HttpResponse('Email is required', { status: 400 })
    const user = mockDb.users.find(u => u.email.toLowerCase() === email.toLowerCase())
    if (!user) return new HttpResponse('User must register first', { status: 404 })
    const members = (mockDb.membersByProject[pid] ??= [])
    // Composite PK (ProjectId, UserId) uniqueness check
    if (members.some(m => m.userId === user.id)) {
      return new HttpResponse('Already a member', { status: 409 })
    }
    const roles = mockDb.rolesByProject[pid] ?? []
    if (body.roleId && !roles.some(r => r.id === body.roleId)) {
      return new HttpResponse('Role not found in this project', { status: 400 })
    }
    const role = body.roleId
      ? roles.find(r => r.id === body.roleId)
      : roles.find(r => r.isDefault)
    members.push({
      userId: user.id,
      email: user.email,
      displayName: user.displayName ?? null,
      isOwner: false,
      roleId: role?.id ?? null,
      roleName: role?.name ?? 'No Role',
      roleColor: role?.color ?? 'gray',
    })
    return new HttpResponse(null, { status: 204 })
  }),

  http.patch('/api/projects/:projectId/members/:userId/role', async ({ params, request }) => {
    const pid = params.projectId as string
    const member = (mockDb.membersByProject[pid] ?? []).find(m => m.userId === params.userId)
    if (!member) return new HttpResponse(null, { status: 404 })
    if (member.isOwner) return new HttpResponse("Cannot change the project owner's role.", { status: 400 })
    const body = (await request.json()) as { roleId: string | null }
    const roles = mockDb.rolesByProject[pid] ?? []
    if (body.roleId && !roles.some(r => r.id === body.roleId)) {
      return new HttpResponse('Role not found in this project', { status: 400 })
    }
    const role = body.roleId ? roles.find(r => r.id === body.roleId) : undefined
    member.roleId = role?.id ?? null
    member.roleName = role?.name ?? 'No Role'
    member.roleColor = role?.color ?? 'gray'
    return new HttpResponse(null, { status: 204 })
  }),

  http.delete('/api/projects/:projectId/members/:userId', ({ params }) => {
    const pid = params.projectId as string
    const members = mockDb.membersByProject[pid] ?? []
    const member = members.find(m => m.userId === params.userId)
    if (!member) return new HttpResponse(null, { status: 404 })
    if (member.isOwner) return new HttpResponse('Cannot remove the project owner.', { status: 400 })
    mockDb.membersByProject[pid] = members.filter(m => m.userId !== params.userId)
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('/api/projects/:projectId/roles', ({ params }) =>
    HttpResponse.json(mockDb.rolesByProject[params.projectId as string] ?? []),
  ),

  // Enforces unique index (ProjectId, Name) from AppDb.cs
  http.post('/api/projects/:projectId/roles', async ({ params, request }) => {
    const pid = params.projectId as string
    const body = (await request.json()) as {
      name?: string
      color?: string
      permissions: ProjectPermission[]
      isDefault?: boolean
    }
    const name = body.name?.trim()
    if (!name) return new HttpResponse('Role name is required.', { status: 400 })
    if (name.length > 32) return new HttpResponse('Role name is too long (max 32).', { status: 400 })
    const color = body.color ?? 'gray'
    if (!VALID_COLORS.has(color)) return new HttpResponse('Unknown color.', { status: 400 })
    const roles = (mockDb.rolesByProject[pid] ??= [])
    if (roles.some(r => r.name === name)) {
      return new HttpResponse('A role with this name already exists.', { status: 409 })
    }
    if (body.isDefault) roles.forEach(r => { r.isDefault = false })
    const role = {
      id: nextGuid('d000'),
      name,
      color,
      isDefault: Boolean(body.isDefault),
      permissions: body.permissions ?? [],
    }
    roles.push(role)
    return HttpResponse.json(role, { status: 201 })
  }),

  http.put('/api/projects/:projectId/roles/:roleId', async ({ params, request }) => {
    const pid = params.projectId as string
    const roles = mockDb.rolesByProject[pid] ?? []
    const role = roles.find(r => r.id === params.roleId)
    if (!role) return new HttpResponse(null, { status: 404 })
    const body = (await request.json()) as {
      name: string
      color: string
      permissions: ProjectPermission[]
      isDefault: boolean
    }
    const name = body.name?.trim()
    if (!name) return new HttpResponse('Role name is required.', { status: 400 })
    const color = body.color ?? 'gray'
    if (!VALID_COLORS.has(color)) return new HttpResponse('Unknown color.', { status: 400 })
    if (roles.some(r => r.id !== role.id && r.name === name)) {
      return new HttpResponse('A role with this name already exists.', { status: 409 })
    }
    if (body.isDefault) {
      roles.forEach(r => {
        if (r.id !== role.id) r.isDefault = false
      })
    }
    role.name = name
    role.color = color
    role.permissions = body.permissions
    role.isDefault = body.isDefault
    // Keep member role label/color projections in sync
    for (const m of mockDb.membersByProject[pid] ?? []) {
      if (m.roleId === role.id) {
        m.roleName = role.name
        m.roleColor = role.color
      }
    }
    return HttpResponse.json(role)
  }),

  // Enforces AppDb DeleteBehavior.SetNull on ProjectMember.RoleId
  http.delete('/api/projects/:projectId/roles/:roleId', ({ params }) => {
    const pid = params.projectId as string
    const rid = params.roleId as string
    if (!(mockDb.rolesByProject[pid] ?? []).some(r => r.id === rid)) {
      return new HttpResponse(null, { status: 404 })
    }
    deleteRoleWithSetNull(pid, rid)
    return new HttpResponse(null, { status: 204 })
  }),
]
