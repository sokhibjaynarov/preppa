import { useId, useState } from 'react'
import type { PaymentCard } from '../api/customerTypes.ts'
import { t } from '../i18n/index.ts'
import { cardDigits, formatCard } from './card.ts'
import { copyText } from './copy.ts'
import { Button, Status, control } from './ui.tsx'

/**
 * The card number field: digits only, shown as 4-4-4-4 while typing or pasting ("8600-0300…" or "8600030000001234"),
 * 16 at most. `onChange` gets the digits.
 */
export function CardField({ label, value, onChange, error }: { label: string; value: string; onChange: (digits: string) => void; error?: string }) {
  const id = useId()
  return (
    <div className="mb-3 grid min-w-0 grid-cols-[minmax(0,1fr)] gap-1">
      <label htmlFor={id} className="text-sm text-tg-hint">
        {label}
      </label>
      <input
        id={id}
        className={`${control} tabular-nums tracking-wide`}
        inputMode="numeric"
        autoComplete="off"
        placeholder="0000 0000 0000 0000"
        value={formatCard(value)}
        aria-invalid={error ? true : undefined}
        aria-describedby={`${id}-hint`}
        onChange={(event) => onChange(cardDigits(event.target.value))}
      />
      <small id={`${id}-hint`} className={error ? 'text-sm text-tg-danger-ink' : 'text-sm text-tg-hint'}>
        {error ?? t('cardNumberHint')}
      </small>
    </div>
  )
}

/** Where a card transfer goes: the full number in large type, the holder and bank, and a copy button. */
export function CardDetails({ card }: { card: PaymentCard }) {
  const [copied, setCopied] = useState<boolean | null>(null)
  return (
    <div className="mt-3">
      <p className="mb-1 text-sm text-tg-hint">{t('cookCardTitle')}</p>
      <p className="text-[22px] leading-tight font-extrabold tracking-wide break-words tabular-nums">{formatCard(card.number)}</p>
      {(card.holder || card.bank) && (
        <p className="mt-1 font-semibold break-words">
          {card.holder}
          {card.holder && card.bank && <span className="font-normal text-tg-hint"> · </span>}
          {card.bank && <span className="font-normal text-tg-hint">{card.bank}</span>}
        </p>
      )}
      <div className="mt-2">
        <Button onClick={() => void copyText(card.number).then(setCopied)}>{t('copyCardNumber')}</Button>
      </div>
      {copied !== null && (
        <div className="mt-2">
          <Status text={copied ? t('custCopied') : t('custCopyFailed', { card: formatCard(card.number) })} />
        </div>
      )}
    </div>
  )
}
