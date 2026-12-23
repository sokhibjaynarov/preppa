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

type Mode = Props['mode']

/** The card already shows what the action was to do: a first try went through without an answer, or someone else did it. */
function isDone(cook: CookDetail, mode: Mode): boolean {
  if (mode === 'release') return !cook.hasOwner
  return (cook.status === 'suspended') === (mode === 'block')
}

/** The failures that say more than "try again later". */
function refusal(error: unknown, cook: CookDetail, mode: Mode): string | undefined {
  // Releasing waits until the cook's unpaid invoices are closed: the owner is told where.
  if (error instanceof ApiError && error.title === 'open_invoices') return t('cook.release.openInvoices', { count: error.count ?? 1 })
  // The server says "done already" in its own way for each action: 400 with `errors.status`, 409 for a release.
  const isRefusedAsDone = error instanceof ApiError && (error.fieldErrors.status !== undefined || error.title === 'cook_has_no_owner')
  return isRefusedAsDone || isDone(cook, mode) ? t(`cook.${mode}.already`) : undefined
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
      refusal={(error) => refusal(error, cook, mode)}
      onClose={onClose}
    />
  )
}
