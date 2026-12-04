import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { t } from '../i18n/index.ts'

type Props = {
  onRetry: () => void
  title?: string
}

/** A failed load with a retry. */
export function QueryError({ onRetry, title = t('common.loadError') }: Props) {
  return (
    <Banner
      status="error"
      title={title}
      endContent={<Button label={t('common.retry')} variant="secondary" size="sm" onClick={onRetry} />}
    />
  )
}
