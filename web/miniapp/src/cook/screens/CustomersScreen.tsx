import { Fragment, useState } from 'react'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Hero, Stat } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { Empty, Field, LoadError, Loading, Screen } from '../../ui/ui.tsx'
import { initials, paidState, shortDate } from '../customerFormat.ts'
import { useCustomerDebts } from '../queries.ts'
import { useNavigation } from '../routes.ts'

type Filter = 'all' | 'unpaid' | 'paid'

const som = (value: number) => t('sum', { sum: money(value) })

/**
 * "Mijozlar" (SPEC "Oshpaz paneli" 8): the total unpaid on top, filter chips with counts, and one clearly labelled row per
 * customer: avatar, name, address, order count and last order, and "To'lanmagan" with the sum, "To'langan", or that the
 * menu of their order is still open (`paidState`).
 * Search goes to the server; the chips filter the loaded list (the server sends at most 200 rows, the biggest unpaid first,
 * so the total is complete unless more than 200 customers owe).
 */
export function CustomersScreen() {
  const navigation = useNavigation()
  const [query, setQuery] = useState('')
  const [filter, setFilter] = useState<Filter>('all')
  const customers = useCustomerDebts(query)
  const all = customers.data ?? []
  const owing = all.filter((customer) => paidState(customer) === 'unpaid')
  const totalDue = owing.reduce((sum, customer) => sum + customer.debt, 0)
  const settled = all.filter((customer) => paidState(customer) === 'paid')
  const shown = filter === 'unpaid' ? owing : filter === 'paid' ? settled : all
  const chips: { value: Filter; label: string; count: number }[] = [
    { value: 'all', label: t('customersFilterAll'), count: all.length },
    { value: 'unpaid', label: t('customersFilterUnpaid'), count: owing.length },
    { value: 'paid', label: t('customersFilterPaid'), count: settled.length },
  ]

  return (
    <Screen title={t('customersTitle')}>
      {customers.data && !query.trim() && (
        <Hero label={t('customersTotalDue')} value={som(totalDue)}>
          <Stat value={owing.length} label={t('customersStatDebtors')} />
          <Stat value={all.length} label={t('customersStatAll')} />
        </Hero>
      )}
      {/* With the sum above them, not before it: a chip must not move away from under a finger. */}
      {!customers.isPending && (
        <>
          <Field label={t('customersSearch')} type="search" value={query} onChange={(event) => setQuery(event.target.value)} autoComplete="off" />
          {/* As wide as their words and counts need; what does not fit takes the next line. */}
          <div role="group" aria-label={t('customersFilters')} className="mb-3 flex flex-wrap gap-2">
            {chips.map((chip) => (
              <button
                key={chip.value}
                type="button"
                aria-pressed={filter === chip.value}
                onClick={() => setFilter(chip.value)}
                className="min-h-11 grow rounded-full bg-tg-section px-3 text-sm font-semibold whitespace-nowrap aria-pressed:bg-tg-text aria-pressed:text-tg-bg"
              >
                {chip.label} <span className="tabular-nums opacity-70">{chip.count}</span>
              </button>
            ))}
          </div>
        </>
      )}
      {customers.isPending && <Loading />}
      <LoadError query={customers} />
      {customers.data && shown.length === 0 && (
        <Empty text={t(query.trim() ? 'customersNotFound' : filter === 'unpaid' ? 'customersNoDebtors' : all.length === 0 ? 'customersEmpty' : owing.length === all.length ? 'customersAllUnpaid' : 'customersNotFound')} />
      )}
      {shown.length > 0 && (
        <List label={t('customersTitle')}>
          {shown.map((customer) => {
            const state = paidState(customer)
            const owes = state === 'unpaid'
            const meta =
              customer.orderCount === 0
                ? [t('customerNoOrders')]
                : [t('customerOrdersCount', { count: String(customer.orderCount) }), customer.lastOrderDate && t('customerLastOrder', { date: shortDate(customer.lastOrderDate) })].filter(Boolean)
            return (
              <RowButton
                key={customer.id}
                chevron={false}
                media={
                  <span
                    aria-hidden="true"
                    className={`grid size-9 shrink-0 place-items-center rounded-full text-sm font-bold ${owes ? 'bg-tg-danger/15 text-tg-danger-ink' : 'bg-tg-hint/15'}`}
                  >
                    {initials(customer.firstName)}
                  </span>
                }
                title={customer.firstName}
                subtitle={
                  <>
                    {customer.addressName && <span className="block">{customer.addressName}</span>}
                    <span className="block">
                      {meta.map((part, index) => (
                        <Fragment key={index}>
                          {/* The space is outside, or the line could not break there and would run under the sum. */}
                          {index > 0 && ' '}
                          <span className="whitespace-nowrap">
                            {part}
                            {index < meta.length - 1 && ' ·'}
                          </span>
                        </Fragment>
                      ))}
                    </span>
                  </>
                }
                end={
                  owes ? (
                    <span className="block text-right">
                      <span className="block text-xs font-semibold text-tg-hint">{t('customerDebtTotal')}</span>
                      <span className="block text-tg-danger tabular-nums">{som(customer.debt)}</span>
                    </span>
                  ) : state === 'paid' ? (
                    <span className="flex items-center gap-1 text-sm text-success">
                      <Icon name="check" size={16} />
                      {t('customersFilterPaid')}
                    </span>
                  ) : (
                    state === 'waiting' && <span className="block max-w-24 text-right text-sm wrap-normal">{t('customerMenuOpen')}</span>
                  )
                }
                onClick={() => navigation.push({ name: 'customer', id: customer.id })}
              />
            )
          })}
        </List>
      )}
    </Screen>
  )
}
