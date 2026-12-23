import { useEffect, useState } from 'react'

const DEBOUNCE_MS = 300

/**
 * The text of a field whose value lives in the URL. What is typed stays here and goes to the URL 300 ms after the last
 * key: the page follows its URL a moment later, and a field that shows the URL's own value loses the keys typed until then.
 * `clean` turns the text into the URL's value, '' while it is none.
 */
export function useUrlText(value: string, clean: (text: string) => string, onCommit: (value: string) => void) {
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

  const next = clean(text)
  useEffect(() => {
    if (next === value) return
    const timer = window.setTimeout(() => {
      setCommitted(next)
      onCommit(next)
    }, DEBOUNCE_MS)
    return () => window.clearTimeout(timer)
  }, [text, next, value, onCommit])

  return [text, setText] as const
}
