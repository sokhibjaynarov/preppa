import { TextInput } from '@astryxdesign/core/TextInput'
import { formatMoney } from '../format/format.ts'
import { moneyDigits, parseMoney } from '../format/money.ts'

type Props = {
  label: string
  /** Digits only; see `parseMoney`. */
  value: string
  onChange: (digits: string) => void
  errorMessage?: string
}

/** Every money field of the panel: digits only, with the formatted amount under it so a slip of a zero shows. */
export function MoneyInput({ label, value, onChange, errorMessage }: Props) {
  const amount = parseMoney(value)
  return (
    <TextInput
      label={label}
      value={value}
      onChange={(text) => onChange(moneyDigits(text))}
      description={amount === undefined ? undefined : formatMoney(amount)}
      status={errorMessage === undefined ? undefined : { type: 'error', message: errorMessage }}
      inputMode="numeric"
      autoComplete="off"
      width="100%"
    />
  )
}
