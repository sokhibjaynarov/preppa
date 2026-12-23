import { useEffect, useRef } from 'react'
import type { CustomerMenuItem } from '../api/customerTypes.ts'
import { money } from '../format.ts'
import { BonusNote } from '../ui/bonus.tsx'
import { t } from '../i18n/index.ts'
import { StatusPill } from '../ui/display.tsx'
import { Icon } from '../ui/Icon.tsx'
import { Photo } from '../ui/Photo.tsx'
import { Stepper } from './DishCard.tsx'
import { componentChip, setPhoto, soldOutText } from './setText.ts'

type Props = { item: CustomerMenuItem; qty: number; max: number; readOnly: boolean; onChange: (qty: number) => void; onOpen: () => void }

/**
 * A set on the customer's menu (step 17): photo with the saving, name, its dishes as chips, the set price beside the
 * crossed-out separate price, portions left, "Tarkibini ko'rish"; "Qo'shish" turns into a stepper. A sold-out set says
 * which dish ran out.
 */
export function SetCard({ item, qty, max, readOnly, onChange, onOpen }: Props) {
  const soldOut = item.soldOut && qty === 0
  const saving = item.saving ?? 0
  const photo = setPhoto(item)
  const add = useRef<HTMLButtonElement>(null)
  const plus = useRef<HTMLButtonElement>(null)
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
    <li className="group overflow-hidden rounded-card border-2 border-tg-button/25 bg-tg-section" data-sold-out={soldOut || undefined}>
      <div className="relative">
        {photo && <Photo name={item.name} url={photo} width={800} height={450} className="h-35 w-full text-4xl" photo="group-data-sold-out:opacity-50" />}
        {saving > 0 && !soldOut && (
          <span
            className={`${photo ? 'absolute top-2 left-2' : 'mx-3.5 mt-3'} inline-flex rounded-full bg-success px-2.5 py-0.5 text-xs font-bold text-tg-bg`}
          >
            {t('custSavingPill', { sum: money(saving) })}
          </span>
        )}
      </div>
      <div className="p-3.5">
        <h3 className="text-base leading-snug font-bold">{item.name}</h3>
        {item.description && <p className="mt-0.5 text-[13px] leading-snug text-tg-hint">{item.description}</p>}
        <ul className="mt-1.5 flex flex-wrap gap-1.5" aria-label={t('custSetComposition')}>
          {(item.components ?? []).map((component) => (
            <li key={component.dishId} className="rounded-full bg-tg-bg px-2.5 py-0.5 text-[13px]">
              {componentChip(component)}
            </li>
          ))}
        </ul>
        <div className="mt-2 flex items-end gap-3">
          <div className="min-w-0 flex-1">
            <p>
              <strong>{t('sum', { sum: money(item.price) })}</strong>
              {saving > 0 && item.separateSum && (
                <>
                  {' '}
                  <s className="text-[13px] whitespace-nowrap">{t('sum', { sum: money(item.separateSum) })}</s>
                </>
              )}
            </p>
            <BonusNote names={item.bonuses} />
            {!soldOut && item.remaining !== null && <p className="text-[13px]">{t('custLeftCount', { count: String(item.remaining) })}</p>}
            {soldOut && <p className="text-[13px] font-semibold text-tg-danger">{soldOutText(item)}</p>}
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
        <button
          type="button"
          onClick={onOpen}
          aria-label={t('custSetOpenLabel', { name: item.name })}
          className="mt-1 inline-flex min-h-11 items-center gap-1 font-semibold text-tg-link"
        >
          {t('custSetOpen')}
          <Icon name="chevron" size={18} />
        </button>
      </div>
    </li>
  )
}
