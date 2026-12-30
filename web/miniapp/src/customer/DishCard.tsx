import type { CustomerMenuItem } from '../api/customerTypes.ts'
import { money } from '../format.ts'
import { BonusNote } from '../ui/bonus.tsx'
import { t } from '../i18n/index.ts'
import { StatusPill } from '../ui/display.tsx'
import { AddToCart } from '../ui/AddToCart.tsx'
import { Photo } from '../ui/Photo.tsx'

type Props = { item: CustomerMenuItem; qty: number; max: number; readOnly: boolean; onChange: (qty: number) => void }

/**
 * A dish on the customer's menu (SPEC "Mijoz Mini App'i" 1): photo, name, contents, price, portions left. "Qo'shish"
 * becomes a stepper once the dish is in the cart; a sold-out dish has "Tugadi" and a dimmed photo (its text stays readable).
 */
export function DishCard({ item, qty, max, readOnly, onChange }: Props) {
  const soldOut = item.soldOut && qty === 0

  return (
    <li className="group overflow-hidden rounded-card bg-tg-section" data-sold-out={soldOut || undefined}>
      {item.photoUrl && <Photo name={item.name} url={item.photoUrl} width={800} height={450} className="h-35 w-full text-4xl" photo="group-data-sold-out:opacity-50" />}
      <div className="flex items-end gap-3 p-3.5">
        <div className="min-w-0 flex-1">
          <h3 className="text-base leading-snug font-bold">{item.name}</h3>
          {item.description && <p className="mt-0.5 text-[13px] leading-snug text-tg-hint">{item.description}</p>}
          <p className="mt-1.5">
            <strong>{t('sum', { sum: money(item.price) })}</strong>
            {!soldOut && item.remaining !== null && (
              <span className="text-[13px]">
                <span aria-hidden="true"> · </span>
                <span>{t('custLeftCount', { count: String(item.remaining) })}</span>
              </span>
            )}
          </p>
          <BonusNote names={item.bonuses} />
        </div>
        {soldOut ? (
          <StatusPill tone="danger">{t('custSoldOut')}</StatusPill>
        ) : readOnly ? null : (
          <AddToCart name={item.name} qty={qty} max={max} onChange={onChange} />
        )}
      </div>
    </li>
  )
}
