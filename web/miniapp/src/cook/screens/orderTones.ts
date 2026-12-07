import type { OrderStatus, ReceiptStatus } from '../../api/types.ts'
import type { PillTone } from '../../ui/display.tsx'

export const statusTone: Record<Exclude<OrderStatus, 'cancelled'>, PillTone> = { accepted: 'neutral', preparing: 'warning', on_the_way: 'accent', delivered: 'success' }

/** Step 16: a card receipt waiting for the cook stands out (accent); accepted is paid; turned down is red. */
export const receiptTone: Record<ReceiptStatus, PillTone> = { pending: 'accent', confirmed: 'success', rejected: 'danger' }
