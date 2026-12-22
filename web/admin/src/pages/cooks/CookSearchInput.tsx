import { TextInput } from '@astryxdesign/core/TextInput'
import { useEffect, useState } from 'react'
import { t } from '../../i18n/index.ts'

const DEBOUNCE_MS = 300

type Props = {
  /** The committed search (from the URL). */
  value: string
  onCommit: (value: string) => void
}

/** Search box that commits 300 ms after the last keystroke; follows the URL on back/forward. */
export function CookSearchInput({ value, onCommit }: Props) {
  const [text, setText] = useState(value)
  const [committed, setCommitted] = useState(value)
  const [seen, setSeen] = useState(value)

  // The URL changed under us (back button, "clear filters"): show its value. Our own commit arriving in the URL is
  // not such a change, and must not take back what was typed since, a trailing space included.
  if (value !== seen) {
    setSeen(value)
    if (value !== committed) {
      setCommitted(value)
      setText(value)
    }
  }

  useEffect(() => {
    const next = text.trim()
    if (next === value) return
    const timer = window.setTimeout(() => {
      setCommitted(next)
      onCommit(next)
    }, DEBOUNCE_MS)
    return () => window.clearTimeout(timer)
  }, [text, value, onCommit])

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
