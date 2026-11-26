import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ActionIcon, Badge, Button, Checkbox, Divider, Group, Modal,
  Paper, Select, SimpleGrid, Stack, Switch, Text, TextInput, Title,
} from '@mantine/core'
import { useForm } from '@mantine/form'
import { notifications } from '@mantine/notifications'
import { api } from './api'
import {
  COLUMN_COLORS, hasPerm, type Member, type Project,
  type ProjectPermission, type ProjectRoleDto,
} from './types'

const PERMISSION_META: Record<ProjectPermission, { label: string; group: string }> = {
  CreateTasks:   { label: 'Create tasks',      group: 'Board & Tasks' },
  EditTasks:     { label: 'Edit tasks',        group: 'Board & Tasks' },
  MoveTasks:     { label: 'Move tasks',        group: 'Board & Tasks' },
  DeleteTasks:   { label: 'Delete tasks',      group: 'Board & Tasks' },
  ManageColumns: { label: 'Manage columns',    group: 'Board & Tasks' },
  RunAgents:     { label: 'Run agents',        group: 'Agents & Runs' },
  ManageAgents:  { label: 'Manage agents',     group: 'Agents & Runs' },
  SyncRepo:      { label: 'Sync GitHub repo',  group: 'Project Admin' },
  InviteMembers: { label: 'Invite / remove',   group: 'Project Admin' },
  EditProject:   { label: 'Edit project info', group: 'Project Admin' },
  ManageRoles:   { label: 'Manage roles',      group: 'Project Admin' },
}

export default function MembersTab({ projectId, project }: { projectId: string; project?: Project }) {
  const qc = useQueryClient()
  const base = `/projects/${projectId}`
  const membersKey = ['members', projectId]
  const rolesKey = ['roles', projectId]

  const canInvite = hasPerm(project, 'InviteMembers')
  const canManageRoles = hasPerm(project, 'ManageRoles')

  const { data: members = [] } = useQuery({
    queryKey: membersKey,
    queryFn: () => api<Member[]>(`${base}/members`),
  })

  const { data: roles = [] } = useQuery({
    queryKey: rolesKey,
    queryFn: () => api<ProjectRoleDto[]>(`${base}/roles`),
  })

  const { data: availablePerms = [] } = useQuery({
    queryKey: ['permissions', projectId],
    queryFn: () => api<ProjectPermission[]>(`${base}/permissions`),
  })

  const onError = (e: unknown) => notifications.show({ color: 'red', message: (e as Error).message })

  // --- Invite Member ---
  const inviteForm = useForm({
    initialValues: { email: '', roleId: '' },
    validate: { email: v => (/^\S+@\S+\.\S+$/.test(v.trim()) ? null : 'Invalid email') },
  })

  const invite = useMutation({
    mutationFn: (v: typeof inviteForm.values) =>
      api(`${base}/members`, {
        method: 'POST',
        body: JSON.stringify({ email: v.email.trim(), roleId: v.roleId || null }),
      }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: membersKey })
      inviteForm.reset()
      notifications.show({ color: 'teal', message: 'Member added' })
    },
    onError,
  })

  const assignRole = useMutation({
    mutationFn: (v: { userId: string; roleId: string | null }) =>
      api(`${base}/members/${v.userId}/role`, {
        method: 'PATCH',
        body: JSON.stringify({ roleId: v.roleId }),
      }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: membersKey })
      qc.invalidateQueries({ queryKey: ['project', projectId] })
    },
    onError,
  })

  const removeMember = useMutation({
    mutationFn: (userId: string) => api(`${base}/members/${userId}`, { method: 'DELETE' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: membersKey })
      notifications.show({ color: 'teal', message: 'Member removed' })
    },
    onError,
  })

  // --- Role Modal (Create / Edit) ---
  const [roleModalOpen, setRoleModalOpen] = useState(false)
  const [editingRole, setEditingRole] = useState<ProjectRoleDto | null>(null)
  const [roleName, setRoleName] = useState('')
  const [roleColor, setRoleColor] = useState('blue')
  const [roleIsDefault, setRoleIsDefault] = useState(false)
  const [selectedPerms, setSelectedPerms] = useState<ProjectPermission[]>([])

  const openCreateRole = () => {
    setEditingRole(null)
    setRoleName('')
    setRoleColor('blue')
    setRoleIsDefault(false)
    setSelectedPerms(['CreateTasks', 'EditTasks', 'MoveTasks', 'RunAgents'])
    setRoleModalOpen(true)
  }

  const openEditRole = (r: ProjectRoleDto) => {
    setEditingRole(r)
    setRoleName(r.name)
    setRoleColor(r.color)
    setRoleIsDefault(r.isDefault)
    setSelectedPerms(r.permissions)
    setRoleModalOpen(true)
  }

  const togglePerm = (perm: ProjectPermission) => {
    setSelectedPerms(prev => (prev.includes(perm) ? prev.filter(p => p !== perm) : [...prev, perm]))
  }

  const saveRole = useMutation({
    mutationFn: () => {
      const body = JSON.stringify({
        name: roleName.trim(),
        color: roleColor,
        permissions: selectedPerms,
        isDefault: roleIsDefault,
      })
      return editingRole
        ? api(`${base}/roles/${editingRole.id}`, { method: 'PUT', body })
        : api(`${base}/roles`, { method: 'POST', body })
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: rolesKey })
      qc.invalidateQueries({ queryKey: membersKey })
      qc.invalidateQueries({ queryKey: ['project', projectId] })
      setRoleModalOpen(false)
      notifications.show({ color: 'teal', message: editingRole ? 'Role updated' : 'Role created' })
    },
    onError,
  })

  const deleteRole = useMutation({
    mutationFn: (roleId: string) => api(`${base}/roles/${roleId}`, { method: 'DELETE' }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: rolesKey })
      qc.invalidateQueries({ queryKey: membersKey })
      qc.invalidateQueries({ queryKey: ['project', projectId] })
      notifications.show({ color: 'teal', message: 'Role deleted' })
    },
    onError,
  })

  const roleOptions = roles.map(r => ({ value: r.id, label: r.name }))
  const groups = ['Board & Tasks', 'Agents & Runs', 'Project Admin']

  return (
    <SimpleGrid cols={{ base: 1, md: 2 }} spacing="xl">
      {/* Left Column: Project Members */}
      <Stack>
        <Title order={4}>Members ({members.length})</Title>

        {canInvite && (
          <form onSubmit={inviteForm.onSubmit(v => invite.mutate(v))}>
            <Group align="flex-end" wrap="nowrap">
              <TextInput
                label="Invite by email"
                placeholder="colleague@example.com"
                style={{ flex: 1 }}
                {...inviteForm.getInputProps('email')}
              />
              <Select
                label="Role"
                placeholder="Default"
                data={roleOptions}
                clearable
                w={150}
                {...inviteForm.getInputProps('roleId')}
                onChange={v => inviteForm.setFieldValue('roleId', v ?? '')}
              />
              <Button type="submit" loading={invite.isPending}>Add</Button>
            </Group>
          </form>
        )}

        <Stack gap="xs">
          {members.map(m => (
            <Paper key={m.userId} withBorder p="sm" radius="sm">
              <Group justify="space-between" wrap="nowrap">
                <div style={{ minWidth: 0 }}>
                  <Text size="sm" fw={500} truncate>{m.displayName || m.email}</Text>
                  {m.displayName && <Text size="xs" c="dimmed" truncate>{m.email}</Text>}
                </div>

                <Group gap="xs" wrap="nowrap">
                  {m.isOwner ? (
                    <Badge color="teal" variant="light">Owner</Badge>
                  ) : canManageRoles ? (
                    <Select
                      size="xs"
                      w={150}
                      placeholder="No role"
                      data={roleOptions}
                      clearable
                      value={m.roleId ?? null}
                      onChange={v => assignRole.mutate({ userId: m.userId, roleId: v })}
                    />
                  ) : (
                    <Badge color={m.roleColor} variant="light">{m.roleName}</Badge>
                  )}

                  {!m.isOwner && canInvite && (
                    <ActionIcon
                      size="sm"
                      variant="subtle"
                      color="red"
                      aria-label={`Remove ${m.email}`}
                      onClick={() => removeMember.mutate(m.userId)}
                    >
                      ✕
                    </ActionIcon>
                  )}
                </Group>
              </Group>
            </Paper>
          ))}
        </Stack>
      </Stack>

      {/* Right Column: Custom Roles */}
      <Stack>
        <Group justify="space-between">
          <div>
            <Title order={4}>Roles ({roles.length})</Title>
            <Text size="xs" c="dimmed">Define what each role can do in this project</Text>
          </div>
          {canManageRoles && (
            <Button size="xs" onClick={openCreateRole}>+ New role</Button>
          )}
        </Group>

        <Stack gap="xs">
          {roles.map(r => (
            <Paper key={r.id} withBorder p="sm" radius="sm">
              <Group justify="space-between" align="flex-start" wrap="nowrap">
                <Stack gap={6} style={{ flex: 1 }}>
                  <Group gap="xs">
                    <Badge color={r.color} variant="light">{r.name}</Badge>
                    {r.isDefault && <Badge size="xs" variant="outline" color="gray">Default</Badge>}
                  </Group>
                  <Group gap={4}>
                    {r.permissions.length === 0 ? (
                      <Text size="xs" c="dimmed">Read-only (no write permissions)</Text>
                    ) : (
                      r.permissions.map(p => (
                        <Badge key={p} size="xs" variant="dot" color="gray">
                          {PERMISSION_META[p]?.label ?? p}
                        </Badge>
                      ))
                    )}
                  </Group>
                </Stack>

                {canManageRoles && (
                  <Group gap={4} wrap="nowrap">
                    <Button size="compact-xs" variant="default" onClick={() => openEditRole(r)}>
                      Edit
                    </Button>
                    <ActionIcon
                      size="sm"
                      variant="subtle"
                      color="red"
                      aria-label={`Delete role ${r.name}`}
                      onClick={() => deleteRole.mutate(r.id)}
                    >
                      ✕
                    </ActionIcon>
                  </Group>
                )}
              </Group>
            </Paper>
          ))}
          {roles.length === 0 && (
            <Text size="sm" c="dimmed">No custom roles yet.</Text>
          )}
        </Stack>
      </Stack>

      {/* Create / Edit Role Modal */}
      <Modal
        opened={roleModalOpen}
        onClose={() => setRoleModalOpen(false)}
        title={editingRole ? `Edit role: ${editingRole.name}` : 'Create custom role'}
        size="md"
      >
        <Stack>
          <Group grow>
            <TextInput
              label="Role name"
              placeholder="e.g. Maintainer, Reviewer, Viewer"
              required
              data-autofocus
              value={roleName}
              onChange={e => setRoleName(e.currentTarget.value)}
            />
            <Select
              label="Badge color"
              data={COLUMN_COLORS}
              value={roleColor}
              allowDeselect={false}
              onChange={v => v && setRoleColor(v)}
            />
          </Group>

          <Switch
            label="Default role for newly invited members"
            checked={roleIsDefault}
            onChange={e => setRoleIsDefault(e.currentTarget.checked)}
          />

          <Divider label="Allowed actions" labelPosition="left" />

          <Stack gap="sm">
            {groups.map(group => {
              const items = availablePerms.filter(p => PERMISSION_META[p]?.group === group)
              if (items.length === 0) return null
              return (
                <div key={group}>
                  <Text size="xs" fw={600} c="dimmed" mb={6}>{group}</Text>
                  <SimpleGrid cols={2} spacing="xs">
                    {items.map(perm => (
                      <Checkbox
                        key={perm}
                        size="xs"
                        label={PERMISSION_META[perm]?.label ?? perm}
                        checked={selectedPerms.includes(perm)}
                        onChange={() => togglePerm(perm)}
                      />
                    ))}
                  </SimpleGrid>
                </div>
              )
            })}
          </Stack>

          <Group justify="flex-end" mt="sm">
            <Button variant="default" onClick={() => setRoleModalOpen(false)}>Cancel</Button>
            <Button onClick={() => saveRole.mutate()} loading={saveRole.isPending} disabled={!roleName.trim()}>
              {editingRole ? 'Save role' : 'Create role'}
            </Button>
          </Group>
        </Stack>
      </Modal>
    </SimpleGrid>
  )
}