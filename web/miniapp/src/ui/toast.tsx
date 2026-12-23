import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'

import { ToastContext } from './useToast.ts'

const visibleMs = 2500

/**
 * One toast at a time, fixed at the top of the screen so it is seen wherever the form was scrolled to (an inline "Saqlandi"
 * under a long form was out of sight, behind Telegram's MainButton). The live region is always in the page, so a screen
 * reader announces the text when it appears.
 */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [text, setText] = useState('')
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
  const show = useCallback((next: string) => {
    clearTimeout(timer.current)
    setText(next)
    timer.current = setTimeout(() => setText(''), visibleMs)
  }, [])
  useEffect(() => () => clearTimeout(timer.current), [])

  return (
    <ToastContext value={show}>
      {children}
      <div role="status" aria-live="polite" className="pointer-events-none fixed inset-x-0 top-[calc(0.75rem+var(--app-top))] z-50 flex justify-center px-4 empty:hidden">
        {text && <p className="max-w-full rounded-control bg-tg-text px-4 py-3 text-center font-semibold text-tg-bg shadow-lg">{text}</p>}
      </div>
    </ToastContext>
  )
}
