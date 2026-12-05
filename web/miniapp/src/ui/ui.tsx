import { useId, useState } from 'react'
import type { ChangeEvent, InputHTMLAttributes, ReactNode, SelectHTMLAttributes } from 'react'
import { t } from '../i18n/index.ts'
import { buttonClass, errorText } from './helpers.ts'
import type { ButtonVariant } from './helpers.ts'
import { controlBox, fieldGap, rowGap } from './tokens.ts'

/** One screen: a level-1 heading and its content. */
export function Screen({ title, children, actions }: { title: string; children: ReactNode; actions?: ReactNode }) {
  return (
    <section aria-labelledby="screen-title">
      <header className="mb-4 flex flex-wrap items-end justify-between gap-2">
        <h1 id="screen-title" className="text-[26px] leading-tight font-extrabold">
          {title}
        </h1>
        {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
      </header>
      {children}
    </section>
  )
}

/** A titled block; with `labelled` it is a named region for assistive technology. `id` makes it a scroll target. */
export function Section({ title, children, labelled = false, id }: { title?: string; children: ReactNode; labelled?: boolean; id?: string }) {
  const headingId = useId()
  return (
    <section
      id={id}
      className="mb-3 scroll-mt-16 rounded-card bg-tg-section p-4"
      aria-labelledby={labelled && title ? headingId : undefined}
      role={labelled ? 'region' : undefined}
    >
      {title && (
        <h2 id={headingId} className="mb-2 text-lg font-bold">
          {title}
        </h2>
      )}
      {children}
    </section>
  )
}

type ButtonProps = {
  children: ReactNode
  onClick?: () => void
  variant?: ButtonVariant
  type?: 'button' | 'submit'
  disabled?: boolean
  busy?: boolean
  /** Full width. */
  block?: boolean
  /** The accessible name when the visible text alone is ambiguous ("Tahrirlash" in a list). */
  label?: string
}

export function Button({ children, onClick, variant = 'secondary', type = 'button', disabled, busy, block, label }: ButtonProps) {
  return (
    <button type={type} className={buttonClass(variant, block)} onClick={onClick} disabled={disabled || busy} aria-busy={busy || undefined} aria-label={label}>
      {children}
    </button>
  )
}

const control = `${controlBox} w-full border border-tg-line bg-tg-bg px-3 py-2 text-tg-text`

function FieldShell({ id, label, hint, error, flush, children }: { id: string; label: string; hint?: string; error?: string; flush?: boolean; children: ReactNode }) {
  return (
    <div className={`${flush ? '' : fieldGap} grid min-w-0 gap-1`}>
      <label htmlFor={id} className="text-sm text-tg-hint">
        {label}
      </label>
      {children}
      {(error || hint) && (
        <small id={`${id}-hint`} className={error ? 'text-sm text-tg-danger' : 'text-sm text-tg-hint'}>
          {error ?? hint}
        </small>
      )}
    </div>
  )
}

/** `flush`: no bottom margin, for a field that sits in a row with a button (`InlineRow`). */
type FieldProps = InputHTMLAttributes<HTMLInputElement> & { label: string; hint?: string; error?: string; flush?: boolean }

export function Field({ label, hint, error, flush, ...input }: FieldProps) {
  const id = useId()
  return (
    <FieldShell id={id} label={label} hint={hint} error={error} flush={flush}>
      <input id={id} className={control} aria-invalid={error ? true : undefined} aria-describedby={hint || error ? `${id}-hint` : undefined} {...input} />
    </FieldShell>
  )
}

/** Equal-width fields side by side; 2 or 3 columns. Inputs sit on one line even when a label wraps (`items-end`), so a field here has no hint under it (use `placeholder`). */
export function FieldRow({ columns, children }: { columns: 2 | 3; children: ReactNode }) {
  return <div className={`grid items-end ${rowGap} ${columns === 3 ? 'grid-cols-3' : 'grid-cols-2'}`}>{children}</div>
}

/** A field or select (with `flush`) and its button on one line: the button is as tall as the input and sits level with it. */
export function InlineRow({ action, children }: { action: ReactNode; children: ReactNode }) {
  return (
    <div className={`flex items-end ${rowGap}`}>
      <div className="min-w-0 flex-1">{children}</div>
      <div className="shrink-0">{action}</div>
    </div>
  )
}

export function TextArea({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  const id = useId()
  return (
    <FieldShell id={id} label={label}>
      <textarea id={id} className={control} value={value} rows={2} onChange={(event) => onChange(event.target.value)} />
    </FieldShell>
  )
}

type SelectProps = SelectHTMLAttributes<HTMLSelectElement> & { label: string; options: { value: string; label: string }[]; flush?: boolean }

export function Select({ label, options, flush, ...select }: SelectProps) {
  const id = useId()
  return (
    <FieldShell id={id} label={label} flush={flush}>
      <select id={id} className={control} {...select}>
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </FieldShell>
  )
}

/** `ariaLabel`: the full name for assistive technology when the visible `label` is short ("Tugadi" in a list of dishes). */
export function Check({ label, ariaLabel, checked, onChange, disabled }: { label: string; ariaLabel?: string; checked: boolean; onChange: (checked: boolean) => void; disabled?: boolean }) {
  return (
    <label className="flex min-h-11 items-center gap-3">
      <input type="checkbox" className="size-5 shrink-0 accent-tg-button" aria-label={ariaLabel} checked={checked} disabled={disabled} onChange={(event) => onChange(event.target.checked)} />
      <span>{label}</span>
    </label>
  )
}

export function Loading() {
  return (
    <p role="status" className="py-8 text-center text-tg-hint">
      {t('loading')}
    </p>
  )
}

export function Empty({ text }: { text: string }) {
  return <p className="py-8 text-center text-tg-hint">{text}</p>
}

export function ErrorText({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return <Alert text={errorText(error)} onRetry={onRetry} />
}

/** A failure in words, with an optional retry. */
export function Alert({ text, onRetry }: { text: string; onRetry?: () => void }) {
  return (
    <div role="alert" className="my-3 flex flex-wrap items-center gap-2 rounded-control bg-tg-danger/10 px-4 py-3 text-tg-danger">
      <span className="min-w-0 flex-1 break-words">{text}</span>
      {onRetry && (
        <Button variant="link" onClick={onRetry}>
          {t('retryLoad')}
        </Button>
      )}
    </div>
  )
}

/** Two-step confirmation for a destructive or irreversible action (`tone="neutral"`: irreversible but not destructive, e.g. a message to the customer). */
export function Confirm({
  label,
  confirmLabel,
  hint,
  onConfirm,
  busy,
  compactLabel,
  tone = 'danger',
}: {
  label: string
  confirmLabel: string
  hint?: string
  onConfirm: () => void
  busy?: boolean
  /** A small red text action (visible text `compactLabel`, accessible name `label`) instead of the full-width button. */
  compactLabel?: string
  tone?: 'danger' | 'neutral'
}) {
  const [asking, setAsking] = useState(false)
  const danger = tone === 'danger'
  if (!asking) {
    return compactLabel ? (
      <Button variant="danger-link" label={label} onClick={() => setAsking(true)}>
        {compactLabel}
      </Button>
    ) : (
      <Button variant={danger ? 'danger' : 'secondary'} block onClick={() => setAsking(true)}>
        {label}
      </Button>
    )
  }

  return (
    <div className={`grid gap-2 rounded-control p-3 ${danger ? 'bg-tg-danger/10' : 'bg-tg-button/10'}`} role="group" aria-label={label}>
      {hint && <p className="text-sm">{hint}</p>}
      <div className={`grid grid-cols-2 ${rowGap}`}>
        <Button variant={danger ? 'danger' : 'primary'} onClick={onConfirm} busy={busy}>
          {confirmLabel}
        </Button>
        <Button onClick={() => setAsking(false)}>{t('cancel')}</Button>
      </div>
    </div>
  )
}

/** A photo picker: JPEG, PNG or WebP only, so iPhone converts HEIC to JPEG on upload. */
export function PhotoInput({ label, url, alt, onFile, busy }: { label: string; url: string | null; alt: string; onFile: (file: File) => void; busy?: boolean }) {
  const id = useId()
  return (
    <div className="mb-3 grid gap-2">
      {url && <img src={url} alt={alt} width={96} height={96} loading="lazy" decoding="async" className="size-24 rounded-card object-cover" />}
      <label htmlFor={id} className="text-sm text-tg-hint">
        {label}
      </label>
      <input
        id={id}
        type="file"
        accept="image/jpeg,image/png,image/webp"
        disabled={busy}
        className="text-sm file:mr-3 file:min-h-11 file:rounded-control file:border-0 file:bg-tg-button/15 file:px-4 file:font-semibold file:text-tg-link"
        onChange={(event: ChangeEvent<HTMLInputElement>) => {
          const file = event.target.files?.[0]
          if (file) onFile(file)
          event.target.value = ''
        }}
      />
    </div>
  )
}

export function Status({ text }: { text: string | null }) {
  return (
    <p role="status" className="mb-3 rounded-control bg-tg-button/10 px-4 py-3 empty:hidden">
      {text}
    </p>
  )
}

type SegmentedProps<T extends string> = { label: string; value: T; options: { value: T; label: string }[]; onChange: (value: T) => void }

/** A short choice as big side-by-side buttons (native radios): one tap, no drop-down. */
export function Segmented<T extends string>({ label, value, options, onChange }: SegmentedProps<T>) {
  const name = useId()
  return (
    <fieldset className="mb-3 grid gap-1">
      <legend className="mb-1 text-sm text-tg-hint">{label}</legend>
      <div role="radiogroup" aria-label={label} className={`grid auto-cols-fr grid-flow-col items-stretch gap-1 border border-tg-line bg-tg-bg p-1 ${controlBox}`}>
        {options.map((option) => (
          <label
            key={option.value}
            className="grid cursor-pointer place-items-center rounded-[11px] text-sm font-semibold has-checked:bg-tg-button has-checked:text-tg-button-text has-focus-visible:outline-2 has-focus-visible:outline-tg-link"
          >
            <input type="radio" className="sr-only" name={name} value={option.value} checked={option.value === value} onChange={() => onChange(option.value)} />
            {option.label}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
