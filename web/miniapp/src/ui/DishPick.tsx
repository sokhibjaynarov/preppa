import type { ReactNode } from 'react'
import { DishThumb } from './DishThumb.tsx'
import { Icon } from './Icon.tsx'

/**
 * A dish to tick for a menu: one row, the whole row is the checkbox (a real, visually hidden one, so a screen reader
 * and the keyboard work as on any checkbox). The photo (or the first letter) sits on the left, the name and price in the
 * middle, the tick circle on the right; a ticked dish gets the accent border and tint, and its `children` (price and
 * portion limit of today) open under the row.
 */
export function DishPick({
  name,
  photoUrl,
  price,
  checked,
  onChange,
  children,
}: {
  name: string
  photoUrl: string | null
  price: string
  checked: boolean
  onChange: (checked: boolean) => void
  children?: ReactNode
}) {
  return (
    <li className={`mb-2 rounded-card border-2 ${checked ? 'border-tg-button bg-tg-button/10' : 'border-transparent bg-tg-bg'}`}>
      <label className="flex min-h-16 cursor-pointer items-center gap-3 p-2 has-focus-visible:outline-2 has-focus-visible:outline-tg-link">
        <input type="checkbox" aria-label={name} className="peer sr-only" checked={checked} onChange={(event) => onChange(event.target.checked)} />
        <DishThumb name={name} url={photoUrl} />
        <span className="min-w-0 flex-1">
          <span className="block font-semibold break-words">{name}</span>
          <span className="block text-sm text-tg-hint">{price}</span>
        </span>
        <span
          aria-hidden="true"
          className={`grid size-7 shrink-0 place-items-center rounded-full border-2 ${checked ? 'border-tg-button bg-tg-button text-tg-button-text' : 'border-tg-line text-transparent'}`}
        >
          <Icon name="check" size={18} />
        </span>
      </label>
      {checked && children && <div className="px-3 pb-3">{children}</div>}
    </li>
  )
}
