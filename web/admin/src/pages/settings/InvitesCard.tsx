import { AlertDialog } from '@astryxdesign/core/AlertDialog'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo, useState } from 'react'
import { useActiveInvites, useRevokeInvite } from '../../api/settings.ts'
import type { ActiveInvite } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatDateTime } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

type Row = ActiveInvite & Record<string, unknown>

/** Open invites of both types (the server never sends the token or link); "Bekor qilish" asks first. */
export function InvitesCard() {
  const invites = useActiveInvites()
  const revoke = useRevokeInvite()
  const showToast = useToast()
  const [revoking, setRevoking] = useState<ActiveInvite | null>(null)
  const rows = useMemo<Row[]>(() => (invites.data ?? []).map((invite) => ({ ...invite })), [invites.data])

  const columns = useMemo<TableColumn<Row>[]>(
    () => [
      {
        key: 'type',
        header: t('invites.col.type'),
        width: pixel(180),
        // A handover link names its cook.
        renderCell: (invite) =>
          invite.cookName ? `${t(`invites.type.${invite.type}`)}: ${invite.cookName}` : t(`invites.type.${invite.type}`),
      },
      { key: 'createdByName', header: t('invites.col.createdBy'), width: proportional(2, { minWidth: 140 }) },
      { key: 'createdAt', header: t('invites.col.createdAt'), width: pixel(150), renderCell: (invite) => formatDateTime(invite.createdAt) },
      { key: 'expiresAt', header: t('invites.col.expiresAt'), width: pixel(150), renderCell: (invite) => formatDateTime(invite.expiresAt) },
      {
        key: 'actions',
        header: '',
        width: pixel(150),
        renderCell: (invite) => (
          <Button
            label={t('invites.revoke')}
            tooltip={t('invites.revokeFor', { type: t(`invites.type.${invite.type}`), name: invite.createdByName })}
            size="sm"
            variant="destructive"
            onClick={() => setRevoking(invite)}
          />
        ),
      },
    ],
    [],
  )

  return (
    <VStack gap={4}>
      <Heading level={2}>{t('invites.title')}</Heading>
      {revoke.isError && <Banner status="error" title={t('invites.revokeFailed')} />}
      {invites.isPending ? (
        <PageLoading />
      ) : invites.isError ? (
        <QueryError onRetry={() => void invites.refetch()} />
      ) : rows.length === 0 ? (
        <EmptyState title={t('invites.empty')} />
      ) : (
        <Table<Row> data={rows} columns={columns} idKey="id" hasHover aria-label={t('invites.table')} />
      )}
      {revoking !== null && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && setRevoking(null)}
          title={t('invites.revokeTitle')}
          description={t('invites.revokeConfirm')}
          actionLabel={t('invites.revoke')}
          cancelLabel={t('common.close')}
          isActionLoading={revoke.isPending}
          onAction={() =>
            revoke.mutate(revoking.id, {
              onSuccess: () => showToast({ body: t('invites.revokeDone'), uniqueID: 'invite-revoked' }),
              onSettled: () => setRevoking(null),
            })
          }
        />
      )}
    </VStack>
  )
}
