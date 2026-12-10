import { Badge } from '@astryxdesign/core/Badge'
import { t } from '../../i18n/index.ts'

/** A cook made in the panel and not handed over yet: no owner, no bot, no trial running. */
export function OwnerlessBadge() {
  return <Badge variant="warning" label={t('cooks.ownerless')} />
}
