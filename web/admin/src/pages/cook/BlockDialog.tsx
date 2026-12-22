import { useBlockCook, useReleaseOwner, useUnblockCook } from '../../api/cooks.ts'
import type { CookDetail } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { ReasonDialog } from './ReasonDialog.tsx'

type Props = {
  cook: CookDetail
  mode: 'block' | 'unblock' | 'release'
  onClose: () => void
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
      onClose={onClose}
    />
  )
}
