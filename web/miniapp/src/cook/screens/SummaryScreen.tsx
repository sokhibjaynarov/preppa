import type { MarkedPaid, MenuSummary, SummaryLine, SummaryOffice } from '../../api/types.ts'
import { date, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Hero, Stat, StatusPill } from '../../ui/display.tsx'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { keys, useMenuSummary, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'

const lines = (items: SummaryLine[]) => items.map((item) => t('dishQty', { name: item.name, qty: String(item.qty) })).join(', ')

/** "Hammasi to'landi" for an office: every unpaid cash order, once the courier brought the cash. */
function OfficeCashPaid({ summary, office }: { summary: MenuSummary; office: SummaryOffice }) {
  const api = useApi()
  const paid = useSave(
    () => api.post<MarkedPaid>(`/api/cook/menus/${summary.menuId}/offices/${office.officeId}/cash-paid`),
    [keys.summary(summary.menuId), keys.orders(summary.menuId)],
  )
  return (
    <>
      <Button onClick={() => paid.mutate(undefined)} busy={paid.isPending}>
        {t('officeCashPaid', { office: office.name })}
      </Button>
      <ErrorText error={paid.error} />
    </>
  )
}

/**
 * Deadline summary (SPEC "Oshpaz paneli" 6), the same lists the platform bot sends: kitchen (dish × portions),
 * packing (office → customer → dishes, comment, gift) and delivery (offices, address, contact, cash to collect).
 * Before the close it is the current state; after it, final.
 */
export function SummaryScreen({ menuId }: { menuId: number }) {
  const summary = useMenuSummary(menuId)
  const data = summary.data

  return (
    <Screen title={t('summaryTitle')}>
      {summary.isPending && <Loading />}
      <ErrorText error={summary.error} onRetry={() => void summary.refetch()} />
      {data && (
        <>
          <Hero badge={<StatusPill tone="inverse">{data.final ? t('summaryFinal') : t('summaryCurrent')}</StatusPill>} label={date(data.date)}>
            <Stat value={data.orders} label={t('statOrders')} />
            <Stat value={money(data.total)} label={t('statTotal')} />
          </Hero>
          {data.orders === 0 && <Empty text={t('noOrders')} />}
          {data.orders > 0 && (
            <>
              <Section title={t('summaryKitchen')} labelled>
                <ul className="divide-y divide-tg-line">
                  {data.kitchen.map((line) => (
                    <li key={line.menuItemId} className="py-2 font-semibold">
                      {t('dishQty', { name: line.name, qty: String(line.qty) })}
                    </li>
                  ))}
                </ul>
              </Section>
              <Section title={t('summaryPacking')} labelled>
                {data.offices.map((office) => (
                  <div key={office.officeId} className="mb-3 last:mb-0">
                    <h3 className="mb-1 font-bold text-tg-link">{office.name}</h3>
                    <ul className="divide-y divide-tg-line">
                      {office.packing.map((order) => (
                        <li key={order.orderId} className="grid py-2 break-words">
                          <span>
                            <strong>{order.customerName}</strong>
                            {order.late && <small className="text-[13px] text-tg-hint"> · {t('lateOrder')}</small>}
                          </span>
                          <span>{lines(order.items)}</span>
                          {order.comment && <small className="text-[13px]">{t('summaryComment', { comment: order.comment })}</small>}
                          {order.gifts.map((gift) => (
                            <small key={gift} className="text-[13px] text-success">
                              {t('summaryGift', { gift })}
                            </small>
                          ))}
                        </li>
                      ))}
                    </ul>
                  </div>
                ))}
              </Section>
              <Section title={t('summaryDelivery')} labelled>
                <ol className="divide-y divide-tg-line">
                  {data.offices.map((office) => (
                    <li key={office.officeId} className="grid gap-0.5 py-3 break-words">
                      <strong>{t('officeOrders', { office: office.name, orders: String(office.orders) })}</strong>
                      {(office.address || office.floorNote) && <span className="text-sm">{[office.address, office.floorNote].filter(Boolean).join(', ')}</span>}
                      {(office.contactName || office.contactPhone) && (
                        <span className="text-sm">
                          {office.contactName}{' '}
                          {office.contactPhone && (
                            <a className="inline-flex min-h-11 items-center font-semibold text-tg-link" href={`tel:${office.contactPhone}`}>
                              {office.contactPhone}
                            </a>
                          )}
                        </span>
                      )}
                      <span className="font-semibold">{t('summaryCash', { sum: money(office.cash) })}</span>
                      {data.final && office.cash > 0 && (
                        <div className="mt-2">
                          <OfficeCashPaid summary={data} office={office} />
                        </div>
                      )}
                    </li>
                  ))}
                </ol>
              </Section>
            </>
          )}
        </>
      )}
    </Screen>
  )
}
