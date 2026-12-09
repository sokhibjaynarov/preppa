import type { KitchenLine, MarkedPaid, MenuSummary, SummaryAddress, SummaryLine, SummaryOrder } from '../../api/types.ts'
import { date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { MapView } from '../../map/MapView.tsx'
import { addressDetails, placeName } from '../../ui/address.ts'
import { componentsText } from '../../ui/sets.ts'
import { Hero, Stat, StatusPill } from '../../ui/display.tsx'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { keys, useMenu, useMenuSummary, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

/**
 * A personal stop is named after its customer ("Aziz (Uy)"): two customers may both call theirs "Uy". Hidden from an
 * admin acting as the cook (step 14): "Aziz (Shaxsiy manzil)", no text and no point (so not on the map).
 */
const stopName = (address: SummaryAddress) =>
  address.kind === 'personal' && address.contactName ? `${address.contactName} (${placeName(address)})` : placeName(address)

/** "Tushlik set: 5 · alohida: 4" under a dish cooked for sets; nothing when it only sells alone. */
const sources = (line: KitchenLine) =>
  line.sources.some((source) => source.setName !== null)
    ? line.sources
        .map((source) =>
          source.setName === null ? t('kitchenAlone', { qty: String(source.qty) }) : t('kitchenSource', { name: source.setName, qty: String(source.qty) }),
        )
        .join(' · ')
    : null

const lines = (items: SummaryLine[]) => items.map((item) => t('dishQty', { name: item.name, qty: String(item.qty) })).join(', ')

/** "Hammasi to'landi" for an address: every unpaid cash order, once the courier brought the cash. */
function AddressCashPaid({ summary, address }: { summary: MenuSummary; address: SummaryAddress }) {
  const api = useApi()
  const paid = useSave(
    () => api.post<MarkedPaid>(`/api/cook/menus/${summary.menuId}/addresses/${address.addressId}/cash-paid`),
    [keys.summary(summary.menuId), keys.orders(summary.menuId)],
  )
  return (
    <>
      <Button onClick={() => paid.mutate(undefined)} busy={paid.isPending}>
        {t('addressCashPaid', { address: placeName(address) })}
      </Button>
      <ErrorText error={paid.error} />
    </>
  )
}

/** One order to pack: the customer, the lines (a set with its composition), the comment; a taxi order is marked. */
function PackingOrder({ order }: { order: SummaryOrder }) {
  return (
    <li className="grid py-2 break-words">
      <span>
        <strong>{order.customerName}</strong>
        {order.late && <small className="text-[13px] text-tg-hint"> · {t('lateOrder')}</small>}
        {order.fulfillment === 'taxi' && <small className="text-[13px] font-semibold"> · {t('orderTaxi')}</small>}
      </span>
      <span>{lines(order.items)}</span>
      {order.items
        .filter((item) => item.isSet && item.components && item.components.length > 0)
        .map((item) => (
          <small key={item.menuItemId} className="text-[13px] text-tg-hint">
            {t('packingSet', { name: item.name, items: componentsText(item.components!) })}
          </small>
        ))}
      {order.comment && <small className="text-[13px]">{t('summaryComment', { comment: order.comment })}</small>}
    </li>
  )
}

/**
 * Deadline summary (SPEC "Oshpaz paneli" 6), the same lists the platform bot sends: sold sets (step 17), kitchen (dish ×
 * portions, with what sets they go into),
 * packing (address → customer → dishes, comment; pickup orders apart) and delivery (addresses, address, contact, cash to collect).
 * Before the close it is the current state; after it, final.
 */
export function SummaryScreen({ menuId }: { menuId: number }) {
  const api = useApi()
  const navigation = useNavigation()
  const summary = useMenuSummary(menuId)
  const menu = useMenu(menuId)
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
              {data.sets.length > 0 && (
                <Section title={t('summarySets')} labelled>
                  <ul className="divide-y divide-tg-line">
                    {data.sets.map((set) => (
                      <li key={set.menuItemId} className="py-2 font-semibold">
                        {t('dishQty', { name: set.name, qty: String(set.qty) })}
                      </li>
                    ))}
                  </ul>
                </Section>
              )}
              <Section title={t('summaryKitchen')} labelled>
                {data.sets.length > 0 && <p className="mb-1 text-sm text-tg-hint">{t('summaryKitchenHint')}</p>}
                <ul className="divide-y divide-tg-line">
                  {data.kitchen.map((line) => (
                    <li key={line.dishId} className="grid py-2">
                      <span className="font-semibold">{t('dishQty', { name: line.name, qty: String(line.qty) })}</span>
                      {sources(line) && <small className="text-[13px] text-tg-hint">{sources(line)}</small>}
                    </li>
                  ))}
                </ul>
              </Section>
              <Section title={t('summaryPacking')} labelled>
                {data.addresses.map((address) => (
                  <div key={address.addressId} className="mb-3 last:mb-0">
                    <h3 className="mb-1 font-bold text-tg-link">{stopName(address)}</h3>
                    <ul className="divide-y divide-tg-line">
                      {address.packing.map((order) => (
                        <PackingOrder key={order.orderId} order={order} />
                      ))}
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
                {data.pickup && data.pickup.length > 0 && (
                  <div className="mb-3 last:mb-0">
                    <h3 className="mb-1 font-bold text-tg-link">{t('summaryPickupTitle')}</h3>
                    <ul className="divide-y divide-tg-line">
                      {data.pickup.map((order) => (
                        <PackingOrder key={order.orderId} order={order} />
                      ))}
                    </ul>
                  </div>
                )}
              </Section>
              <Section title={t('summaryDelivery')} labelled>
                {/* Step 13: after the close the stops can go to a courier as a link. */}
                {!data.final && menu.data && <p className="mb-3 text-sm text-tg-hint">{t('courierLinkLater', { time: time(menu.data.deadlineAt) })}</p>}
                {data.final && (
                  <div className="mb-3">
                    <Button variant="primary" block onClick={() => navigation.push({ name: 'courier', menuId })}>
                      {t('courierOpen')}
                    </Button>
                  </div>
                )}
                {/* Pins numbered as the list; an address without a point (a phone customer's, typed by the cook) is only listed. */}
                <MapView
                  api={api}
                  markers={data.addresses.flatMap((address, index) =>
                    address.lat != null && address.lng != null
                      ? [{ id: address.addressId, lat: address.lat, lng: address.lng, label: stopName(address), number: index + 1 }]
                      : [],
                  )}
                />
                <ol className="divide-y divide-tg-line">
                  {data.addresses.map((address, index) => (
                    <li key={address.addressId} className="grid gap-0.5 py-3 break-words">
                      <strong>
                        {data.addresses.length > 1 && `${index + 1}. `}
                        {t('addressOrders', { address: stopName(address), orders: String(address.orders) })}
                        {address.packing.some((order) => order.fulfillment === 'taxi') && ` (${t('summaryTaxi')})`}
                      </strong>
                      {addressDetails(address) && <span className="text-sm">{addressDetails(address)}</span>}
                      {address.note && <span className="text-sm text-tg-hint">{address.note}</span>}
                      {(address.contactName || address.contactPhone) && (
                        <span className="text-sm">
                          {address.contactName}{' '}
                          {address.contactPhone && (
                            <a className="inline-flex min-h-11 items-center font-semibold text-tg-link" href={`tel:${address.contactPhone}`}>
                              {address.contactPhone}
                            </a>
                          )}
                        </span>
                      )}
                      <span className="font-semibold">{t('summaryCash', { sum: money(address.cash) })}</span>
                      {data.final && address.cash > 0 && (
                        <div className="mt-2">
                          <AddressCashPaid summary={data} address={address} />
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
