import type { ReactNode } from 'react'
import { t } from '../i18n/index.ts'
import { Icon } from './Icon.tsx'

/** Rows on one rounded card, divided by hairlines. */
export function List({ children, className = '', label }: { children: ReactNode; className?: string; label?: string }) {
  return (
    <ul aria-label={label} className={`mb-3 divide-y divide-tg-line overflow-hidden rounded-card bg-tg-section ${className}`}>
      {children}
    </ul>
  )
}

/** A plain row; `done` marks a checklist step (`data-done`). */
export function Row({ children, done }: { children: ReactNode; done?: boolean }) {
  return (
    <li className="flex min-h-11 items-center gap-3 px-4 py-3" data-done={done === undefined ? undefined : String(done)}>
      {done !== undefined && (
        <span className={done ? 'text-success' : 'text-tg-hint'}>
          <Icon name={done ? 'check' : 'minus'} size={20} />
        </span>
      )}
      <div className="min-w-0 flex-1">
        {done !== undefined && <span className="sr-only">{t(done ? 'stepDone' : 'stepNotDone')}: </span>}
        {children}
      </div>
    </li>
  )
}

type RowButtonProps = {
  title: ReactNode
  subtitle?: ReactNode
  end?: ReactNode
  media?: ReactNode
  onClick: () => void
  chevron?: boolean
}

/**
 * A row that opens something: the whole line is one button. A title in the app's own words is given in `wrap-normal`: where
 * its longest word does not fit beside `end`, that takes the next line.
 */
export function RowButton({ title, subtitle, end, media, onClick, chevron = true }: RowButtonProps) {
  return (
    <li>
      <button type="button" onClick={onClick} className="flex min-h-11 w-full items-center gap-3 px-4 py-3 text-left">
        {media}
        <span className="flex min-w-0 flex-1 flex-wrap items-center gap-x-3 gap-y-1">
          <span className="min-w-min flex-1">
            <span className="block font-semibold">{title}</span>
            {subtitle && <span className="mt-0.5 block text-[13px] leading-snug text-tg-hint">{subtitle}</span>}
          </span>
          {end && <span className="ms-auto shrink-0 font-semibold">{end}</span>}
        </span>
        {chevron && (
          <span className="shrink-0 text-tg-hint">
            <Icon name="chevron" size={18} />
          </span>
        )}
      </button>
    </li>
  )
}
