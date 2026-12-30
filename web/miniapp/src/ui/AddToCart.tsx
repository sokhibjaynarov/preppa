import { useEffect, useRef } from 'react'
import type { Ref } from 'react'
import { t } from '../i18n/index.ts'
import { Icon } from './Icon.tsx'

type StepperProps = { name: string; qty: number; max: number; onChange: (qty: number) => void; plusRef?: Ref<HTMLButtonElement> }

/** "−  N  +" for one dish; its buttons keep a 44 px tap area. */
function Stepper({ name, qty, max, onChange, plusRef }: StepperProps) {
  const button = 'grid size-11 place-items-center rounded-full disabled:opacity-40'
  return (
    <div className="flex w-32 shrink-0 items-center justify-between rounded-full bg-tg-button text-tg-button-text" role="group" aria-label={name}>
      <button type="button" className={button} aria-label={t('custLess', { name })} disabled={qty === 0} onClick={() => onChange(qty - 1)}>
        <Icon name="minus" size={20} />
      </button>
      <output className="min-w-5 text-center font-bold tabular-nums" aria-live="polite" aria-label={t('custQty', { name })}>
        {qty}
      </output>
      <button ref={plusRef} type="button" className={button} aria-label={t('custMore', { name })} disabled={qty >= max} onClick={() => onChange(qty + 1)}>
        <Icon name="plus" size={20} />
      </button>
    </div>
  )
}

/** "Qo'shish", or a stepper once there is one in the cart. The focus follows when a tap swaps the two. */
export function AddToCart({ name, qty, max, onChange }: Omit<StepperProps, 'plusRef'>) {
  const add = useRef<HTMLButtonElement>(null)
  const plus = useRef<HTMLButtonElement>(null)
  // Which control should take focus after a tap swapped them.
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

  if (qty > 0) return <Stepper name={name} qty={qty} max={max} onChange={change} plusRef={plus} />
  return (
    <button
      ref={add}
      type="button"
      onClick={() => change(1)}
      aria-label={t('custAddLabel', { name })}
      className="min-h-11 w-32 shrink-0 rounded-full bg-tg-button px-2 text-sm font-semibold text-tg-button-text disabled:opacity-40"
      disabled={max === 0}
    >
      {t('custAdd')}
    </button>
  )
}
