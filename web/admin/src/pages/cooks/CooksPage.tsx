import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, StackItem, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useCallback, useState } from 'react'
import { useCooks, useCreateCookInvite, useExportCooksCsv, usePlans } from '../../api/cooks.ts'
import type { CookSort, SortDir } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { Page } from '../../components/Page.tsx'
import { PendingRows } from '../../components/PendingRows.tsx'
import { QueryView } from '../../components/QueryView.tsx'
import { t } from '../../i18n/index.ts'
import { CookFilters } from './CookFilters.tsx'
import { CooksTable } from './CooksTable.tsx'
import { CreateCookDialog } from './CreateCookDialog.tsx'
import { InviteLinkCard } from './InviteLinkCard.tsx'
import { useCookListParams } from './useCookListParams.ts'

export function CooksPage() {
  const isOwner = useIsOwner()
  const showToast = useToast()
  const { query, update, clear, hasFilters } = useCookListParams()
  const cooks = useCooks(query)
  const plans = usePlans()
  const exportCsv = useExportCooksCsv()
  const invite = useCreateCookInvite()
  const [isCreating, setIsCreating] = useState(false)

  const handleSortChange = useCallback(
    (sort: CookSort, dir: SortDir) => update({ sort, dir }),
    [update],
  )

  async function handleExport() {
    try {
      await exportCsv(query)
    } catch {
      showToast({ body: t('cooks.exportError'), type: 'error', uniqueID: 'cooks-csv-error' })
    }
  }

  return (
    <Page label={t('cooks.title')}>
      <HStack gap={3} vAlign="center" wrap="wrap">
        <StackItem size="fill">
          <Heading level={1}>{t('cooks.title')}</Heading>
        </StackItem>
        <Button label={t('cooks.export')} variant="secondary" clickAction={handleExport} />
        {isOwner && (
          <Button
            label={t('invite.button')}
            variant="secondary"
            clickAction={async () => {
              await invite.mutateAsync().catch(() => undefined)
            }}
          />
        )}
        {isOwner && <Button label={t('createCook.button')} variant="primary" onClick={() => setIsCreating(true)} />}
      </HStack>
      {isOwner && isCreating && <CreateCookDialog onClose={() => setIsCreating(false)} />}

      {isOwner && invite.isError && <Banner status="error" title={t('invite.error')} />}
      {isOwner && invite.data && <InviteLinkCard invite={invite.data} onClose={invite.reset} />}

      <CookFilters
        query={query}
        plans={plans.data ?? []}
        sources={cooks.data?.sources ?? []}
        onChange={update}
      />

      <QueryView query={cooks}>
        {(data) => (
          <PendingRows isPending={cooks.isPlaceholderData}>
            {data.items.length === 0 ? (
              <EmptyState
                title={t('cooks.empty')}
                description={t(hasFilters ? 'cooks.emptyFiltered' : 'cooks.emptyAll')}
                actions={
                  hasFilters ? <Button label={t('cooks.clearFilters')} variant="secondary" onClick={clear} /> : undefined
                }
              />
            ) : (
              <VStack gap={3}>
                <Text type="supporting" color="secondary" aria-live="polite">
                  {t('cooks.count', { count: data.items.length })}
                </Text>
                <CooksTable items={data.items} sort={query.sort} dir={query.dir} onSortChange={handleSortChange} />
              </VStack>
            )}
          </PendingRows>
        )}
      </QueryView>
    </Page>
  )
}
