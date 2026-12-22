import { AlertDialog } from '@astryxdesign/core/AlertDialog'
import { Badge } from '@astryxdesign/core/Badge'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, StackItem, VStack } from '@astryxdesign/core/Layout'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo, useState } from 'react'
import { useAdminUsers, useChangeAdminRole, useCreateAdminInvite, useRemoveAdmin } from '../../api/settings.ts'
import type { AdminUser } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatDateTime } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { InviteLinkCard } from '../cooks/InviteLinkCard.tsx'

type Row = AdminUser & Record<string, unknown>

/** Admins: role change, removal and the one-time admin invite. Your own row has no actions (the server refuses them too). */
export function AdminUsersCard() {
  const admins = useAdminUsers()
  const changeRole = useChangeAdminRole()
  const remove = useRemoveAdmin()
  const invite = useCreateAdminInvite()
  const showToast = useToast()
  const [removing, setRemoving] = useState<AdminUser | null>(null)
  const [changing, setChanging] = useState<AdminUser | null>(null)
  const rows = useMemo<Row[]>(() => (admins.data ?? []).map((admin) => ({ ...admin })), [admins.data])

  const columns = useMemo<TableColumn<Row>[]>(
    () => [
      {
        key: 'name',
        header: t('adminUsers.col.name'),
        width: proportional(2, { minWidth: 160 }),
        renderCell: (admin) => (admin.isSelf ? `${admin.name} (${t('adminUsers.self')})` : admin.name),
      },
      {
        key: 'username',
        header: t('adminUsers.col.username'),
        width: proportional(2, { minWidth: 140 }),
        renderCell: (admin) => (admin.username ? `@${admin.username}` : ''),
      },
      {
        key: 'role',
        header: t('adminUsers.col.role'),
        width: pixel(120),
        renderCell: (admin) => (
          <Badge variant={admin.role === 'owner' ? 'info' : 'neutral'} label={t(`adminUsers.role.${admin.role}`)} />
        ),
      },
      { key: 'createdAt', header: t('adminUsers.col.since'), width: pixel(150), renderCell: (admin) => formatDateTime(admin.createdAt) },
      {
        key: 'actions',
        header: '',
        width: pixel(340),
        renderCell: (admin) =>
          admin.isSelf ? null : (
            <HStack gap={2}>
              <Button
                label={t(admin.role === 'owner' ? 'adminUsers.makeSupport' : 'adminUsers.makeOwner')}
                tooltip={t('adminUsers.roleFor', { name: admin.name })}
                size="sm"
                variant="secondary"
                onClick={() => setChanging(admin)}
              />
              <Button
                label={t('adminUsers.remove')}
                tooltip={t('adminUsers.removeFor', { name: admin.name })}
                size="sm"
                variant="destructive"
                onClick={() => setRemoving(admin)}
              />
            </HStack>
          ),
      },
    ],
    [],
  )

  return (
    <VStack gap={4}>
      <HStack gap={3} vAlign="center" wrap="wrap">
        <StackItem size="fill">
          <Heading level={2}>{t('adminUsers.title')}</Heading>
        </StackItem>
        <Button
          label={t('adminUsers.invite')}
          variant="secondary"
          clickAction={async () => {
            await invite.mutateAsync().catch(() => undefined)
          }}
        />
      </HStack>
      {invite.isError && <Banner status="error" title={t('adminUsers.inviteError')} />}
      {invite.data && <InviteLinkCard invite={invite.data} onClose={invite.reset} />}
      {(changeRole.isError || remove.isError) && <Banner status="error" title={t('adminUsers.failed')} />}
      {admins.isPending ? (
        <PageLoading />
      ) : admins.isError ? (
        <QueryError onRetry={() => void admins.refetch()} />
      ) : (
        <Table<Row> data={rows} columns={columns} idKey="id" hasHover aria-label={t('adminUsers.table')} />
      )}
      {changing !== null && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && setChanging(null)}
          title={t(changing.role === 'owner' ? 'adminUsers.makeSupportTitle' : 'adminUsers.makeOwnerTitle')}
          description={t(changing.role === 'owner' ? 'adminUsers.makeSupportConfirm' : 'adminUsers.makeOwnerConfirm', {
            name: changing.name,
          })}
          actionLabel={t(changing.role === 'owner' ? 'adminUsers.makeSupport' : 'adminUsers.makeOwner')}
          cancelLabel={t('common.cancel')}
          isActionLoading={changeRole.isPending}
          onAction={() =>
            changeRole.mutate(
              { id: changing.id, role: changing.role === 'owner' ? 'support' : 'owner' },
              {
                onSuccess: () => showToast({ body: t('adminUsers.roleDone'), uniqueID: 'admin-role-done' }),
                onSettled: () => setChanging(null),
              },
            )
          }
        />
      )}
      {removing !== null && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && setRemoving(null)}
          title={t('adminUsers.removeTitle')}
          description={t('adminUsers.removeConfirm', { name: removing.name })}
          actionLabel={t('adminUsers.remove')}
          cancelLabel={t('common.close')}
          isActionLoading={remove.isPending}
          onAction={() =>
            remove.mutate(removing.id, {
              onSuccess: () => showToast({ body: t('adminUsers.removeDone'), uniqueID: 'admin-removed' }),
              onSettled: () => setRemoving(null),
            })
          }
        />
      )}
    </VStack>
  )
}
