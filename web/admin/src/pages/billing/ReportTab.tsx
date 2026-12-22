import { Card } from '@astryxdesign/core/Card'
import { Grid } from '@astryxdesign/core/Grid'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useBillingReport } from '../../api/billing.ts'
import type { BillingReportResponse } from '../../api/types.ts'
import type { BillingDebtor, BillingReportMonth } from '../../api/types.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatInstantDate, formatMoney, formatMonth, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel } from '../../i18n/labels.ts'

const MONTHS = 12

type MonthRow = BillingReportMonth & Record<string, unknown>
type DebtorRow = BillingDebtor & Record<string, unknown>

function monthColumns(): TableColumn<MonthRow>[] {
  return [
    { key: 'month', header: t('report.col.month'), width: proportional(1, { minWidth: 140 }), renderCell: (row) => formatMonth(row.month) },
    {
      key: 'received',
      header: t('report.col.received'),
      width: pixel(180),
      align: 'end',
      renderCell: (row) => <Text hasTabularNumbers>{formatMoney(row.received)}</Text>,
    },
    {
      key: 'billed',
      header: t('report.col.billed'),
      width: pixel(180),
      align: 'end',
      renderCell: (row) => <Text hasTabularNumbers>{formatMoney(row.billed)}</Text>,
    },
  ]
}

function debtorColumns(): TableColumn<DebtorRow>[] {
  return [
    {
      key: 'cookName',
      header: t('report.col.cook'),
      width: proportional(2, { minWidth: 160 }),
      renderCell: (row) => (
        <VStack gap={0}>
          <Link href={`/cooks/${row.cookId}?tab=billing`}>{row.cookName}</Link>
          <Text type="supporting" color="secondary">
            {cookStatusLabel(row.cookStatus)}
          </Text>
        </VStack>
      ),
    },
    {
      key: 'amount',
      header: t('report.col.amount'),
      width: pixel(170),
      align: 'end',
      renderCell: (row) => <Text hasTabularNumbers>{formatMoney(row.amount)}</Text>,
    },
    {
      key: 'invoices',
      header: t('report.col.invoices'),
      width: pixel(150),
      align: 'end',
      renderCell: (row) => <Text hasTabularNumbers>{formatNumber(row.invoices)}</Text>,
    },
    { key: 'oldestDueAt', header: t('report.col.oldestDue'), width: pixel(170), renderCell: (row) => formatInstantDate(row.oldestDueAt) },
  ]
}

function Figure({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <Card>
      <VStack gap={2}>
        <Heading level={4} accessibilityLevel={3} color="secondary">
          {label}
        </Heading>
        <Text type="display-3" hasTabularNumbers>
          {value}
        </Text>
        {hint && (
          <Text type="supporting" color="secondary">
            {hint}
          </Text>
        )}
      </VStack>
    </Card>
  )
}

/** Receipts by the Tashkent month paid, what is expected, the arrears (the dashboard's overdue figure) and debtors. */
export function ReportTab() {
  const report = useBillingReport(MONTHS)
  return <QueryView query={report}>{(data) => <Report data={data} />}</QueryView>
}

function Report({ data }: { data: BillingReportResponse }) {
  const { months, expected, arrears, debtors } = data

  return (
    <VStack gap={6}>
      <VStack gap={3} as="section" aria-label={t('report.summary')}>
        <Grid columns={{ minWidth: 220, repeat: 'fit' }} gap={4}>
          <Figure label={t('report.receivedThisMonth')} value={formatMoney(months[0]?.received ?? 0)} />
          <Figure label={t('report.expected')} value={formatMoney(expected)} hint={t('report.expectedHint')} />
          <Figure label={t('report.arrears')} value={formatMoney(arrears)} hint={t('report.arrearsHint', { count: debtors.length })} />
        </Grid>
      </VStack>
      <VStack gap={3} as="section" aria-labelledby="report-debtors">
        <Heading level={3} accessibilityLevel={2} id="report-debtors">
          {t('report.debtors')}
        </Heading>
        {debtors.length === 0 ? (
          <Text color="secondary">{t('report.debtorsEmpty')}</Text>
        ) : (
          <Table<DebtorRow>
            data={debtors.map((row) => ({ ...row }))}
            columns={debtorColumns()}
            idKey="cookId"
            density="balanced"
            aria-label={t('report.debtors')}
          />
        )}
      </VStack>
      <VStack gap={3} as="section" aria-labelledby="report-months">
        <Heading level={3} accessibilityLevel={2} id="report-months">
          {t('report.months')}
        </Heading>
        <Table<MonthRow>
          data={months.map((row) => ({ ...row }))}
          columns={monthColumns()}
          idKey="month"
          density="balanced"
          aria-label={t('report.months')}
        />
      </VStack>
    </VStack>
  )
}
