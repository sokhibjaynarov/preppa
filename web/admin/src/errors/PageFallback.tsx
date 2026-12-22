import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Page } from '../components/Page.tsx'
import { t } from '../i18n/index.ts'

/** One page failed: the navigation around it stays, and going to another page clears the error. */
export function PageFallback() {
  return (
    <Page label={t('app.title')}>
      <Banner
        status="error"
        title={t('common.pageError')}
        endContent={<Button label={t('common.reload')} variant="secondary" size="sm" onClick={() => window.location.reload()} />}
      />
    </Page>
  )
}
