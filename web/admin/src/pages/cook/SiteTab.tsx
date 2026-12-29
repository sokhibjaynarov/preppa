import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState } from 'react'
import { ApiError } from '../../api/client.ts'
import { useCookSite, useUpdateCookSite } from '../../api/cooks.ts'
import type { CookSite, SiteFunnel } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, formatNumber, orDash } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { ReasonDialog } from './ReasonDialog.tsx'

type Change = 'name' | 'on' | 'off'

/** The server's rule for a name (`SiteSlug.IsValid`). */
const isName = (name: string) => /^[a-z][a-z0-9-]{1,28}[a-z0-9]$/.test(name) && !name.includes('--')

function refusal(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return undefined
  if (error.title === 'slug_taken') return t('site.error.taken')
  if (error.title === 'slug_reserved') return t('site.error.reserved')
  if (error.title === 'site_changed') return t('site.error.changed')
  return undefined
}

function ChangeDialog({ cookId, site, change, onClose }: { cookId: number; site: CookSite; change: Change; onClose: () => void }) {
  const update = useUpdateCookSite(cookId)
  const showToast = useToast()
  const [typed, setTyped] = useState(site.slug ?? site.suggestion ?? '')
  const isNew = site.slug === null
  const name = change === 'name' ? typed.trim().toLowerCase() : (site.slug ?? '')
  const address = `${site.slug}${site.hostSuffix}`
  const words = {
    name: isNew
      ? { title: t('site.create'), description: t('site.create.description') }
      : { title: t('site.rename'), description: t('site.rename.description') },
    on: { title: t('site.turnOn'), description: t('site.turnOn.description', { address }) },
    off: { title: t('site.turnOff'), description: t('site.turnOff.description', { address }) },
  }[change]

  return (
    <ReasonDialog
      title={words.title}
      description={words.description}
      submitLabel={words.title}
      variant={change === 'off' ? 'destructive' : 'primary'}
      isReady={isName(name) && (change !== 'name' || name !== site.slug)}
      mutation={{
        ...update,
        mutate: (reason, options) =>
          update.mutate(
            {
              slug: name,
              enabled: change === 'name' ? isNew || site.enabled : change === 'on',
              reason,
              expectedSlug: site.slug,
              expectedEnabled: site.enabled,
            },
            options,
          ),
      }}
      refusal={refusal}
      onDone={() => showToast({ body: t('site.saved'), uniqueID: `site-saved-${cookId}` })}
      onClose={onClose}
    >
      {change === 'name' && (
        <TextInput
          label={t('site.name')}
          description={t('site.name.hint')}
          value={typed}
          onChange={setTyped}
          autoComplete="off"
          isRequired
          width="100%"
        />
      )}
    </ReasonDialog>
  )
}

function Funnel({ funnel }: { funnel: SiteFunnel }) {
  const steps = [
    { label: t('site.funnel.visits'), value: funnel.visits },
    { label: t('site.funnel.carts'), value: funnel.carts },
    { label: t('site.funnel.opened'), value: funnel.cartsOpened },
    { label: t('site.funnel.orders'), value: funnel.orders },
  ]
  return (
    <VStack gap={3} as="section" aria-labelledby="cook-site-funnel">
      <Heading level={3} accessibilityLevel={2} id="cook-site-funnel">
        {t('site.funnel')}
      </Heading>
      <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
        {steps.map((step) => (
          <MetadataListItem key={step.label} label={step.label}>
            <Text hasTabularNumbers>{formatNumber(step.value)}</Text>
          </MetadataListItem>
        ))}
      </MetadataList>
      <Text type="supporting" color="secondary" textWrap="pretty">
        {t('site.funnel.note')}
      </Text>
    </VStack>
  )
}

function Site({ site, onChange }: { site: CookSite; onChange: (change: Change) => void }) {
  const isOwner = useIsOwner()
  if (site.slug === null) {
    return (
      <EmptyState
        title={t('site.none')}
        headingLevel={2}
        description={t('site.noneDescription')}
        actions={isOwner ? <Button label={t('site.create')} variant="secondary" onClick={() => onChange('name')} /> : undefined}
      />
    )
  }

  const address = `${site.slug}${site.hostSuffix}`
  return (
    <VStack gap={8}>
      <VStack gap={3} as="section" aria-labelledby="cook-site-heading">
        <Heading level={3} accessibilityLevel={2} id="cook-site-heading">
          {t('site.section')}
        </Heading>
        <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
          <MetadataListItem label={t('site.address')}>
            {site.enabled && site.url ? (
              <Link href={site.url} isExternalLink>
                {address}
              </Link>
            ) : (
              address
            )}
          </MetadataListItem>
          <MetadataListItem label={t('site.status')}>
            <Badge variant={site.enabled ? 'success' : 'neutral'} label={t(site.enabled ? 'site.status.on' : 'site.status.off')} />
          </MetadataListItem>
          <MetadataListItem label={t('site.about')}>{orDash(site.about)}</MetadataListItem>
          <MetadataListItem label={t('site.instagram')}>
            {site.instagram === null ? (
              '—'
            ) : (
              <Link href={`https://www.instagram.com/${site.instagram}/`} isExternalLink>
                {`@${site.instagram}`}
              </Link>
            )}
          </MetadataListItem>
          <MetadataListItem label={t('site.updatedAt')}>{formatDateTime(site.updatedAt)}</MetadataListItem>
          {site.oldSlugs.length > 0 && <MetadataListItem label={t('site.oldNames')}>{site.oldSlugs.join(', ')}</MetadataListItem>}
        </MetadataList>
        {isOwner && (
          <HStack gap={2} wrap="wrap">
            <Button label={t('site.rename')} variant="secondary" onClick={() => onChange('name')} />
            {site.enabled ? (
              <Button label={t('site.turnOff')} variant="destructive" onClick={() => onChange('off')} />
            ) : (
              <Button label={t('site.turnOn')} variant="secondary" onClick={() => onChange('on')} />
            )}
          </HStack>
        )}
      </VStack>
      <Funnel funnel={site.funnel} />
    </VStack>
  )
}

/** "Sayt" (21-qadam): the cook's public site and how it did; the owner renames it and turns it on or off. */
export function SiteTab({ cookId }: { cookId: number }) {
  const query = useCookSite(cookId)
  const [change, setChange] = useState<Change | null>(null)
  return (
    <QueryView query={query}>
      {(site) =>
        site.hostSuffix === null ? (
          <EmptyState title={t('site.off.server')} headingLevel={2} />
        ) : (
          <>
            <Site site={site} onChange={setChange} />
            {/* Not next to its button, which may be gone after a refusal has read the site again. */}
            {change !== null && <ChangeDialog cookId={cookId} site={site} change={change} onClose={() => setChange(null)} />}
          </>
        )
      }
    </QueryView>
  )
}
