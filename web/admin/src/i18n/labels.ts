import type {
  Activity,
  AuditEntry,
  BotSetupStepKind,
  BroadcastAudience,
  BroadcastStatus,
  CookBotStatus,
  CookStatus,
  GroupBotStatus,
  InvoiceListItem,
  MenuPostStatus,
  MenuStatus,
  OrderPaidStatus,
  OrderPaymentMethod,
  OrderStatus,
  InvoiceMethod,
} from '../api/types.ts'
import { t, type MessageKey } from './index.ts'
import { uz } from './uz.ts'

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

export function paymentMethodLabel(method: InvoiceMethod): string {
  return t(`method.${method}`)
}

export function botStatusLabel(status: CookBotStatus): string {
  return t(`botStatus.${status}`)
}

export function botStatusVariant(status: CookBotStatus): StatusBadgeVariant {
  switch (status) {
    case 'active':
      return 'success'
    case 'token_revoked':
      return 'error'
    case 'disabled':
      return 'neutral'
  }
}

export function setupStepLabel(kind: BotSetupStepKind): string {
  return t(`botStep.${kind}`)
}

export function groupBotStatusLabel(status: GroupBotStatus): string {
  return t(`groupBotStatus.${status}`)
}

export function groupBotStatusVariant(status: GroupBotStatus): StatusBadgeVariant {
  switch (status) {
    case 'member':
    case 'administrator':
      return 'success'
    case 'restricted':
      return 'warning'
    case 'left':
    case 'kicked':
      return 'error'
  }
}

export function menuPostStatusLabel(status: MenuPostStatus): string {
  return t(`menuPostStatus.${status}`)
}

export function menuPostStatusVariant(status: MenuPostStatus): StatusBadgeVariant {
  switch (status) {
    case 'posted':
      return 'success'
    case 'pending':
      return 'info'
    case 'failed':
      return 'error'
  }
}
export function broadcastAudienceLabel(audience: BroadcastAudience): string {
  return t(`broadcastAudience.${audience}`)
}

export function broadcastStatusLabel(status: BroadcastStatus): string {
  return t(`broadcastStatus.${status}`)
}

export function broadcastStatusVariant(status: BroadcastStatus): StatusBadgeVariant {
  switch (status) {
    case 'draft':
      return 'neutral'
    case 'sending':
      return 'warning'
    case 'sent':
      return 'success'
  }
}

/** Every audited action this panel has a label for: the "Amal" filter offers these. */
export const AUDIT_ACTIONS: readonly string[] = Object.keys(uz)
  .filter((key) => key.startsWith('audit.action.'))
  .map((key) => key.slice('audit.action.'.length))

/** The label of an audited action; an action this panel does not know shows as its code. */
export function auditActionLabel(action: string): string {
  const key = `audit.action.${action}`
  return Object.hasOwn(uz, key) ? t(key as MessageKey) : action
}

/** An automatic status change and a cancelled invoice keep their reason here, not in the row's `reason`. */
function reasonIn(after: unknown): string | null {
  return typeof after === 'object' && after !== null && 'reason' in after && typeof after.reason === 'string' ? after.reason : null
}

/**
 * Why a change was made; null when the row does not say. What an admin typed stays as typed. A reason the server gives
 * itself is a code with a text here (`NamedAuditActions` in the API's tests refuses one without), or the days of a longer trial.
 */
export function auditReason({ action, actorType, reason, after }: Pick<AuditEntry, 'action' | 'actorType' | 'reason' | 'after'>): string | null {
  const text = reason ?? reasonIn(after)
  if (text === null) return null
  const days = action === 'cook.extend_trial' ? /^\+(\d+) days$/.exec(text)?.[1] : undefined
  if (days !== undefined) return t('audit.reasonDays', { days })
  const isTyped = action !== 'cook.status_auto' && (actorType === 'owner' || actorType === 'support')
  const key = `audit.reason.${text}`
  return !isTyped && Object.hasOwn(uz, key) ? t(key as MessageKey) : text
}

/** A recurring job by its Hangfire id; a job this panel does not know yet shows the id. */
export function jobLabel(id: string): string {
  const key = `job.${id}`
  return Object.hasOwn(uz, key) ? t(key as MessageKey) : id
}

export function jobStateLabel(state: string): string {
  const key = `jobState.${state}`
  return Object.hasOwn(uz, key) ? t(key as MessageKey) : state
}

export function orderStatusLabel(status: OrderStatus): string {
  return t(`orderStatus.${status}`)
}

export function orderStatusVariant(status: OrderStatus): StatusBadgeVariant {
  switch (status) {
    case 'accepted':
      return 'info'
    case 'preparing':
    case 'on_the_way':
      return 'warning'
    case 'delivered':
      return 'success'
    case 'cancelled':
      return 'neutral'
  }
}

export function orderPaidLabel(status: OrderPaidStatus): string {
  return t(`orderPaid.${status}`)
}

export function orderMethodLabel(method: OrderPaymentMethod): string {
  return t(`orderMethod.${method}`)
}
