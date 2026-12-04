import type { MarkedPaid, MenuSummary, SummaryLine, SummaryOffice } from '../../api/types.ts'
import { date, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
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
          <Section>
            <p>
              <strong>{date(data.date)}</strong> · {data.final ? t('summaryFinal') : t('summaryCurrent')}
            </p>
            <p>{t('ordersCount', { count: String(data.orders) })}</p>
            <p>{t('totalSum', { sum: money(data.total) })}</p>
          </Section>
          {data.orders === 0 && <Empty text={t('noOrders')} />}
          {data.orders > 0 && (
            <>
              <Section title={t('summaryKitchen')} labelled>
                <ul className="list">
                  {data.kitchen.map((line) => (
                    <li key={line.menuItemId}>{t('dishQty', { name: line.name, qty: String(line.qty) })}</li>
                  ))}
                </ul>
              </Section>
              <Section title={t('summaryPacking')} labelled>
                {data.offices.map((office) => (
                  <div key={office.officeId}>
                    <h3>{office.name}</h3>
                    <ul className="list">
                      {office.packing.map((order) => (
                        <li key={order.orderId}>
                          <strong>{order.customerName}</strong>
                          {order.late && <small className="muted"> · {t('lateOrder')}</small>}
                          <br />
                          <span>{lines(order.items)}</span>
                          {order.comment && (
                            <>
                              <br />
                              <small>{t('summaryComment', { comment: order.comment })}</small>
                            </>
                          )}
                          {order.gifts.map((gift) => (
                            <span key={gift}>
                              <br />
                              <small>{t('summaryGift', { gift })}</small>
                            </span>
                          ))}
                        </li>
                      ))}
                    </ul>
                  </div>
                ))}
              </Section>
              <Section title={t('summaryDelivery')} labelled>
                <ol className="list">
                  {data.offices.map((office) => (
                    <li key={office.officeId}>
                      <strong>{t('officeOrders', { office: office.name, orders: String(office.orders) })}</strong>
                      {(office.address || office.floorNote) && (
                        <>
                          <br />
                          <span>{[office.address, office.floorNote].filter(Boolean).join(', ')}</span>
                        </>
                      )}
                      {(office.contactName || office.contactPhone) && (
                        <>
                          <br />
                          <span>
                            {office.contactName}{' '}
                            {office.contactPhone && <a href={`tel:${office.contactPhone}`}>{office.contactPhone}</a>}
                          </span>
                        </>
                      )}
                      <br />
                      <span>{t('summaryCash', { sum: money(office.cash) })}</span>
                      {data.final && office.cash > 0 && <OfficeCashPaid summary={data} office={office} />}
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
