import { useState } from 'react'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { List, RowButton } from '../../ui/list.tsx'
import { Check, Empty, ErrorText, Field, Loading, Screen } from '../../ui/ui.tsx'
import { useCustomerDebts } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/**
 * "Mijozlar va qarzlar" (SPEC "Oshpaz paneli" 8, step 10): every customer with what they owe, debtors first. Search and
 * the "only debtors" switch go to the server; a row opens the customer's card.
 */
export function CustomersScreen() {
  const navigation = useNavigation()
  const [query, setQuery] = useState('')
  const [debtOnly, setDebtOnly] = useState(false)
  const customers = useCustomerDebts(query, debtOnly)
  const filtered = query.trim() !== '' || debtOnly

  return (
    <Screen title={t('customersTitle')}>
      <Field label={t('customersSearch')} type="search" value={query} onChange={(event) => setQuery(event.target.value)} autoComplete="off" />
      <Check label={t('customersDebtOnly')} checked={debtOnly} onChange={setDebtOnly} />
      {customers.isPending && <Loading />}
      <ErrorText error={customers.error} onRetry={() => void customers.refetch()} />
      {customers.data && customers.data.length === 0 && (
        <Empty text={t(debtOnly && !query.trim() ? 'customersNoDebtors' : filtered ? 'customersNotFound' : 'customersEmpty')} />
      )}
      {customers.data && customers.data.length > 0 && (
        <List label={t('customersTitle')}>
          {customers.data.map((customer) => (
            <RowButton
              key={customer.id}
              title={customer.firstName}
              subtitle={
                [customer.phone, customer.creditLimit !== null ? t('customerLimit', { amount: money(customer.creditLimit) }) : null]
                  .filter(Boolean)
                  .join(' · ') || undefined
              }
              end={customer.debt > 0 ? <span className="text-tg-danger">{t('sum', { sum: money(customer.debt) })}</span> : <span className="text-tg-hint">—</span>}
              onClick={() => navigation.push({ name: 'customer', id: customer.id })}
            />
          ))}
        </List>
      )}
    </Screen>
  )
}
