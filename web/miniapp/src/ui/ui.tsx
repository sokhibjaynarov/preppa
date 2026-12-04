import { useId, useState } from 'react'
import type { ChangeEvent, InputHTMLAttributes, ReactNode, SelectHTMLAttributes } from 'react'
import { t } from '../i18n/index.ts'
import { errorText } from './helpers.ts'

/** One screen: a level-1 heading and its content. */
export function Screen({ title, children, actions }: { title: string; children: ReactNode; actions?: ReactNode }) {
  return (
    <section className="screen" aria-labelledby="screen-title">
      <header className="screen-header">
        <h1 id="screen-title">{title}</h1>
        {actions && <div className="screen-actions">{actions}</div>}
      </header>
      {children}
    </section>
  )
}

/** A titled block; with `labelled` it is a named region for assistive technology. */
export function Section({ title, children, labelled = false }: { title?: string; children: ReactNode; labelled?: boolean }) {
  const id = useId()
  return (
    <section className="section" aria-labelledby={labelled && title ? id : undefined} role={labelled ? 'region' : undefined}>
      {title && <h2 id={id}>{title}</h2>}
      {children}
    </section>
  )
}

type ButtonProps = {
  children: ReactNode
  onClick?: () => void
  variant?: 'primary' | 'secondary' | 'danger' | 'link'
  type?: 'button' | 'submit'
  disabled?: boolean
  busy?: boolean
}

export function Button({ children, onClick, variant = 'secondary', type = 'button', disabled, busy }: ButtonProps) {
  return (
    <button type={type} className={`button button-${variant}`} onClick={onClick} disabled={disabled || busy} aria-busy={busy || undefined}>
      {children}
    </button>
  )
}

type FieldProps = InputHTMLAttributes<HTMLInputElement> & { label: string; hint?: string; error?: string }

export function Field({ label, hint, error, ...input }: FieldProps) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} aria-invalid={error ? true : undefined} aria-describedby={hint || error ? `${id}-hint` : undefined} {...input} />
      {(error || hint) && (
        <small id={`${id}-hint`} className={error ? 'field-error' : 'field-hint'}>
          {error ?? hint}
        </small>
      )}
    </div>
  )
}

export function TextArea({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <textarea id={id} value={value} rows={2} onChange={(event) => onChange(event.target.value)} />
    </div>
  )
}

type SelectProps = SelectHTMLAttributes<HTMLSelectElement> & { label: string; options: { value: string; label: string }[] }

export function Select({ label, options, ...select }: SelectProps) {
  const id = useId()
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <select id={id} {...select}>
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </div>
  )
}

export function Check({ label, checked, onChange, disabled }: { label: string; checked: boolean; onChange: (checked: boolean) => void; disabled?: boolean }) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} disabled={disabled} onChange={(event) => onChange(event.target.checked)} />
      <span>{label}</span>
    </label>
  )
}

export function Loading() {
  return (
    <p role="status" className="muted">
      {t('loading')}
    </p>
  )
}

export function Empty({ text }: { text: string }) {
  return <p className="muted">{text}</p>
}

export function ErrorText({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return (
    <div role="alert" className="error">
      <span>{errorText(error)}</span>
      {onRetry && <Button variant="link" onClick={onRetry}>{t('retryLoad')}</Button>}
    </div>
  )
}

/** Two-step confirmation for a destructive or irreversible action. */
export function Confirm({ label, confirmLabel, hint, onConfirm, busy }: { label: string; confirmLabel: string; hint?: string; onConfirm: () => void; busy?: boolean }) {
  const [asking, setAsking] = useState(false)
  if (!asking) {
    return <Button variant="danger" onClick={() => setAsking(true)}>{label}</Button>
  }

  return (
    <div className="confirm" role="group" aria-label={label}>
      {hint && <p>{hint}</p>}
      <Button variant="danger" onClick={onConfirm} busy={busy}>{confirmLabel}</Button>
      <Button onClick={() => setAsking(false)}>{t('cancel')}</Button>
    </div>
  )
}

/** A photo picker: JPEG, PNG or WebP only, so iPhone converts HEIC to JPEG on upload. */
export function PhotoInput({ label, url, alt, onFile, busy }: { label: string; url: string | null; alt: string; onFile: (file: File) => void; busy?: boolean }) {
  const id = useId()
  return (
    <div className="field photo">
      {url && <img src={url} alt={alt} width={96} height={96} loading="lazy" decoding="async" />}
      <label htmlFor={id}>{label}</label>
      <input
        id={id}
        type="file"
        accept="image/jpeg,image/png,image/webp"
        disabled={busy}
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
    <p role="status" className="status">
      {text}
    </p>
  )
}
