import { t } from '../i18n/index.ts'
import { Icon } from './Icon.tsx'

export type MenuDayChip = {
  id: number
  label: string
  /** A count after the label (the cook's orders of that day). */
  badge?: number
  /** `closed`: that day takes no more orders; `ordered`: the customer already has an order there. */
  state?: 'closed' | 'ordered'
}

/**
 * The day switcher of the menu and orders screens: one chip per day with a menu ("Bugun · Ertaga · 8-dekabr"). Unlike
 * `Chips` (category shortcuts that scroll) a chip picks what the screen shows; the picked one is `aria-current`.
 */
export function MenuDayChips({ items, selected, onSelect }: { items: MenuDayChip[]; selected: number | null; onSelect: (id: number) => void }) {
  return (
    <nav aria-label={t('menuDays')} className="-mx-4 mb-3 px-4">
      <ul className="flex gap-2 overflow-x-auto py-0.5">
        {items.map((item) => (
          <li key={item.id} className="shrink-0">
            <button
              type="button"
              aria-current={selected === item.id ? 'true' : undefined}
              aria-label={item.state === 'ordered' ? `${item.label}, ${t('custDayOrdered')}` : undefined}
              onClick={() => onSelect(item.id)}
              className="inline-flex min-h-11 items-center gap-1.5 rounded-full bg-tg-section px-4 text-sm font-semibold whitespace-nowrap aria-[current=true]:bg-tg-text aria-[current=true]:text-tg-bg"
            >
              {item.state === 'ordered' && (
                <span className="grid size-5 place-items-center rounded-full bg-success text-tg-button-text" aria-hidden="true">
                  <Icon name="check" size={13} />
                </span>
              )}
              {item.label}
              {item.state === 'closed' && <span className="font-normal opacity-70"> · {t('custDayClosed')}</span>}
              {item.badge !== undefined && <span className="rounded-full bg-tg-hint/20 px-1.5 text-xs font-bold tabular-nums">{item.badge}</span>}
            </button>
          </li>
        ))}
      </ul>
    </nav>
  )
}
