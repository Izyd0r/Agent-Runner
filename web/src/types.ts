export const COLUMN_COLORS = [
  'gray',
  'blue',
  'yellow',
  'teal',
  'violet',
  'red',
  'orange',
  'pink',
] as const

export type ColumnColor = (typeof COLUMN_COLORS)[number]

/**
 * Matches C# [Flags] enum ProjectPermission (stored as int bitmask in AppDb,
 * serialized as string names by RoleEndpoints).
 */
export type ProjectPermission =
  | 'CreateTasks'
  | 'EditTasks'
  | 'MoveTasks'
  | 'DeleteTasks'
  | 'ManageColumns'
  | 'RunAgents'
  | 'ManageAgents'
  | 'SyncRepo'
  | 'InviteMembers'
  | 'EditProject'
  | 'ManageRoles'

export const PERMISSION_BITS: Record<ProjectPermission, number> = {
  CreateTasks: 1 << 0,
  EditTasks: 1 << 1,
  MoveTasks: 1 << 2,
  DeleteTasks: 1 << 3,
  ManageColumns: 1 << 4,
  RunAgents: 1 << 5,
  ManageAgents: 1 << 6,
  SyncRepo: 1 << 7,
  InviteMembers: 1 << 8,
  EditProject: 1 << 9,
  ManageRoles: 1 << 10,
}

export const DEFAULT_MEMBER_PERMISSIONS: ProjectPermission[] = [
  'CreateTasks',
  'EditTasks',
  'MoveTasks',
  'RunAgents',
]

export const ALL_PERMISSIONS: ProjectPermission[] = [
  'CreateTasks',
  'EditTasks',
  'MoveTasks',
  'DeleteTasks',
  'ManageColumns',
  'RunAgents',
  'ManageAgents',
  'SyncRepo',
  'InviteMembers',
  'EditProject',
  'ManageRoles',
]

/** Mirrors BoardColumn.Defaults(Guid projectId) in Entities.cs. */
export const DEFAULT_BOARD_COLUMNS: ReadonlyArray<Omit<BoardColumn, 'id'>> = [
  { name: 'To Do', color: 'gray', position: 1, isReviewTarget: false },
  { name: 'In Progress', color: 'blue', position: 2, isReviewTarget: false },
  { name: 'In Review', color: 'yellow', position: 3, isReviewTarget: true },
  { name: 'Done', color: 'teal', position: 4, isReviewTarget: false },
]

export const DEFAULT_AGENT_MODEL = 'llama3.1'
export const DEFAULT_AGENT_TEMPERATURE = 0.2

export interface Project {
  id: string
  name: string
  description?: string | null
  gitHubUrl?: string | null
  hasGitHubToken: boolean
  isOwner?: boolean
  permissions?: ProjectPermission[]
}

export interface BoardColumn {
  id: string
  name: string
  color: string
  position: number
  isReviewTarget: boolean
}

export interface Task {
  id: string
  projectId: string
  columnId: string
  position: number
  title: string
  description?: string | null
  assigneeUserId?: string | null
  assigneeAgentId?: string | null
  createdAt: string
}

export interface Agent {
  id: string
  projectId: string
  name: string
  model: string
  systemPrompt: string
  temperature: number
}

export interface Member {
  userId: string
  email: string
  displayName?: string | null
  isOwner: boolean
  roleId?: string | null
  roleName: string
  roleColor: string
}

export interface ProjectRoleDto {
  id: string
  name: string
  color: string
  isDefault: boolean
  permissions: ProjectPermission[]
}

export type RunStatus = 'Queued' | 'Running' | 'Succeeded' | 'Failed'

export const RUN_COLOR: Record<RunStatus, string> = {
  Queued: 'gray',
  Running: 'blue',
  Succeeded: 'teal',
  Failed: 'red',
}

export interface Run {
  id: string
  taskId: string
  agentId: string
  status: RunStatus
  startedAt: string
  finishedAt?: string | null
  branch?: string | null
  pullRequestUrl?: string | null
}

export type RunLogKind = 'info' | 'tool_call' | 'tool_result' | 'message' | 'error'

export interface RunLog {
  id: number
  runId: string
  kind: RunLogKind
  message: string
  at: string
}

export interface OllamaModel {
  name: string
  sizeBytes: number
  parameterSize?: string | null
  quantization?: string | null
}

export interface ModelsResponse {
  available: boolean
  error?: string
  models: OllamaModel[]
}

export function hasPerm(project: Project | undefined, perm: ProjectPermission): boolean {
  if (!project) return false
  if (project.isOwner) return true
  return project.permissions?.includes(perm) ?? false
}

export function isActive(run?: Pick<Run, 'status'> | null): boolean {
  return run?.status === 'Queued' || run?.status === 'Running'
}
