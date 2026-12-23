import { TextInput } from '@astryxdesign/core/TextInput'
import { useUrlText } from '../routing/useUrlText.ts'

type Props = {
  label: string
  /** The filter in the URL. */
  value: number | undefined
  /** The filter that the typed digits make; undefined while they make none. */
  toNumber: (digits: string) => number | undefined
  maxDigits: number
  onCommit: (value: number | undefined) => void
}

/** A filter typed as digits. They stay in the field until they make a filter. */
export function NumberFilterInput({ label, value, toNumber, maxDigits, onCommit }: Props) {
  const [digits, setDigits] = useUrlText(
    value === undefined ? '' : String(value),
    (typed) => String(toNumber(typed) ?? ''),
    (committed) => onCommit(toNumber(committed)),
  )

  return (
    <TextInput
      label={label}
      value={digits}
      onChange={(text) => setDigits(text.replace(/\D/g, '').slice(0, maxDigits))}
      inputMode="numeric"
      autoComplete="off"
      width="100%"
    />
  )
}
