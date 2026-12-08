import {
  ALL_PERMISSIONS,
  DEFAULT_MEMBER_PERMISSIONS,
  type ProjectPermission,
  type RunStatus,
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

function json(data: unknown, status = 200): Response {
  return new Response(JSON.stringify(data), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

function text(msg: string, status: number): Response {
  return new Response(msg, { status, headers: { 'Content-Type': 'text/plain' } })
}

function empty(status = 204): Response {
  return new Response(null, { status })
}

function activeUser() {
  return mockDb.users.find(u => u.id === mockDb.activeUserId) ?? mockDb.users[0]
}

function toMeDto(u: (typeof mockDb.users)[number]) {
  return {
    id: u.id,
    email: u.email,
    displayName: u.displayName ?? null,
    gitHubUsername: u.gitHubUsername ?? null,
    roleTitle: u.roleTitle ?? null,
  }
}

/**
 * Installs a standalone in-browser mock fetch handler for /api/* routes so
 * AgentHub previews smoothly without a live ASP.NET Core backend.
 * Mirrors AppDb.cs foreign keys, delete behaviors, and Entities.cs defaults.
 */
export function installStandaloneMockFetch() {
  if (typeof window === 'undefined') return
  const nativeFetch = window.fetch.bind(window)

  window.fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const rawUrl = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    const url = new URL(rawUrl, window.location.origin)
    if (!url.pathname.startsWith('/api/')) {
      return nativeFetch(input, init)
    }

    const method = (init?.method ?? 'GET').toUpperCase()
    const path = url.pathname.slice(4) // strip '/api'
    const body = init?.body && typeof init.body === 'string' ? JSON.parse(init.body) : {}

    // Auth
    if (path === '/auth/signup' && method === 'POST') {
      const email = String(body.email ?? '').trim()
      if (!email || !body.password) return text('Email and password are required.', 400)
      if (!String(body.displayName ?? '').trim()) return text('Display name is required.', 400)
      if (mockDb.users.some(u => u.email.toLowerCase() === email.toLowerCase())) {
        return text('Email is already registered.', 400)
      }
      const user = {
        id: nextGuid('u000'),
        email,
        password: String(body.password),
        displayName: String(body.displayName).trim(),
        gitHubUsername: body.gitHubUsername?.trim().replace(/^@/, '') || null,
        roleTitle: body.roleTitle?.trim() || null,
      }
      mockDb.users.push(user)
      return json({ id: user.id, email: user.email, displayName: user.displayName })
    }
    if (path === '/auth/login' && method === 'POST') {
      const user = mockDb.users.find(
        u =>
          u.email.toLowerCase() === String(body.email ?? '').trim().toLowerCase() &&
          u.password === body.password,
      )
      if (!user) return json({ title: 'Invalid email or password.' }, 401)
      mockDb.activeUserId = user.id
      return json({
        accessToken: `mock-token-${user.id}`,
        refreshToken: `mock-refresh-${user.id}`,
        expiresIn: 3600,
      })
    }
    if (path === '/auth/refresh' && method === 'POST') {
      const u = activeUser()
      return json({
        accessToken: `mock-token-${u.id}-refreshed`,
        refreshToken: `mock-refresh-${u.id}`,
        expiresIn: 3600,
      })
    }
    if (path === '/auth/forgot-password' && method === 'POST') return empty(200)
    if (path === '/auth/reset-password' && method === 'POST') {
      const user = mockDb.users.find(
        u => u.email.toLowerCase() === String(body.email ?? '').trim().toLowerCase(),
      )
      if (!user || !body.resetCode) return text('Invalid reset token.', 400)
      user.password = String(body.newPassword)
      return empty(200)
    }

    // Account
    if (path === '/me' && method === 'GET') return json(toMeDto(activeUser()))
    if (path === '/me' && method === 'PUT') {
      const u = activeUser()
      u.displayName = String(body.displayName ?? '').trim()
      u.gitHubUsername = body.gitHubUsername?.trim().replace(/^@/, '') || null
      u.roleTitle = body.roleTitle?.trim() || null
      return json(toMeDto(u))
    }
    if (path === '/me/email' && method === 'POST') {
      const u = activeUser()
      if (body.currentPassword !== u.password) return text('Current password is incorrect.', 400)
      u.email = String(body.newEmail).trim()
      return json(toMeDto(u))
    }
    if (path === '/me/password' && method === 'POST') {
      const u = activeUser()
      if (body.currentPassword !== u.password) return text('Incorrect password.', 400)
      u.password = String(body.newPassword)
      return empty(204)
    }

    // Projects
    if (path === '/projects' && method === 'GET') return json(mockDb.projects)
    if (path === '/projects' && method === 'POST') {
      const id = nextGuid('1000')
      const u = activeUser()
      mockDb.projects.unshift({
        id,
        name: String(body.name).trim(),
        description: body.description ?? null,
        gitHubUrl: body.gitHubUrl ?? null,
        hasGitHubToken: Boolean(body.gitHubToken?.trim()),
        isOwner: true,
        permissions: [...ALL_PERMISSIONS],
      })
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
      return json({ id }, 201)
    }

    const projMatch = path.match(/^\/projects\/([^/]+)(.*)$/)
    if (!projMatch) return empty(404)
    const [, pid, rest] = projMatch
    const project = mockDb.projects.find(p => p.id === pid)
    if (!project) return empty(404)

    if (rest === '' || rest === '/') {
      if (method === 'GET') return json(project)
      if (method === 'PUT') {
        project.name = String(body.name).trim()
        project.description = body.description ?? null
        project.gitHubUrl = body.gitHubUrl ?? null
        if (body.clearGitHubToken) project.hasGitHubToken = false
        else if (body.gitHubToken?.trim()) project.hasGitHubToken = true
        return empty(204)
      }
      if (method === 'DELETE') {
        cascadeDeleteProject(pid)
        return empty(204)
      }
    }

    // Columns
    if (rest === '/columns' && method === 'GET') {
      return json(ensureProjectColumns(pid))
    }
    if (rest === '/columns' && method === 'POST') {
      ensureProjectColumns(pid)
      const cols = mockDb.columnsByProject[pid]
      const col = {
        id: nextGuid('a000'),
        name: String(body.name).trim(),
        color: body.color ?? 'gray',
        position: Math.max(0, ...cols.map(c => c.position)) + 1,
        isReviewTarget: false,
      }
      cols.push(col)
      return json(col, 201)
    }
    if (rest === '/columns/reorder' && method === 'PUT') {
      const cols = mockDb.columnsByProject[pid] ?? []
      ;(body.ids as string[]).forEach((id, i) => {
        const c = cols.find(x => x.id === id)
        if (c) c.position = i + 1
      })
      return json([...cols].sort((a, b) => a.position - b.position))
    }
    const colMatch = rest.match(/^\/columns\/([^/]+)$/)
    if (colMatch) {
      const cols = mockDb.columnsByProject[pid] ?? []
      const cid = colMatch[1]
      if (method === 'PUT') {
        const col = cols.find(c => c.id === cid)
        if (!col) return empty(404)
        if (body.isReviewTarget) cols.forEach(c => { if (c.id !== cid) c.isReviewTarget = false })
        col.name = String(body.name).trim()
        col.color = body.color
        col.isReviewTarget = Boolean(body.isReviewTarget)
        return json(col)
      }
      if (method === 'DELETE') {
        if (cols.length <= 1) return text('A board needs at least one column', 400)
        const moveTo = url.searchParams.get('moveTo')
        const tasks = mockDb.tasksByProject[pid] ?? []
        const colTasks = tasks.filter(t => t.columnId === cid)
        if (colTasks.length > 0) {
          if (!moveTo || moveTo === cid) {
            return text('moveTo is required when the column has tasks', 400)
          }
          let maxPos = Math.max(0, ...tasks.filter(t => t.columnId === moveTo).map(t => t.position))
          colTasks.forEach(t => {
            t.columnId = moveTo
            t.position = ++maxPos
          })
        }
        mockDb.columnsByProject[pid] = cols.filter(c => c.id !== cid)
        return empty(204)
      }
    }

    // Tasks
    if (rest === '/tasks' && method === 'GET') {
      return json([...(mockDb.tasksByProject[pid] ?? [])].sort((a, b) => a.position - b.position))
    }
    if (rest === '/tasks' && method === 'POST') {
      const cols = ensureProjectColumns(pid)
      const col = body.columnId ? cols.find(c => c.id === body.columnId) : cols[0]
      if (!col) return text('Column not found', 400)
      const tasks = (mockDb.tasksByProject[pid] ??= [])
      const task = {
        id: nextGuid('c000'),
        projectId: pid,
        columnId: col.id,
        position: Math.max(0, ...tasks.filter(t => t.columnId === col.id).map(t => t.position)) + 1,
        title: String(body.title).trim(),
        description: body.description ?? null,
        assigneeUserId: body.assigneeUserId ?? null,
        assigneeAgentId: body.assigneeAgentId ?? null,
        createdAt: new Date().toISOString(),
      }
      tasks.push(task)
      return json(task, 201)
    }
    const taskMove = rest.match(/^\/tasks\/([^/]+)\/move$/)
    if (taskMove && method === 'PATCH') {
      const task = (mockDb.tasksByProject[pid] ?? []).find(t => t.id === taskMove[1])
      if (!task) return empty(404)
      task.columnId = body.columnId
      task.position = body.position
      return json(task)
    }
    const taskRun = rest.match(/^\/tasks\/([^/]+)\/run$/)
    if (taskRun && method === 'POST') {
      const task = (mockDb.tasksByProject[pid] ?? []).find(t => t.id === taskRun[1])
      if (!task || !task.assigneeAgentId) return text('Task has no agent assigned', 400)
      const runs = (mockDb.runsByProject[pid] ??= [])
      if (runs.some(r => r.taskId === task.id && (r.status === 'Queued' || r.status === 'Running'))) {
        return text('This task already has an active run', 409)
      }
      const attempt = runs.filter(r => r.taskId === task.id).length + 1
      const run = {
        id: nextGuid('e000'),
        taskId: task.id,
        agentId: task.assigneeAgentId,
        status: 'Queued' as RunStatus,
        startedAt: new Date().toISOString(),
        finishedAt: null as string | null,
        branch: `agent/${task.id.slice(0, 8)}/try-${attempt}`,
        pullRequestUrl: null as string | null,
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
      ]
      window.setTimeout(() => {
        run.status = 'Running'
        mockDb.logsByRun[run.id]?.push({
          id: mockDb.nextLogId++,
          runId: run.id,
          kind: 'info',
          message: 'step 1: ~1450/16384 prompt tokens, 110 generated',
          at: new Date().toISOString(),
        })
      }, 600)
      window.setTimeout(() => {
        mockDb.logsByRun[run.id]?.push(
          {
            id: mockDb.nextLogId++,
            runId: run.id,
            kind: 'tool_call',
            message: 'run_command {"command":"npm","args":["test"]}',
            at: new Date().toISOString(),
          },
          {
            id: mockDb.nextLogId++,
            runId: run.id,
            kind: 'info',
            message: 'step 2: ~1890/16384 prompt tokens, 240 generated',
            at: new Date().toISOString(),
          },
          {
            id: mockDb.nextLogId++,
            runId: run.id,
            kind: 'message',
            message: 'All checks passed and PR opened.',
            at: new Date().toISOString(),
          },
        )
        run.status = 'Succeeded'
        run.finishedAt = new Date().toISOString()
        run.pullRequestUrl = 'https://github.com/acme/agenthub-core/pull/43'
        const reviewCol = (mockDb.columnsByProject[pid] ?? []).find(c => c.isReviewTarget)
        if (reviewCol) task.columnId = reviewCol.id
      }, 2200)
      return json(run, 202)
    }
    const taskMatch = rest.match(/^\/tasks\/([^/]+)$/)
    if (taskMatch) {
      const tid = taskMatch[1]
      if (method === 'PUT') {
        const task = (mockDb.tasksByProject[pid] ?? []).find(t => t.id === tid)
        if (!task) return empty(404)
        task.title = body.title
        task.description = body.description ?? null
        task.assigneeUserId = body.assigneeUserId ?? null
        task.assigneeAgentId = body.assigneeAgentId ?? null
        return json(task)
      }
      if (method === 'DELETE') {
        cascadeDeleteTask(pid, tid)
        return empty(204)
      }
    }

    // Agents
    if (rest === '/agents' && method === 'GET') return json(mockDb.agentsByProject[pid] ?? [])
    if (rest === '/agents/models' && method === 'GET') return json(mockDb.modelsResponse)
    if (rest === '/agents' && method === 'POST') {
      const agent = {
        id: nextGuid('b000'),
        projectId: pid,
        name: String(body.name).trim(),
        model: String(body.model).trim(),
        systemPrompt: String(body.systemPrompt ?? ''),
        temperature: Number(body.temperature ?? 0.2),
      }
      ;(mockDb.agentsByProject[pid] ??= []).push(agent)
      return json(agent, 201)
    }
    const agentRuns = rest.match(/^\/agents\/([^/]+)\/runs$/)
    if (agentRuns && method === 'GET') {
      const runs = (mockDb.runsByProject[pid] ?? []).filter(r => r.agentId === agentRuns[1])
      const tasks = mockDb.tasksByProject[pid] ?? []
      return json(
        runs.map(r => ({
          ...r,
          taskTitle: tasks.find(t => t.id === r.taskId)?.title ?? 'Task',
          logCount: (mockDb.logsByRun[r.id] ?? []).length,
        })),
      )
    }
    const agentMatch = rest.match(/^\/agents\/([^/]+)$/)
    if (agentMatch) {
      const aid = agentMatch[1]
      if (method === 'PUT') {
        const agent = (mockDb.agentsByProject[pid] ?? []).find(a => a.id === aid)
        if (!agent) return empty(404)
        agent.name = String(body.name).trim()
        agent.model = String(body.model).trim()
        agent.systemPrompt = body.systemPrompt
        agent.temperature = body.temperature
        return json(agent)
      }
      if (method === 'DELETE') {
        cascadeDeleteAgent(pid, aid)
        return empty(204)
      }
    }

    // Runs & Logs
    if (rest === '/runs' && method === 'GET') return json(mockDb.runsByProject[pid] ?? [])
    const logsMatch = rest.match(/^\/runs\/([^/]+)\/logs$/)
    if (logsMatch && method === 'GET') {
      const after = Number(url.searchParams.get('after') ?? 0)
      return json((mockDb.logsByRun[logsMatch[1]] ?? []).filter(l => l.id > after))
    }
    const runMatch = rest.match(/^\/runs\/([^/]+)$/)
    if (runMatch && method === 'GET') {
      const run = (mockDb.runsByProject[pid] ?? []).find(r => r.id === runMatch[1])
      return run ? json(run) : empty(404)
    }

    // Members & Roles
    if (rest === '/permissions' && method === 'GET') return json(ALL_PERMISSIONS)
    if (rest === '/members' && method === 'GET') return json(mockDb.membersByProject[pid] ?? [])
    if (rest === '/members' && method === 'POST') {
      const user = mockDb.users.find(
        u => u.email.toLowerCase() === String(body.email ?? '').trim().toLowerCase(),
      )
      if (!user) return text('User must register first', 404)
      const members = (mockDb.membersByProject[pid] ??= [])
      if (members.some(m => m.userId === user.id)) return text('Already a member', 409)
      const roles = mockDb.rolesByProject[pid] ?? []
      const role = body.roleId ? roles.find(r => r.id === body.roleId) : roles.find(r => r.isDefault)
      members.push({
        userId: user.id,
        email: user.email,
        displayName: user.displayName ?? null,
        isOwner: false,
        roleId: role?.id ?? null,
        roleName: role?.name ?? 'No Role',
        roleColor: role?.color ?? 'gray',
      })
      return empty(204)
    }
    const memberRole = rest.match(/^\/members\/([^/]+)\/role$/)
    if (memberRole && method === 'PATCH') {
      const member = (mockDb.membersByProject[pid] ?? []).find(m => m.userId === memberRole[1])
      if (!member) return empty(404)
      const role = body.roleId
        ? (mockDb.rolesByProject[pid] ?? []).find(r => r.id === body.roleId)
        : undefined
      member.roleId = role?.id ?? null
      member.roleName = role?.name ?? 'No Role'
      member.roleColor = role?.color ?? 'gray'
      return empty(204)
    }
    const memberDel = rest.match(/^\/members\/([^/]+)$/)
    if (memberDel && method === 'DELETE') {
      mockDb.membersByProject[pid] = (mockDb.membersByProject[pid] ?? []).filter(
        m => m.userId !== memberDel[1],
      )
      return empty(204)
    }
    if (rest === '/roles' && method === 'GET') return json(mockDb.rolesByProject[pid] ?? [])
    if (rest === '/roles' && method === 'POST') {
      const roles = (mockDb.rolesByProject[pid] ??= [])
      const name = String(body.name ?? '').trim()
      if (roles.some(r => r.name === name)) {
        return text('A role with this name already exists.', 409)
      }
      if (body.isDefault) roles.forEach(r => { r.isDefault = false })
      const role = {
        id: nextGuid('d000'),
        name,
        color: body.color ?? 'gray',
        isDefault: Boolean(body.isDefault),
        permissions: (body.permissions ?? []) as ProjectPermission[],
      }
      roles.push(role)
      return json(role, 201)
    }
    const roleMatch = rest.match(/^\/roles\/([^/]+)$/)
    if (roleMatch) {
      const roles = mockDb.rolesByProject[pid] ?? []
      const rid = roleMatch[1]
      if (method === 'PUT') {
        const role = roles.find(r => r.id === rid)
        if (!role) return empty(404)
        const name = String(body.name ?? '').trim()
        if (roles.some(r => r.id !== rid && r.name === name)) {
          return text('A role with this name already exists.', 409)
        }
        if (body.isDefault) roles.forEach(r => { if (r.id !== rid) r.isDefault = false })
        role.name = name
        role.color = body.color
        role.permissions = body.permissions
        role.isDefault = Boolean(body.isDefault)
        for (const m of mockDb.membersByProject[pid] ?? []) {
          if (m.roleId === role.id) {
            m.roleName = role.name
            m.roleColor = role.color
          }
        }
        return json(role)
      }
      if (method === 'DELETE') {
        deleteRoleWithSetNull(pid, rid)
        return empty(204)
      }
    }

    return empty(404)
  }
}
