import { useId, useRef, useState } from 'react'
import type { ChangeEvent, InputHTMLAttributes, ReactNode, Ref, SelectHTMLAttributes } from 'react'
import { date as formatDate } from '../format.ts'
import { currentLanguage, t } from '../i18n/index.ts'
import { useHeadingFallback, useScreenHeading, useSwapFocus } from './focus.ts'
import { buttonClass, errorText, readFailed } from './helpers.ts'
import type { Read } from './helpers.ts'
import type { ButtonVariant } from './helpers.ts'
import { Icon } from './Icon.tsx'
import { controlBox, fieldGap, rowGap, sideBySide } from './tokens.ts'

/** One screen: a level-1 heading and its content. Opened from another screen, its heading takes the focus. */
export function Screen({ title, children, actions }: { title: string; children: ReactNode; actions?: ReactNode }) {
  const heading = useScreenHeading()
  return (
    <section aria-labelledby="screen-title">
      <header className="mb-4 flex flex-wrap items-end justify-between gap-2">
        <h1 ref={heading} tabIndex={-1} id="screen-title" className="text-[26px] leading-tight font-extrabold">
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
      className="mb-3 scroll-mt-[calc(4rem+var(--app-top))] rounded-card bg-tg-section p-4"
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

/**
 * The save button of a form screen outside Telegram (inside Telegram the native MainButton does this job): one bar fixed
 * at the bottom, above the home indicator, over a hairline. The screen has no tab bar then, and `main`'s bottom padding
 * keeps the last field clear of the bar. With `onClick` it is a plain button, else the form's submit.
 */
export function SaveBar({ children, busy, onClick, ref }: { children: ReactNode; busy?: boolean; onClick?: () => void; ref?: Ref<HTMLButtonElement> }) {
  return (
    <div className="fixed inset-x-0 bottom-0 z-20 border-t border-tg-line bg-tg-bg px-4 pt-3 pb-[calc(0.75rem+env(safe-area-inset-bottom))]">
      <div className="mx-auto max-w-160">
        <Button ref={ref} variant="primary" type={onClick ? 'button' : 'submit'} onClick={onClick} busy={busy}>
          {children}
        </Button>
      </div>
    </div>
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
  ref?: Ref<HTMLButtonElement>
}

export function Button({ children, onClick, variant = 'secondary', type = 'button', disabled, busy, block, label, ref }: ButtonProps) {
  return (
    <button ref={ref} type={type} className={buttonClass(variant, block)} onClick={onClick} disabled={disabled || busy} aria-busy={busy || undefined} aria-label={label}>
      {children}
    </button>
  )
}

/**
 * `min-w-0 max-w-full` with `w-full`: iOS WebKit gives selects and inputs an intrinsic width (the longest option, the
 * widest date) that a bare `w-full` does not override inside a grid or flex parent; the field then sticks out of its card.
 */
export const control = `${controlBox} block w-full min-w-0 max-w-full border border-tg-control bg-tg-bg px-3 py-2 text-base text-tg-text`

function FieldShell({ id, label, hint, plainHint, error, flush, children }: { id: string; label: string; hint?: string; plainHint?: boolean; error?: string; flush?: boolean; children: ReactNode }) {
  return (
    <div className={`${flush ? '' : fieldGap} grid min-w-0 grid-cols-[minmax(0,1fr)] gap-1`}>
      <label htmlFor={id} className="text-sm text-tg-hint">
        {label}
      </label>
      {children}
      {(error || hint) && (
        <small id={`${id}-hint`} className={error ? 'text-sm text-tg-danger-ink' : plainHint ? 'text-sm' : 'text-sm text-tg-hint'}>
          {error ?? hint}
        </small>
      )}
    </div>
  )
}

/**
 * `flush`: no bottom margin, for a field that sits in a row with a button (`InlineRow`). `plainHint`: what stands under the
 * field is a price or a status, not an explanation, so it is not gray.
 */
type FieldProps = InputHTMLAttributes<HTMLInputElement> & { label: string; hint?: string; plainHint?: boolean; error?: string; flush?: boolean; ref?: Ref<HTMLInputElement> }

export function Field({ label, hint, plainHint, error, flush, ...input }: FieldProps) {
  const id = useId()
  const described = hint || error ? `${id}-hint` : undefined
  const picker: 'date' | 'time' | null = input.type === 'date' ? 'date' : input.type === 'time' ? 'time' : null
  return (
    <FieldShell id={id} label={label} hint={hint} plainHint={plainHint} error={error} flush={flush}>
      {picker ? (
        <PickerInput id={id} kind={picker} invalid={Boolean(error)} describedBy={described} {...input} />
      ) : (
        <input id={id} className={control} aria-invalid={error ? true : undefined} aria-describedby={described} {...input} />
      )}
    </FieldShell>
  )
}

/** How an empty picker reads: the time as "--:--", the date as the order day-month-year in the user's language. */
function pickerPlaceholder(kind: 'date' | 'time'): string {
  if (kind === 'time') return '--:--'
  return { uz: 'kk.oo.yyyy', ru: 'дд.мм.гггг', en: 'dd.mm.yyyy' }[currentLanguage()]
}

/**
 * A date or time field. The native input does the picking (the wheel or calendar of the phone) but is invisible and
 * absolutely positioned over a box that shows the value ourselves, so that:
 * - it cannot change the layout: iOS gives a native date or time input an intrinsic width and height that made it
 *   stick out of its card and overlap its neighbour, and an empty one drew nothing at all;
 * - the date reads "08.12.2026" and the time "11:00" (24 h) in every language, not as the phone's region sets it
 *   ("8 Dec 2026"; iOS ignores the page `lang` for the display), and an empty one shows a placeholder.
 * The input keeps its label, `required` and `value`, so assistive technology and forms see an ordinary input.
 */
function PickerInput({
  id,
  kind,
  invalid,
  describedBy,
  ...input
}: Omit<InputHTMLAttributes<HTMLInputElement>, 'className'> & { id: string; kind: 'date' | 'time'; invalid: boolean; describedBy?: string }) {
  const value = typeof input.value === 'string' ? input.value : ''
  const shown = kind === 'date' && value ? formatDate(value) : value
  return (
    <div
      className={`${control} relative flex items-center justify-between gap-2 has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-tg-link has-disabled:opacity-50`}
    >
      <span className={`min-w-0 truncate ${shown ? '' : 'text-tg-hint'}`}>{shown || pickerPlaceholder(kind)}</span>
      <Icon name={kind === 'date' ? 'calendar' : 'clock'} size={20} className="shrink-0 text-tg-hint" />
      <input
        {...input}
        id={id}
        lang={currentLanguage()}
        aria-invalid={invalid ? true : undefined}
        aria-describedby={describedBy}
        className="absolute inset-0 m-0 block size-full min-w-0 max-w-full cursor-pointer appearance-none opacity-0 outline-none"
      />
    </div>
  )
}

/** Equal-width fields side by side; 2 or 3 columns. Inputs sit on one line even when a label wraps (`items-end`), so a field here has no hint under it (use `placeholder`). */
export function FieldRow({ columns, children }: { columns: 2 | 3; children: ReactNode }) {
  // With a problem under one field the row aligns at the top, or its neighbour would sink beside the message.
  return <div className={`grid items-end has-aria-invalid:items-start ${rowGap} ${columns === 3 ? 'grid-cols-3' : 'grid-cols-2'}`}>{children}</div>
}

/**
 * A field or select (with `flush`) and its button on one line: the button is as tall as the input and sits level with it.
 * Where the line leaves the field less than a sum needs (320 px, a long button), the button takes the next line, all of it.
 */
export function InlineRow({ action, children }: { action: ReactNode; children: ReactNode }) {
  return (
    // A problem under the field must not drop the button below the input.
    <div className={`flex flex-wrap items-end has-aria-invalid:items-center ${rowGap}`}>
      <div className="min-w-0 flex-[999_1_6rem]">{children}</div>
      <div className="shrink-0 grow *:w-full">{action}</div>
    </div>
  )
}

export function TextArea({
  label,
  value,
  onChange,
  maxLength,
  placeholder,
  error,
}: {
  error?: string
  label: string
  value: string
  onChange: (value: string) => void
  maxLength?: number
  placeholder?: string
}) {
  const id = useId()
  return (
    <FieldShell id={id} label={label} error={error}>
      <textarea
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-hint` : undefined}
        id={id}
        className={control}
        value={value}
        rows={2}
        maxLength={maxLength}
        placeholder={placeholder}
        onChange={(event) => onChange(event.target.value)}
      />
    </FieldShell>
  )
}

type SelectProps = SelectHTMLAttributes<HTMLSelectElement> & { label: string; options: { value: string; label: string }[]; error?: string; flush?: boolean }

export function Select({ label, options, error, flush, ...select }: SelectProps) {
  const id = useId()
  return (
    <FieldShell id={id} label={label} error={error} flush={flush}>
      <select id={id} className={control} aria-invalid={error ? true : undefined} aria-describedby={error ? `${id}-hint` : undefined} {...select}>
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

/** A problem of a form that belongs to no single input (days, a composition, the map point); nothing without `text`. */
export function FieldProblem({ text }: { text: string | undefined }) {
  if (!text) return null
  return (
    <p role="alert" data-problem tabIndex={-1} className="mb-2 text-sm font-semibold text-tg-danger-ink">
      {text}
    </p>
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

/**
 * The failure of a screen's reads, shown only while one of them has nothing to show: one alert however many failed, and
 * its retry asks for all of them again. With data the screen stays, and `StaleNote` says it is not fresh.
 */
export function LoadError({ query }: { query: Read | Read[] }) {
  const failed = [query].flat().filter(readFailed)
  if (!failed[0]) return null
  return <ErrorText error={failed[0].error} onRetry={() => failed.forEach((read) => void read.refetch())} />
}

/** A failure in words, with an optional retry. */
export function Alert({ text, onRetry }: { text: string; onRetry?: () => void }) {
  return (
    <div role="alert" className="my-3 flex flex-wrap items-center gap-2 rounded-control bg-tg-danger/10 px-4 py-3 text-tg-danger-ink">
      <span className="min-w-0 flex-1">{text}</span>
      {onRetry && (
        <Button variant="link" onClick={onRetry}>
          {t('retryLoad')}
        </Button>
      )}
    </div>
  )
}

/**
 * The question of `Confirm`, for a screen that asks before its own save button does the work: `useSwapFocus(asking)` gives
 * `safe` (the first answer, which takes the focus) and the ref of that button. Escape is "no".
 */
export function Question({
  label,
  confirmLabel,
  hint,
  onConfirm,
  onCancel,
  busy,
  danger = false,
  safe,
}: {
  label: string
  confirmLabel: string
  hint?: string
  onConfirm: () => void
  onCancel: () => void
  busy?: boolean
  danger?: boolean
  safe: Ref<HTMLButtonElement>
}) {
  const question = useHeadingFallback<HTMLDivElement>()
  const hintId = useId()
  const confirm = () => {
    // The button is disabled while it works, and a disabled button loses the focus to the page start.
    question.current?.focus()
    onConfirm()
  }

  return (
    <div
      ref={question}
      tabIndex={-1}
      className={`grid gap-2 rounded-control p-3 ${danger ? 'bg-tg-danger/10' : 'bg-tg-button/10'}`}
      role="group"
      aria-label={label}
      aria-describedby={hint ? hintId : undefined}
      onKeyDown={(event) => {
        if (event.key === 'Escape') onCancel()
      }}
    >
      {hint && (
        <p id={hintId} className="text-sm">
          {hint}
        </p>
      )}
      <div className={sideBySide}>
        {/* "Yo'q", not "Bekor": next to "Ha, bekor qilish" that would read as the same answer. */}
        <Button ref={safe} onClick={onCancel}>
          {t('no')}
        </Button>
        <Button variant={danger ? 'danger' : 'primary'} onClick={confirm} busy={busy}>
          {confirmLabel}
        </Button>
      </div>
    </div>
  )
}

/**
 * Two-step confirmation for a destructive or irreversible action (`tone="neutral"`: irreversible but not destructive, e.g. a
 * message to the customer). The question opens in the button's place, on its safe answer, which comes first; closed without
 * an answer (Escape too), the focus is back on the button.
 */
export function Confirm({
  label,
  confirmLabel,
  hint,
  onConfirm,
  busy,
  compactLabel,
  tone = 'danger',
  primary,
}: {
  label: string
  confirmLabel: string
  hint?: string
  onConfirm: () => void
  busy?: boolean
  /** A small red text action (visible text `compactLabel`, accessible name `label`) instead of the full-width button. */
  compactLabel?: string
  tone?: 'danger' | 'neutral'
  /** The screen's main action (a neutral one): the first button is the primary one. */
  primary?: boolean
}) {
  const [asking, setAsking] = useState(false)
  const { opener, inside } = useSwapFocus<HTMLButtonElement>(asking)
  const danger = tone === 'danger'
  if (!asking) {
    return compactLabel ? (
      <Button ref={opener} variant="danger-link" label={label} onClick={() => setAsking(true)}>
        {compactLabel}
      </Button>
    ) : (
      <Button ref={opener} variant={danger ? 'danger' : primary ? 'primary' : 'secondary'} block onClick={() => setAsking(true)}>
        {label}
      </Button>
    )
  }

  return (
    <Question
      label={label}
      confirmLabel={confirmLabel}
      hint={hint}
      onConfirm={onConfirm}
      onCancel={() => setAsking(false)}
      busy={busy}
      danger={danger}
      safe={inside}
    />
  )
}

/**
 * A photo picker without the browser's own file control (English "Choose File"): the photo, or a dashed placeholder tile,
 * and a button; both open the (visually hidden) file input. JPEG, PNG or WebP only, so iPhone converts HEIC to JPEG on
 * upload. While `busy` the button is disabled and says "Yuklanmoqda…". The caller shows the upload error.
 */
export function PhotoPicker({ label, url, alt, onFile, busy }: { label: string; url: string | null; alt: string; onFile: (file: File) => void; busy?: boolean }) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  const open = () => input.current?.click()
  return (
    <div className="mb-3 grid gap-2">
      <label htmlFor={id} className="text-sm text-tg-hint">
        {label}
      </label>
      <div className="flex items-center gap-3">
        <label htmlFor={id} className="shrink-0 cursor-pointer rounded-card">
          {url ? (
            <img src={url} alt={alt} width={96} height={96} loading="lazy" decoding="async" className="size-24 rounded-card object-cover" />
          ) : (
            <span className="grid size-24 place-items-center rounded-card border-2 border-dashed border-tg-control text-tg-hint">
              <Icon name="plus" size={28} />
            </span>
          )}
        </label>
        <div className="min-w-0 flex-1">
          <Button onClick={open} busy={busy} block>
            {busy ? t('photoUploading') : url ? t('photoChange') : t('photoAdd')}
          </Button>
        </div>
      </div>
      <input
        ref={input}
        id={id}
        type="file"
        accept="image/jpeg,image/png,image/webp"
        disabled={busy}
        className="sr-only"
        onChange={(event: ChangeEvent<HTMLInputElement>) => {
          const file = event.target.files?.[0]
          if (file) onFile(file)
          event.target.value = ''
        }}
      />
    </div>
  )
}

/**
 * A from-to pair of times under ONE group label, with short "dan" / "gacha" labels: a long label ("Standart yetkazish
 * boshlanishi") wrapped to two lines next to a short one and the inputs sat at different heights. `fromName` and `toName`
 * stay the inputs' full accessible names.
 */
export function TimeRange({
  legend,
  from,
  to,
  onFrom,
  onTo,
  fromName,
  toName,
}: {
  legend: string
  from: string
  to: string
  onFrom: (value: string) => void
  onTo: (value: string) => void
  fromName: string
  toName: string
}) {
  return (
    <fieldset className="mb-3 min-w-0">
      <legend className="mb-1 text-sm text-tg-hint">{legend}</legend>
      <div className={`grid grid-cols-2 items-end ${rowGap}`}>
        <Field flush label={t('timeFrom')} aria-label={fromName} type="time" value={from} onChange={(event) => onFrom(event.target.value)} />
        <Field flush label={t('timeTo')} aria-label={toName} type="time" value={to} onChange={(event) => onTo(event.target.value)} />
      </div>
    </fieldset>
  )
}

/** `inverse` sits on a `Hero`. */
export function Status({ text, inverse = false }: { text: string | null; inverse?: boolean }) {
  return (
    <p role="status" className={`mb-3 rounded-control px-4 py-3 empty:hidden ${inverse ? 'bg-tg-hero-tint' : 'bg-tg-button/10'}`}>
      {text}
    </p>
  )
}

type SegmentedProps<T extends string> = { label: string; value: T; options: { value: T; label: string }[]; onChange: (value: T) => void }

/**
 * A short choice as big side-by-side buttons (native radios): one tap, no drop-down. The picked one has a thin outline in
 * the color of its text: in some dark themes the button color alone hardly differs from the grey track.
 */
export function Segmented<T extends string>({ label, value, options, onChange }: SegmentedProps<T>) {
  const name = useId()
  return (
    <fieldset className="mb-3 grid min-w-0 gap-1">
      <legend className="mb-1 text-sm text-tg-hint">{label}</legend>
      <div role="radiogroup" aria-label={label} className="flex flex-wrap gap-1 rounded-[calc(var(--radius-control)+0.25rem)] bg-tg-hint/15 p-1">
        {options.map((option) => (
          <label
            key={option.value}
            className={`grid min-w-min flex-1 cursor-pointer place-items-center px-1 text-center text-sm font-semibold wrap-normal has-checked:bg-tg-button has-checked:text-tg-button-text has-checked:shadow-sm has-checked:ring-1 has-checked:ring-tg-button-text has-focus-visible:outline-2 has-focus-visible:outline-tg-link ${controlBox}`}
          >
            <input type="radio" className="sr-only" name={name} value={option.value} checked={option.value === value} onChange={() => onChange(option.value)} />
            {option.label}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
