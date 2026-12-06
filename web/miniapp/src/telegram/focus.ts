import { focusManager } from '@tanstack/react-query'
import { on } from '@tma.js/sdk-react'

/**
 * Makes TanStack Query's focus follow the real foreground state of the Mini App. Inside Telegram a minimized Mini App
 * can keep `document.visibilityState` "visible", so besides `visibilitychange` the Mini Apps event `visibility_changed`
 * (Bot API 8.0+, what the Bot API web app calls `activated` / `deactivated`) is listened to. Older clients never emit
 * it: only the document's visibility counts there. Call once per app; returns the function that undoes it.
 */
export function watchAppFocus(): () => void {
  let telegramActive = true
  let offTelegram: (() => void) | undefined

  focusManager.setEventListener((handleFocus) => {
    const apply = () => handleFocus(telegramActive && document.visibilityState !== 'hidden')
    const onVisibility = () => apply()
    document.addEventListener('visibilitychange', onVisibility)
    try {
      offTelegram = on('visibility_changed', (event) => {
        telegramActive = event.is_visible
        apply()
      })
    } catch {
      // No Mini Apps bridge (a browser tab, an old client): the document's visibility is all there is.
    }
    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      offTelegram?.()
      offTelegram = undefined
    }
  })

  // Replacing the listener runs the cleanup above.
  return () => focusManager.setEventListener(() => () => {})
}
