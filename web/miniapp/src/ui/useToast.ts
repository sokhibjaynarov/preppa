import { createContext, useContext } from 'react'

export const ToastContext = createContext<(text: string) => void>(() => {})

/** Shows a short message on top of the screen; without a `ToastProvider` (a screen rendered alone) it does nothing. */
export function useToast(): (text: string) => void {
  return useContext(ToastContext)
}
