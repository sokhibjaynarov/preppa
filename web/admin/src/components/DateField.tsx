import { DateInput } from '@astryxdesign/core/DateInput'
import type { ComponentProps } from 'react'
import { formatDate } from '../format/format.ts'
import { installUzbekDates } from '../format/uzIntl.ts'

installUzbekDates()

type Props = Omit<ComponentProps<typeof DateInput>, 'weekStartsOn' | 'format' | 'presentation' | 'nativePicker'>

/** Every date field of the panel: the week starts on Monday and dates read as everywhere else in the panel. */
export function DateField(props: Props) {
  // Not the phone's own picker: it speaks the device's language, not the panel's.
  return <DateInput {...props} weekStartsOn={1} format={formatDate} presentation="adaptive-bottom-sheet" />
}
