import { Badge } from '@astryxdesign/core/Badge'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Table, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo, useState, type ReactNode } from 'react'
import { useOpenHangfire } from '../../api/hangfire.ts'
import { useMonitoring } from '../../api/monitoring.ts'
import type { RecurringJob, WebhookMonitor } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { Page } from '../../components/Page.tsx'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, formatNumber, orDash } from '../../format/format.ts'
import { useNow } from '../../components/useNow.ts'
import { withColumnFloor } from '../../components/tableColumns.ts'
import { t } from '../../i18n/index.ts'
import { jobLabel, jobStateLabel, type StatusBadgeVariant } from '../../i18n/labels.ts'
import { BotErrorsPanel } from './BotErrorsPanel.tsx'
import { OutboxPanel } from './OutboxPanel.tsx'

type WebhookRow = WebhookMonitor & Record<string, unknown>
type JobRow = RecurringJob & Record<string, unknown>

function jobStateVariant(state: string | null): StatusBadgeVariant {
  switch (state) {
    case 'Succeeded':
      return 'success'
    case 'Failed':
      return 'error'
    case 'Processing':
    case 'Enqueued':
    case 'Scheduled':
      return 'info'
    default:
      return 'neutral'
  }
}

function minutesAgo(iso: string, now: number): number {
  return Math.max(0, Math.floor((now - new Date(iso).getTime()) / 60_000))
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

/** What is wrong, in two words, and under it the whole sentence: a badge cuts a text that is longer than its column. */
function Problem({ variant, label, text }: { variant: StatusBadgeVariant; label: string; text: string }) {
  return (
    <VStack gap={1} hAlign="start">
      <Badge variant={variant} label={label} />
      <Text type="supporting" color="secondary">
        {text}
      </Text>
    </VStack>
  )
}

function WebhooksTable({ webhooks }: { webhooks: WebhookMonitor[] }) {
  const now = useNow()
  const rows = useMemo<WebhookRow[]>(() => webhooks.map((hook) => ({ ...hook })), [webhooks])
  const columns: TableColumn<WebhookRow>[] = [
    {
      key: 'botUsername',
      header: t('monitoring.webhooks.col.bot'),
      renderCell: (row) => (row.botUsername ? `@${row.botUsername}` : t('errors.platform')),
    },
    { key: 'cookName', header: t('monitoring.webhooks.col.cook'), renderCell: (row) => orDash(row.cookName) },
    {
      key: 'checkedAt',
      header: t('monitoring.webhooks.col.checked'),
      renderCell: (row) => {
        const minutes = minutesAgo(row.checkedAt, now)
        return minutes === 0 ? t('bot.webhook.checkedNow') : t('bot.webhook.checked', { minutes })
      },
    },
    {
      key: 'pendingUpdateCount',
      header: t('monitoring.webhooks.col.pending'),
      align: 'end',
      renderCell: (row) => <Text hasTabularNumbers>{formatNumber(row.pendingUpdateCount)}</Text>,
    },
    {
      key: 'lastErrorMessage',
      header: t('bot.webhook.lastError'),
      width: proportional(2, { minWidth: 240 }),
      renderCell: (row) =>
        row.lastErrorAt === null ? '—' : `${formatDateTime(row.lastErrorAt)}: ${orDash(row.lastErrorMessage)}`,
    },
    {
      key: 'urlMatches',
      header: t('monitoring.webhooks.col.problem'),
      width: proportional(2, { minWidth: 200 }),
      renderCell: (row) => {
        if (row.checkError !== null) return <Problem variant="error" label={t('monitoring.webhooks.failed')} text={row.checkError} />
        if (!row.urlMatches) return <Problem variant="warning" label={t('monitoring.webhooks.mismatch')} text={t('bot.webhook.urlMismatch')} />
        return <Badge variant="success" label={t('monitoring.webhooks.ok')} />
      },
    },
  ]
  return (
    <Table<WebhookRow>
      data={rows}
      columns={withColumnFloor(columns)}
      idKey="botId"
      hasHover
      aria-label={t('monitoring.webhooks.table')}
      emptyState={<EmptyState title={t('monitoring.webhooks.empty')} isCompact headingLevel={4} />}
    />
  )
}

function jobColumns() {
  return withColumnFloor<JobRow>([
    {
      key: 'id',
      header: t('monitoring.jobs.col.id'),
      renderCell: (row) => (
        <VStack gap={1}>
          <Text>{jobLabel(row.id)}</Text>
          {jobLabel(row.id) !== row.id && (
            <Text type="supporting" color="secondary">
              {row.id}
            </Text>
          )}
        </VStack>
      ),
    },
    { key: 'cron', header: t('monitoring.jobs.col.cron'), renderCell: (row) => orDash(row.cron) },
    { key: 'lastRunAt', header: t('monitoring.jobs.col.last'), renderCell: (row) => formatDateTime(row.lastRunAt) },
    {
      key: 'lastState',
      header: t('monitoring.jobs.col.state'),
      renderCell: (row) => (row.lastState === null ? '—' : <Badge variant={jobStateVariant(row.lastState)} label={jobStateLabel(row.lastState)} />),
    },
    { key: 'nextRunAt', header: t('monitoring.jobs.col.next'), renderCell: (row) => formatDateTime(row.nextRunAt) },
    { key: 'lastError', header: t('monitoring.jobs.col.error'), width: proportional(3, { minWidth: 240 }), renderCell: (row) => orDash(row.lastError) },
  ])
}

function JobsTable({ jobs }: { jobs: RecurringJob[] }) {
  const rows = useMemo<JobRow[]>(() => jobs.map((job) => ({ ...job })), [jobs])
  return (
    <Table<JobRow>
      data={rows}
      columns={jobColumns()}
      idKey="id"
      hasHover
      aria-label={t('monitoring.jobs.table')}
      emptyState={<EmptyState title={t('monitoring.jobs.empty')} isCompact headingLevel={4} />}
    />
  )
}

/** The Hangfire dashboard stays owner only: support never sees this button. */
function OpenHangfireButton() {
  const openHangfire = useOpenHangfire()
  const showToast = useToast()
  const [isOpening, setIsOpening] = useState(false)

  async function handleClick() {
    if (isOpening) return
    setIsOpening(true)
    try {
      await openHangfire()
    } catch {
      showToast({ body: t('nav.hangfireError'), type: 'error', uniqueID: 'hangfire-error' })
    } finally {
      setIsOpening(false)
    }
  }

  return (
    <HStack>
      <Button label={t('monitoring.openHangfire')} variant="secondary" isLoading={isOpening} onClick={() => void handleClick()} />
    </HStack>
  )
}

/** "Texnik monitoring" (SPEC): webhooks, the message queue, recurring jobs and bot errors; support may read it. */
export function MonitoringPage() {
  const monitoring = useMonitoring()
  const isOwner = useIsOwner()

  return (
    <Page label={t('monitoring.title')}>
      <Heading level={1}>{t('monitoring.title')}</Heading>
      <QueryView query={monitoring}>
        {(data) => (
          <VStack gap={8}>
            <Section id="monitoring-webhooks" title={t('monitoring.webhooks')}>
              <WebhooksTable webhooks={data.webhooks} />
            </Section>
            <Section id="monitoring-outbox" title={t('monitoring.outbox')}>
              <OutboxPanel outbox={data.outbox} />
            </Section>
            <Section id="monitoring-jobs" title={t('monitoring.jobs')}>
              {data.jobs.available ? (
                <JobsTable jobs={data.jobs.items} />
              ) : (
                <Banner status="warning" title={t('monitoring.jobs.unavailable')} />
              )}
              {isOwner && <OpenHangfireButton />}
            </Section>
          </VStack>
        )}
      </QueryView>
      <Section id="monitoring-errors" title={t('monitoring.errors')}>
        <BotErrorsPanel hasFilters tableLabel={t('monitoring.errors.table')} />
      </Section>
    </Page>
  )
}
