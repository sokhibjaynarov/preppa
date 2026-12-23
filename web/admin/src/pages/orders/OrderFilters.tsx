import { Grid } from '@astryxdesign/core/Grid'
import { Selector } from '@astryxdesign/core/Selector'
import { TextInput } from '@astryxdesign/core/TextInput'
import { DateField } from '../../components/DateField.tsx'
import {
  ORDER_ADDRESS_KINDS,
  ORDER_PAID_FILTERS,
  ORDER_STATUSES,
  type OrderAddressKind,
  type OrderPaidStatus,
  type OrderStatus,
} from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import type { IsoDate } from '../../routing/urlValues.ts'
import { orderPaidLabel, orderStatusLabel } from '../../i18n/labels.ts'
import { errorStatus } from '../cook/mutationErrors.ts'

export type OrderFilterValues = {
  from: IsoDate
  to: IsoDate
  cookId?: number
  status?: OrderStatus
  paid?: OrderPaidStatus
  addressKind?: OrderAddressKind
}

type Props = {
  values: OrderFilterValues
  /** Why the dates cannot be asked for (`dateRangeError`). */
  rangeError?: string
  /** Every change; the page goes back to page 1. */
  onChange: (changes: Partial<OrderFilterValues>, options?: { replace?: boolean }) => void
}

/** Date range (menu dates, at most 92 days), cook id, status, payment and address kind. */
export function OrderFilters({ values, rangeError, onChange }: Props) {
  return (
    <Grid columns={{ minWidth: 180, repeat: 'fit' }} gap={3} role="search" aria-label={t('orders.filters')}>
      <DateField
        label={t('orders.filter.from')}
        value={values.from}
        onChange={(value) => {
          if (value) onChange({ from: value })
        }}
        width="100%"
      />
      <DateField
        label={t('orders.filter.to')}
        value={values.to}
        onChange={(value) => {
          if (value) onChange({ to: value })
        }}
        status={errorStatus(rangeError)}
        width="100%"
      />
      <TextInput
        label={t('orders.filter.cook')}
        value={values.cookId === undefined ? '' : String(values.cookId)}
        onChange={(value) => {
          const digits = value.replace(/\D/g, '')
          const id = Number(digits)
          onChange({ cookId: digits === '' || !Number.isSafeInteger(id) || id < 1 ? undefined : id }, { replace: true })
        }}
        autoComplete="off"
        width="100%"
      />
      <Selector
        label={t('orders.filter.status')}
        placeholder={t('orders.filter.any')}
        options={ORDER_STATUSES.map((value) => ({ value, label: orderStatusLabel(value) }))}
        value={values.status ?? null}
        onChange={(value) => onChange({ status: ORDER_STATUSES.find((status) => status === value) })}
        hasClear
        width="100%"
      />
      <Selector
        label={t('orders.filter.paid')}
        placeholder={t('orders.filter.any')}
        options={ORDER_PAID_FILTERS.map((value) => ({ value, label: orderPaidLabel(value) }))}
        value={values.paid ?? null}
        onChange={(value) => onChange({ paid: ORDER_PAID_FILTERS.find((paid) => paid === value) })}
        hasClear
        width="100%"
      />
      <Selector
        label={t('orders.filter.kind')}
        placeholder={t('orders.filter.any')}
        options={ORDER_ADDRESS_KINDS.map((value) => ({ value, label: t(`orders.kind.${value}`) }))}
        value={values.addressKind ?? null}
        onChange={(value) => onChange({ addressKind: ORDER_ADDRESS_KINDS.find((kind) => kind === value) })}
        hasClear
        width="100%"
      />
    </Grid>
  )
}
