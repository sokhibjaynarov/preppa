import type { BonusCount } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import { Icon } from './Icon.tsx'
import { countsText } from './bonusText.ts'

/** Cook bonuses (2026-12-16): shared pieces of the cook and customer screens. Text only; the photo is the cook's own. */

/** Small green "+ Non, Salat" under a price or a line. */
export function BonusNote({ names }: { names?: string[] | null }) {
  if (!names || names.length === 0) return null
  return <span className="mt-0.5 block text-[13px] leading-snug break-words text-success">+ {names.join(', ')}</span>
}

/** The customer menu's top line, only when every row has the same bonuses. */
export function BonusBanner({ names }: { names: string[] | null }) {
  if (!names) return null
  return (
    <section aria-label={t('bonusRegion')} className="mb-3 flex items-center gap-2.5 rounded-card bg-success/10 px-3.5 py-3">
      <span className="grid size-8 shrink-0 place-items-center rounded-full bg-success text-tg-bg" aria-hidden="true">
        <Icon name="plus" size={18} />
      </span>
      <p className="min-w-0 text-[15px] break-words">
        <span className="text-tg-hint">{t('bonusPortion')} </span>
        <b>{names.join(', ')}</b>
      </p>
    </section>
  )
}

/** Cart and order: "Bonuslar: Non × 3, Salat × 3". */
export function BonusTotals({ counts }: { counts: BonusCount[] }) {
  if (counts.length === 0) return null
  return (
    <p className="mb-2 flex items-start gap-1.5 text-[15px] break-words">
      <span className="mt-0.5 shrink-0 text-success" aria-hidden="true">
        <Icon name="plus" size={16} />
      </span>
      <span>
        <span className="text-tg-hint">{t('bonusTotalsLabel')} </span>
        <b>{countsText(counts)}</b>
      </span>
    </p>
  )
}

/** The cook's small line: "+ Non × 3, Salat × 3" under an order, or "Bonuslar: …" under the kitchen list. */
export function CookBonusLine({ counts, total = false }: { counts?: BonusCount[] | null; total?: boolean }) {
  if (!counts || counts.length === 0) return null
  const text = countsText(counts)
  return (
    <small className={'block text-[13px] break-words ' + (total ? 'mt-2 border-t border-tg-line pt-2 font-semibold' : 'font-semibold text-success')}>
      {total ? t('bonusTotals', { list: text }) : `+ ${text}`}
    </small>
  )
}

export type ChipOption = { id: number; name: string; archived?: boolean }

/** Multi-select chips (aria-pressed); the value keeps the options' order. At most `max`: a further chip is not taken. */
export function BonusChips({ label, options, value, onChange, max }: { label: string; options: ChipOption[]; value: number[]; onChange: (value: number[]) => void; max?: number }) {
  return (
    <div role="group" aria-label={label} className="flex flex-wrap gap-2">
      {options.map((option) => {
        const on = value.includes(option.id)
        return (
          <button
            key={option.id}
            type="button"
            aria-pressed={on}
            onClick={() => {
              if (on) onChange(value.filter((id) => id !== option.id))
              else if (max === undefined || value.length < max) onChange(options.filter((candidate) => candidate.id === option.id || value.includes(candidate.id)).map((candidate) => candidate.id))
            }}
            className={'inline-flex min-h-9 items-center gap-1 rounded-full border px-3 text-sm font-semibold ' + (on ? 'border-tg-button bg-tg-button text-tg-button-text' : 'border-tg-line bg-tg-section text-tg-text')}
          >
            {on && <Icon name="check" size={14} />}
            {option.name}
            {option.archived && <span className="text-[12px] font-normal opacity-80"> · {t('bonusArchivedChip')}</span>}
          </button>
        )
      })}
    </div>
  )
}
