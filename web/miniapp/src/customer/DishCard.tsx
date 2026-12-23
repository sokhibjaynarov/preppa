import { useEffect, useRef } from 'react'
import type { Ref } from 'react'
import type { CustomerMenuItem } from '../api/customerTypes.ts'
import { money } from '../format.ts'
import { BonusNote } from '../ui/bonus.tsx'
import { t } from '../i18n/index.ts'
import { StatusPill } from '../ui/display.tsx'
import { Icon } from '../ui/Icon.tsx'
import { Photo } from '../ui/Photo.tsx'

type StepperProps = { name: string; qty: number; max: number; onChange: (qty: number) => void; plusRef?: Ref<HTMLButtonElement> }

/** "−  N  +" for one dish; its buttons keep a 44 px tap area. */
export function Stepper({ name, qty, max, onChange, plusRef }: StepperProps) {
  const button = 'grid size-11 place-items-center rounded-full disabled:opacity-40'
  return (
    <div className="flex w-32 shrink-0 items-center justify-between rounded-full bg-tg-button text-tg-button-text" role="group" aria-label={name}>
      <button type="button" className={button} aria-label={t('custLess', { name })} disabled={qty === 0} onClick={() => onChange(qty - 1)}>
        <Icon name="minus" size={20} />
      </button>
      <output className="min-w-5 text-center font-bold tabular-nums" aria-live="polite" aria-label={t('custQty', { name })}>
        {qty}
      </output>
      <button ref={plusRef} type="button" className={button} aria-label={t('custMore', { name })} disabled={qty >= max} onClick={() => onChange(qty + 1)}>
        <Icon name="plus" size={20} />
      </button>
    </div>
  )
}

type Props = { item: CustomerMenuItem; qty: number; max: number; readOnly: boolean; onChange: (qty: number) => void }

/**
 * A dish on the customer's menu (SPEC "Mijoz Mini App'i" 1): photo, name, contents, price, portions left. "Qo'shish"
 * becomes a stepper once the dish is in the cart; a sold-out dish has "Tugadi" and a dimmed photo (its text stays readable).
 * Focus follows the swap.
 */
export function DishCard({ item, qty, max, readOnly, onChange }: Props) {
  const soldOut = item.soldOut && qty === 0
  const add = useRef<HTMLButtonElement>(null)
  const plus = useRef<HTMLButtonElement>(null)
  // Which control should take focus after a tap swapped "Qo'shish" and the stepper.
  const swapped = useRef<'stepper' | 'add' | null>(null)
  useEffect(() => {
    if (swapped.current === 'add' && qty === 0) add.current?.focus()
    if (swapped.current === 'stepper' && qty > 0) plus.current?.focus()
    swapped.current = null
  }, [qty])

  const change = (next: number) => {
    swapped.current = qty === 0 && next > 0 ? 'stepper' : qty > 0 && next === 0 ? 'add' : null
    onChange(next)
  }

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
        ) : readOnly ? null : qty === 0 ? (
          <button
            ref={add}
            type="button"
            onClick={() => change(1)}
            aria-label={t('custAddLabel', { name: item.name })}
            className="min-h-11 w-32 shrink-0 rounded-full bg-tg-button px-2 text-sm font-semibold text-tg-button-text disabled:opacity-40"
            disabled={max === 0}
          >
            {t('custAdd')}
          </button>
        ) : (
          <Stepper name={item.name} qty={qty} max={max} onChange={change} plusRef={plus} />
        )}
      </div>
    </li>
  )
}
