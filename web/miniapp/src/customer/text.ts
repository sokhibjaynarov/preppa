import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerOfficeProgress } from '../api/customerTypes.ts'
import type { BonusProgress } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'
import { errorText } from '../ui/helpers.ts'

/** Customer wording where the shared (cook-facing) code text would read wrong. */
const customerCodes: Partial<Record<string, MessageKey>> = {
  credit_limit_exceeded: 'custCode_credit_limit_exceeded',
  already_ordered: 'custCode_already_ordered',
  unknown_address: 'code_address_required',
}

export function customerErrorText(error: unknown): string {
  if (error instanceof NetworkError) return t('network')
  if (error instanceof ApiError) {
    if (error.status === 429) return t('tooManyRequests')
    const key = error.code ? customerCodes[error.code] : undefined
    if (key) return t(key)
  }

  return errorText(error)
}

/** "IT ofis, 3-qavat". */
export function officeLabel(name: string, floorNote: string | null): string {
  return floorNote ? `${name}, ${floorNote}` : name
}

/** "IT ofis, 3-qavat: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin" (SPEC "Bugungi menyu"). */
export function bonusLine(progress: CustomerOfficeProgress, bonus: BonusProgress): string {
  const values = {
    office: officeLabel(progress.name, progress.floorNote),
    count: String(progress.orders),
    threshold: String(bonus.threshold),
    left: String(bonus.remaining),
    gift: bonus.giftText ?? '',
    percent: String(bonus.discountPercent ?? ''),
  }
  const key: MessageKey =
    bonus.type === 'free_delivery'
      ? bonus.reached ? 'custBonusFreeReached' : 'custBonusFree'
      : bonus.type === 'gift'
        ? bonus.reached ? 'custBonusGiftReached' : 'custBonusGift'
        : bonus.reached ? 'custBonusDiscountReached' : 'custBonusDiscount'
  return t(key, values)
}
