import { useState } from 'react'
import type { ReactNode } from 'react'
import type { ReportBucket, ReportGranularity } from '../../api/types.ts'
import { formatPeriod, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { StatusPill } from '../../ui/display.tsx'
import { List, Row, RowButton } from '../../ui/list.tsx'
import { Empty, ErrorText, Loading, Screen, Section, Segmented } from '../../ui/ui.tsx'
import { useReports } from '../queries.ts'
import { useNavigation } from '../routes.ts'

const sum = (value: number) => t('sum', { sum: money(value) })

/** A figure of the picked period on the section background. */
function Figure({ label, value, negative }: { label: string; value: ReactNode; negative?: boolean }) {
  return (
    <div className="min-w-0 rounded-control bg-tg-bg px-3 py-2">
      <span className="block text-sm text-tg-hint">{label}</span>
      <b className={`block text-lg leading-tight tabular-nums break-words ${negative ? 'text-tg-danger' : ''}`}>{value}</b>
    </div>
  )
}

/**
 * The sales of every period as CSS bars, the picked one highlighted. Bars are narrower than a 44 px target, so the
 * chart is decoration only (`aria-hidden`): the periods are picked in the rows below it.
 */
function Chart({ buckets, selected }: { buckets: ReportBucket[]; selected: string }) {
  const top = Math.max(1, ...buckets.map((bucket) => bucket.sales))
  if (buckets.every((bucket) => bucket.sales === 0)) {
    return (
      <div data-chart className="mb-3 rounded-card bg-tg-section px-4 py-4 text-center text-tg-hint">
        {t('reportsNoSales')}
      </div>
    )
  }
  return (
    <div data-chart aria-hidden="true" className="mb-3 flex h-24 items-end gap-0.5 rounded-card bg-tg-section p-3">
      {buckets.map((bucket) => (
        <div
          key={bucket.start}
          className={`min-w-0 flex-1 rounded-t-sm ${bucket.start === selected ? 'bg-tg-button' : 'bg-tg-hint/30'}`}
          style={{ height: `${Math.max(3, Math.round((bucket.sales / top) * 100))}%` }}
        />
      ))}
    </div>
  )
}

function Heading({ children }: { children: ReactNode }) {
  return <h2 className="mt-4 mb-2 px-1 text-lg font-bold">{children}</h2>
}

/**
 * "Hisobotlar" (SPEC "Oshpaz paneli" 9, step 12): sales (orders on the period's menu dates, the admin's numbers) and
 * money (payments less refunds, on the day the money moved) by day, week or month; the picked period's dishes and
 * addresses; what customers owe now.
 */
export function ReportsScreen() {
  const navigation = useNavigation()
  const [granularity, setGranularity] = useState<ReportGranularity>('day')
  const [anchor, setAnchor] = useState<string | null>(null)
  const query = useReports(granularity, anchor)
  const report = query.data

  const pick = (value: ReportGranularity) => {
    setGranularity(value)
    setAnchor(null)
  }

  return (
    <Screen title={t('reportsTitle')}>
      <Segmented
        label={t('reportsPeriod')}
        value={granularity}
        onChange={pick}
        options={[
          { value: 'day', label: t('reportsDay') },
          { value: 'week', label: t('reportsWeek') },
          { value: 'month', label: t('reportsMonth') },
        ]}
      />
      <ErrorText error={query.error} onRetry={() => void query.refetch()} />
      {!report && query.isPending && <Loading />}
      {report && (
        <>
          <Section title={formatPeriod(report.granularity, report.selected.start, report.selected.end)} labelled>
            <p className="text-sm text-tg-hint">{t('reportsSales')}</p>
            <p className="mb-3 text-[30px] leading-tight font-extrabold tabular-nums break-words">{sum(report.selected.sales)}</p>
            <div className="grid grid-cols-2 gap-2">
              <Figure label={t('reportsNet')} value={sum(report.selected.net)} negative={report.selected.net < 0} />
              <Figure label={t('reportsOrders')} value={report.selected.orders} />
              <Figure label={t('reportsAverage')} value={sum(report.averageCheck)} />
            </div>
            {report.selected.refunded > 0 && (
              <p className="mt-2 text-sm">
                {t('reportsRefunded', { received: money(report.selected.received), refunded: money(report.selected.refunded) })}
              </p>
            )}
            <p className="mt-2 text-[13px] leading-snug text-tg-hint">{t('reportsNote')}</p>
          </Section>

          <Chart buckets={report.buckets} selected={report.selected.start} />

          <Heading>{t('reportsPeriods')}</Heading>
          <List label={t('reportsPeriods')}>
            {[...report.buckets].reverse().map((bucket) => {
              const picked = bucket.start === report.selected.start
              return (
                <li key={bucket.start}>
                  <button
                    type="button"
                    aria-pressed={picked}
                    onClick={() => setAnchor(bucket.start)}
                    className={`flex min-h-11 w-full items-center gap-3 px-4 py-3 text-left ${picked ? 'bg-tg-button/10' : ''}`}
                  >
                    <span className="min-w-0 flex-1 break-words">
                      <span className="block font-semibold">{formatPeriod(report.granularity, bucket.start, bucket.end)}</span>
                      <span className={`mt-0.5 block text-[13px] leading-snug ${bucket.net < 0 ? 'text-tg-danger' : 'text-tg-hint'}`}>
                        {t('reportsPeriodRow', { sum: money(bucket.net) })}
                      </span>
                    </span>
                    <span className="shrink-0 font-semibold tabular-nums">{sum(bucket.sales)}</span>
                  </button>
                </li>
              )
            })}
          </List>

          <Heading>{t('reportsDishes')}</Heading>
          {report.dishes.length === 0 ? (
            <Empty text={t('reportsEmpty')} />
          ) : (
            <List label={t('reportsDishes')}>
              {report.dishes.map((dish) => (
                <Row key={dish.isSet ? `set-${dish.setId}` : `dish-${dish.dishId}`}>
                  <span className="flex flex-wrap items-center gap-2">
                    <span className="font-semibold">{dish.name}</span>
                    {dish.isSet && <StatusPill tone="accent">{t('setPill')}</StatusPill>}
                  </span>
                  <span className="block text-[13px] text-tg-hint">{t('reportsDishRow', { qty: String(dish.qty), sum: money(dish.total) })}</span>
                </Row>
              ))}
            </List>
          )}

          <Heading>{t('reportsAddresses')}</Heading>
          {report.addresses.length === 0 ? (
            <Empty text={t('reportsEmpty')} />
          ) : (
            <List label={t('reportsAddresses')}>
              {report.addresses.map((address) => (
                <Row key={address.addressId ?? (address.pickup ? 'pickup' : 'personal')}>
                  <span className="block font-semibold">{address.pickup ? t('orderPickup') : address.personal ? t('reportsPersonal') : address.name}</span>
                  <span className="block text-[13px] text-tg-hint">
                    {t('reportsAddressRow', { orders: String(address.orders), sum: money(address.total) })}
                  </span>
                </Row>
              ))}
            </List>
          )}

          <List className="mt-4">
            <RowButton
              title={t('reportsUnpaid')}
              subtitle={t('reportsUnpaidRow', { customers: String(report.unpaid.customers) })}
              end={sum(report.unpaid.total)}
              onClick={() => navigation.push({ name: 'customers' })}
            />
          </List>
        </>
      )}
    </Screen>
  )
}
