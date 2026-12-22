import { ApiError } from '../../api/client.ts'
import { useBlockCook, useReleaseOwner, useUnblockCook } from '../../api/cooks.ts'
import type { CookDetail } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { ReasonDialog } from './ReasonDialog.tsx'

type Props = {
  cook: CookDetail
  mode: 'block' | 'unblock' | 'release'
  onClose: () => void
}

/** Releasing waits until the cook's unpaid invoices are closed (409 `open_invoices`): the owner is told where. */
function openInvoices(error: unknown): string | undefined {
  if (!(error instanceof ApiError) || error.title !== 'open_invoices') return undefined
  return t('cook.release.openInvoices', { count: error.count ?? 1 })
}

/** Owner only: blocking, unblocking and "Egasini bo'shatish", each with a reason. */
export function BlockDialog({ cook, mode, onClose }: Props) {
  const block = useBlockCook(cook.id)
  const unblock = useUnblockCook(cook.id)
  const release = useReleaseOwner(cook.id)

  return (
    <ReasonDialog
      title={t(`cook.${mode}.title`)}
      description={t(`cook.${mode}.description`, { cook: cook.name })}
      note={mode === 'release' ? t('cook.release.next') : undefined}
      submitLabel={t(`cook.${mode}.submit`)}
      variant={mode === 'unblock' ? 'primary' : 'destructive'}
      mutation={mode === 'block' ? block : mode === 'unblock' ? unblock : release}
      refusal={openInvoices}
      onClose={onClose}
    />
  )
}
