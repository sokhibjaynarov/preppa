import type { ReactNode } from 'react'
import { Icon } from './Icon.tsx'
import type { IconName } from './Icon.tsx'
import { sideBySide } from './tokens.ts'

/** The colored banner at the top of a screen: a status, a small label, one big value, and stats or a side note. */
export function Hero({ badge, label, value, aside, children }: { badge?: ReactNode; label?: string; value?: ReactNode; aside?: ReactNode; children?: ReactNode }) {
  return (
    <div className="mb-3 rounded-card bg-linear-135 from-tg-hero-from to-tg-hero-to p-4 text-tg-button-text">
      {badge && <div className="mb-2">{badge}</div>}
      <div className="flex flex-wrap items-end justify-between gap-x-3 gap-y-1">
        <div className="min-w-0">
          {label && <p className="text-sm font-semibold">{label}</p>}
          {value !== undefined && <p className="text-[30px] leading-tight font-extrabold tabular-nums">{value}</p>}
        </div>
        {aside && <div className="shrink-0 text-right text-sm font-semibold">{aside}</div>}
      </div>
      {children && <div className={`mt-3 ${sideBySide}`}>{children}</div>}
    </div>
  )
}

/** A number with its label, inside a `Hero`. */
export function Stat({ value, label }: { value: ReactNode; label: string }) {
  return (
    <div className="rounded-control bg-tg-hero-tint px-3 py-2 wrap-normal">
      <b className="block text-xl leading-tight tabular-nums">{value}</b>
      <span className="text-sm font-semibold">{label}</span>
    </div>
  )
}

/** Progress towards a threshold (free delivery in the cart); a count past the threshold shows a full bar. */
export function Progress({ value, max, label, children }: { value: number; max: number; label: string; children?: ReactNode }) {
  const shown = Math.min(value, max)
  const percent = max > 0 ? Math.min(100, (value / max) * 100) : 100
  return (
    <div className="grid gap-1">
      <div role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={max} aria-valuenow={shown} className="h-2 overflow-hidden rounded-full bg-tg-line">
        <div className="h-full rounded-full bg-success" style={{ width: `${Math.round(percent)}%` }} />
      </div>
      {children && <p className="text-sm">{children}</p>}
    </div>
  )
}

export function TileGrid({ children }: { children: ReactNode }) {
  return <ul className="mb-5 grid grid-cols-[repeat(3,minmax(min-content,1fr))] gap-2">{children}</ul>
}

/** A quick jump to another screen: icon and label. */
export function Tile({ icon, label, onClick }: { icon: IconName; label: string; onClick: () => void }) {
  return (
    <li>
      <button type="button" onClick={onClick} className="grid min-h-11 w-full justify-items-center gap-1 rounded-card bg-tg-section px-2 py-3 text-sm font-semibold">
        <Icon name={icon} className="text-tg-link" />
        <span className="wrap-normal">{label}</span>
      </button>
    </li>
  )
}

/** `inverse` sits on a `Hero`. */
export type PillTone = 'neutral' | 'accent' | 'success' | 'warning' | 'danger' | 'inverse'

const pillTones: Record<PillTone, string> = {
  neutral: 'bg-tg-hint/15 text-tg-text',
  accent: 'bg-tg-button/15 text-tg-link-ink',
  success: 'bg-success/15 text-success',
  warning: 'bg-warning/15 text-warning',
  danger: 'bg-tg-danger/15 text-tg-danger-ink',
  inverse: 'bg-tg-hero-tint text-tg-button-text',
}

/** A small status label: a menu or an order state, "Tugadi". */
export function StatusPill({ tone, children }: { tone: PillTone; children: ReactNode }) {
  return <span className={`inline-flex items-center rounded-full px-2.5 py-0.5 text-xs font-bold wrap-normal ${pillTones[tone]}`}>{children}</span>
}
