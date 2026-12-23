import { Badge } from '@astryxdesign/core/Badge'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import { Table } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo, useState, type ReactNode } from 'react'
import { ApiError } from '../../api/client.ts'
import { useCookBot, useRefreshBotToken, useUnlinkBot } from '../../api/cooks.ts'
import type { BotSetupStep, CookBot, CookGroup, WebhookCheck } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, formatInstantDate, formatNumber, orDash } from '../../format/format.ts'
import { withColumnFloor } from '../../components/tableColumns.ts'
import { useNow } from '../../components/useNow.ts'
import { t } from '../../i18n/index.ts'
import {
  botStatusLabel,
  botStatusVariant,
  groupBotStatusLabel,
  groupBotStatusVariant,
  menuPostStatusLabel,
  menuPostStatusVariant,
  setupStepLabel,
} from '../../i18n/labels.ts'
import { mutationErrorTitle } from './mutationErrors.ts'
import { ReasonDialog } from './ReasonDialog.tsx'

type StepRow = BotSetupStep & Record<string, unknown>
type GroupRow = CookGroup & Record<string, unknown>

function stepColumns() {
  return withColumnFloor<StepRow>([
    { key: 'kind', header: t('bot.setup.col.step'), renderCell: (step) => setupStepLabel(step.kind) },
    {
      key: 'done',
      header: t('bot.setup.col.state'),
      renderCell: (step) => (
        <Badge variant={step.done ? 'success' : 'warning'} label={t(step.done ? 'bot.setup.done' : 'bot.setup.open')} />
      ),
    },
    { key: 'lastError', header: t('bot.setup.col.error'), renderCell: (step) => orDash(step.lastError) },
  ])
}

function groupColumns() {
  return withColumnFloor<GroupRow>([
    { key: 'title', header: t('bot.groups.col.title') },
    {
      key: 'memberCount',
      header: t('bot.groups.col.members'),
      align: 'end',
      renderCell: (group) => <Text hasTabularNumbers>{group.memberCount === null ? '—' : formatNumber(group.memberCount)}</Text>,
    },
    {
      key: 'botStatus',
      header: t('bot.groups.col.bot'),
      renderCell: (group) => (
        <VStack gap={1}>
          <Badge variant={groupBotStatusVariant(group.botStatus)} label={groupBotStatusLabel(group.botStatus)} />
          {group.botRemovedAt && (
            <Text type="supporting" color="secondary">
              {t('bot.groups.removedAt', { date: formatDateTime(group.botRemovedAt) })}
            </Text>
          )}
        </VStack>
      ),
    },
    { key: 'linkedAt', header: t('bot.groups.col.linkedAt'), renderCell: (group) => formatInstantDate(group.linkedAt) },
    {
      key: 'addressCount',
      header: t('bot.groups.col.addresses'),
      align: 'end',
      renderCell: (group) => <Text hasTabularNumbers>{formatNumber(group.addressCount)}</Text>,
    },
    {
      key: 'lastPost',
      header: t('bot.groups.col.lastPost'),
      renderCell: (group) =>
        group.lastPost === null ? (
          '—'
        ) : (
          <VStack gap={1}>
            <Badge variant={menuPostStatusVariant(group.lastPost.status)} label={menuPostStatusLabel(group.lastPost.status)} />
            {group.lastPost.postedAt && <Text type="supporting">{formatDateTime(group.lastPost.postedAt)}</Text>}
            {group.lastPost.error && (
              <Text type="supporting" color="secondary">
                {group.lastPost.error}
              </Text>
            )}
          </VStack>
        ),
    },
  ])
}

function Section({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <VStack gap={3} as="section" aria-labelledby={id}>
      <Heading level={3} accessibilityLevel={2} id={id}>
        {title}
      </Heading>
      {children}
    </VStack>
  )
}

function WebhookStatus({ webhook }: { webhook: WebhookCheck | null }) {
  const now = useNow()
  if (webhook === null) return <Text color="secondary">{t('bot.webhook.none')}</Text>
  const minutes = Math.max(0, Math.floor((now - new Date(webhook.checkedAt).getTime()) / 60_000))
  return (
    <VStack gap={3}>
      {webhook.checkError !== null && (
        <Banner status="error" title={t('bot.webhook.checkError', { error: webhook.checkError })} />
      )}
      {!webhook.urlMatches && webhook.checkError === null && (
        <Banner status="warning" title={t('bot.webhook.urlMismatch')} />
      )}
      <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
        <MetadataListItem label={t('bot.webhook')}>
          {minutes === 0 ? t('bot.webhook.checkedNow') : t('bot.webhook.checked', { minutes })}
        </MetadataListItem>
        <MetadataListItem label={t('bot.webhook.pending')}>{formatNumber(webhook.pendingUpdateCount)}</MetadataListItem>
        <MetadataListItem label={t('bot.webhook.lastError')}>
          {webhook.lastErrorAt === null
            ? t('bot.webhook.noError')
            : `${formatDateTime(webhook.lastErrorAt)}: ${orDash(webhook.lastErrorMessage)}`}
        </MetadataListItem>
      </MetadataList>
    </VStack>
  )
}

/** Owner only: asks for a confirmation, then fetches the bot's current token from Telegram again. */
function RefreshTokenButton({ cookId }: { cookId: number }) {
  const refresh = useRefreshBotToken(cookId)
  const showToast = useToast()
  const [isOpen, setIsOpen] = useState(false)

  function close() {
    setIsOpen(false)
    refresh.reset()
  }

  function confirm() {
    if (refresh.isPending) return
    refresh.mutate(undefined, {
      onSuccess: () => {
        showToast({ body: t('bot.refresh.done'), uniqueID: `bot-token-refreshed-${cookId}` })
        close()
      },
    })
  }

  return (
    <>
      <Button label={t('bot.refresh')} variant="secondary" onClick={() => setIsOpen(true)} />
      {isOpen && (
        <Dialog isOpen onOpenChange={(open) => !open && close()} purpose="form" width={520}>
          <VStack gap={4}>
            <DialogHeader title={t('bot.refresh.title')} onOpenChange={(open) => !open && close()} />
            <Text textWrap="pretty">{t('bot.refresh.description')}</Text>
            {refresh.isError && (
              <Banner status="error" title={mutationErrorTitle(refresh.error, t('bot.refresh.failed'), t('bot.refresh.failed'))} />
            )}
            <HStack gap={2} hAlign="end">
              <Button label={t('common.cancel')} variant="ghost" onClick={close} />
              <Button label={t('bot.refresh.submit')} isLoading={refresh.isPending} onClick={confirm} />
            </HStack>
          </VStack>
        </Dialog>
      )}
    </>
  )
}

/** Owner only, for a bot whose token is dead: takes it off the cook, who then creates another one. */
function UnlinkBotDialog({ cookId, bot, onClose }: { cookId: number; bot: CookBot; onClose: () => void }) {
  const unlink = useUnlinkBot(cookId)
  const showToast = useToast()

  function refusal(error: unknown): string | undefined {
    if (error instanceof ApiError && error.title === 'bot_active') return t('bot.unlink.active')
    // By a first try whose answer was lost, or by another owner: the server finds no bot to take off.
    if (bot.status === 'disabled' || (error instanceof ApiError && error.status === 404)) return t('bot.unlink.already')
    return undefined
  }

  return (
    <ReasonDialog
      title={t('bot.unlink.title')}
      description={t('bot.unlink.description', { username: bot.username })}
      note={t('bot.unlink.note')}
      submitLabel={t('bot.unlink.submit')}
      mutation={unlink}
      refusal={refusal}
      onDone={() => showToast({ body: t('bot.unlink.done'), uniqueID: `bot-unlinked-${cookId}` })}
      onClose={onClose}
    />
  )
}

function BotSection({ bot, cookId }: { bot: CookBot; cookId: number }) {
  const isOwner = useIsOwner()
  const [isUnlinking, setIsUnlinking] = useState(false)
  const steps = useMemo<StepRow[]>(() => bot.setupSteps.map((step) => ({ ...step })), [bot.setupSteps])
  return (
    <VStack gap={8}>
      <Section id="cook-bot-heading" title={t('bot.section')}>
        <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
          <MetadataListItem label={t('bot.username')}>
            <Link href={`https://t.me/${bot.username}`} isExternalLink>
              {`@${bot.username}`}
            </Link>
          </MetadataListItem>
          <MetadataListItem label={t('bot.status')}>
            <Badge variant={botStatusVariant(bot.status)} label={botStatusLabel(bot.status)} />
          </MetadataListItem>
          <MetadataListItem label={t('bot.mainWebApp')}>
            {bot.hasMainWebApp === null ? t('bot.mainWebApp.unknown') : t(bot.hasMainWebApp ? 'common.yes' : 'common.no')}
          </MetadataListItem>
        </MetadataList>
        {bot.status === 'disabled' && <Banner status="info" title={t('bot.unlinked')} />}
        {isOwner && bot.status !== 'disabled' && (
          <HStack gap={2} wrap="wrap">
            <RefreshTokenButton cookId={cookId} />
            {bot.status === 'token_revoked' && (
              <Button label={t('bot.unlink')} variant="destructive" onClick={() => setIsUnlinking(true)} />
            )}
          </HStack>
        )}
        {/* Not inside the button's condition: a refusal reads the bot again, and the dialog must stay to say why. */}
        {isUnlinking && <UnlinkBotDialog cookId={cookId} bot={bot} onClose={() => setIsUnlinking(false)} />}
      </Section>

      <Section id="cook-bot-webhook" title={t('bot.webhook')}>
        <WebhookStatus webhook={bot.webhook} />
      </Section>

      <Section id="cook-bot-setup" title={t('bot.setup')}>
        <Table<StepRow> data={steps} columns={stepColumns()} idKey="kind" hasHover aria-label={t('bot.setup.table')} />
      </Section>
    </VStack>
  )
}

/** "Bot va guruhlar": the cook's bot, its last webhook check and the linked groups; loaded only when the tab is open. */
export function BotTab({ cookId }: { cookId: number }) {
  const query = useCookBot(cookId)
  const groups = useMemo<GroupRow[]>(() => (query.data?.groups ?? []).map((group) => ({ ...group })), [query.data])

  return (
    <QueryView query={query}>
      {(data) =>
        data.bot === null ? (
          <EmptyState title={t('bot.empty')} description={t('bot.emptyDescription')} headingLevel={4} isCompact />
        ) : (
          <VStack gap={8}>
            <BotSection bot={data.bot} cookId={cookId} />
            <Section id="cook-bot-groups" title={t('bot.groups')}>
              <Table<GroupRow>
                data={groups}
                columns={groupColumns()}
                idKey="id"
                hasHover
                aria-label={t('bot.groups.table')}
                emptyState={<EmptyState title={t('bot.groups.empty')} isCompact headingLevel={4} />}
              />
            </Section>
          </VStack>
        )
      }
    </QueryView>
  )
}
