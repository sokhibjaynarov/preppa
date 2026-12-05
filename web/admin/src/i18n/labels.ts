import type { Activity, CookStatus, InvoiceListItem, MenuStatus, PaymentMethod } from '../api/types.ts'
import { t } from './index.ts'

export type StatusBadgeVariant = 'success' | 'info' | 'warning' | 'error' | 'neutral'

export function cookStatusLabel(status: CookStatus): string {
  return t(`status.${status}`)
}

export function cookStatusVariant(status: CookStatus): StatusBadgeVariant {
  switch (status) {
    case 'active':
      return 'success'
    case 'trial':
      return 'info'
    case 'past_due':
      return 'warning'
    case 'suspended':
      return 'error'
    case 'churned':
      return 'neutral'
  }
}

export function menuStatusLabel(status: MenuStatus): string {
  return t(`menuStatus.${status}`)
}

export function activityLabel(activity: Activity): string {
  return t(`activity.${activity}`)
}

/** Pending past its due time shows as "Muddati o‘tgan". */
export function invoiceStatusKey(invoice: Pick<InvoiceListItem, 'status' | 'overdue'>) {
  return invoice.status === 'pending' && invoice.overdue ? 'overdue' : invoice.status
}

export function invoiceStatusLabel(invoice: Pick<InvoiceListItem, 'status' | 'overdue'>): string {
  return t(`invoiceStatus.${invoiceStatusKey(invoice)}`)
}

export function invoiceStatusVariant(invoice: Pick<InvoiceListItem, 'status' | 'overdue'>): StatusBadgeVariant {
  switch (invoiceStatusKey(invoice)) {
    case 'overdue':
      return 'error'
    case 'pending':
      return 'warning'
    case 'paid':
      return 'success'
    case 'cancelled':
      return 'neutral'
  }
}

export function paymentMethodLabel(method: PaymentMethod): string {
  return t(`method.${method}`)
}
