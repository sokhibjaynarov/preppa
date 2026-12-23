import { TextInput } from '@astryxdesign/core/TextInput'
import { t } from '../../i18n/index.ts'
import { useUrlText } from '../../routing/useUrlText.ts'

type Props = {
  /** The committed search (from the URL). */
  value: string
  onCommit: (value: string) => void
}

/** Search box that commits 300 ms after the last keystroke; follows the URL on back/forward. */
export function CookSearchInput({ value, onCommit }: Props) {
  const [text, setText] = useUrlText(value, (typed) => typed.trim(), onCommit)

  return (
    <TextInput
      type="search"
      label={t('cooks.search')}
      value={text}
      onChange={setText}
      placeholder={t('cooks.searchPlaceholder')}
      startIcon="search"
      hasClear
      width="100%"
    />
  )
}
