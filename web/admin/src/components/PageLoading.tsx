import { Center } from '@astryxdesign/core/Center'
import { Spinner } from '@astryxdesign/core/Spinner'
import { t } from '../i18n/index.ts'

export function PageLoading() {
  return (
    <Center axis="both" padding={10}>
      <Spinner size="lg" aria-label={t('common.loading')} />
    </Center>
  )
}
